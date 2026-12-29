using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record GroupTeamSelection(Guid TeamId,string Role,DateTime AssignedOn);

// Group permissions remain in MmAssignments for attendance, messages, appeals
// and legacy clients; only existing teams can create/refresh those assignments.
public sealed class ManpowerGroupTeamService(ManpowerDbContext db,
    ManpowerNotificationService notifications) {
    public static bool ValidRole(string? role) =>
        role is "auto" or "member" or "engineer" or "supervisor";

    // Called only by admin endpoints inside their assignment transaction.
    public async Task<bool> AssignUserAsync(Guid id, Guid teamId, Guid groupId, string role,
        Guid? actorId, string actorName, CancellationToken ct) {
        if(!ManpowerRoles.IsWorkerRole(role)||
           !await db.People.AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin,ct))
            throw new WorkforceRuleException(400,"Choose an active non-admin account and a valid role.");
        var link=await db.GroupTeams.SingleOrDefaultAsync(l=>l.GroupId==groupId&&l.TeamId==teamId,ct);
        if(link==null&&await db.GroupTeams.AnyAsync(l=>l.GroupId==groupId,ct))
            throw new WorkforceRuleException(409,"Choose a team linked to this group.");
        var member=await db.TeamMembers.SingleOrDefaultAsync(m=>m.TeamId==teamId&&m.PersonId==id,ct);
        var added=member==null;
        if(member==null){
            if(await db.GroupTeams.AnyAsync(l=>l.TeamId==teamId&&l.GroupId!=groupId,ct))
                throw new WorkforceRuleException(409,"This team is shared. Add the person in Teams first, then approve their role here.");
            member=new MmTeamMember{TeamId=teamId,PersonId=id};
            db.TeamMembers.Add(member);
        }
        if(link==null){
            var row=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==id,ct);
            if(row==null)db.Assignments.Add(new MmAssignment{GroupId=groupId,PersonId=id,Role=role});
            else {
                if(!added&&row.Role==role)return false;
                row.Role=role;
                row.AssignedOn=DateTime.UtcNow.Date;
            }
            return true;
        }
        var grant=await db.TeamRoles.SingleOrDefaultAsync(r=>r.GroupTeamId==link.Id&&r.TeamMemberId==member.Id,ct);
        var changed=grant?.Role!=role;
        if(grant==null)db.TeamRoles.Add(new MmTeamRole{GroupTeamId=link.Id,TeamMemberId=member.Id,Role=role});
        else grant.Role=role;
        await db.SaveChangesAsync(ct);
        await ReconcileGroupAsync(groupId,actorId,actorName,ct);
        return changed;
    }

    private static int Priority(string role) => role switch {
        "engineer"=>3,"supervisor"=>2,_=>1
    };

    // The controller owns the SERIALIZABLE transaction. This operation never
    // changes attendance history, payroll, work notices or previous evidence.
    public async Task<int> ReplaceLinksAsync(Guid groupId,
        IReadOnlyCollection<GroupTeamSelection> selected,Guid? actorId,
        string actorName,CancellationToken ct=default) {
        if(selected.Count>100||selected.Select(x=>x.TeamId).Distinct().Count()!=selected.Count||
            selected.Any(x=>x.TeamId==Guid.Empty||!ValidRole(x.Role)||x.AssignedOn==default))
            throw new WorkforceRuleException(400,"Select distinct existing teams, a valid role and date.");
        if(!await db.Groups.AnyAsync(g=>g.Id==groupId&&!g.IsArchived,ct))
            throw new WorkforceRuleException(404,"Active group not found.");
        var ids=selected.Select(x=>x.TeamId).ToArray();
        if(await db.Teams.CountAsync(t=>ids.Contains(t.Id),ct)!=ids.Length)
            throw new WorkforceRuleException(400,"One or more selected teams no longer exist.");
        var current=await db.GroupTeams.Where(x=>x.GroupId==groupId).ToListAsync(ct);
        foreach(var outdated in current.Where(x=>!ids.Contains(x.TeamId)))
            db.GroupTeams.Remove(outdated);
        foreach(var row in selected) {
            var existing=current.FirstOrDefault(x=>x.TeamId==row.TeamId);
            if(existing is null)
                db.GroupTeams.Add(new MmGroupTeam {GroupId=groupId,TeamId=row.TeamId,
                    Role=row.Role,AssignedOn=row.AssignedOn.Date});
            else {existing.Role=row.Role;existing.AssignedOn=row.AssignedOn.Date;}
        }
        await db.SaveChangesAsync(ct); // Save link set before projecting permissions.
        return await ReconcileGroupAsync(groupId,actorId,actorName,ct);
    }

    public async Task<int> ReconcileGroupAsync(Guid groupId,Guid? actorId=null,
        string actorName="Cytech Manpower",CancellationToken ct=default) {
        var links=await db.GroupTeams.AsNoTracking().Where(x=>x.GroupId==groupId).ToListAsync(ct);
        // On legacy groups with no links, do not erase historic manual roster.
        // Explicitly passing an empty link set to ReplaceLinksAsync IS a removal.
        var memberIds=links.Select(l=>l.TeamId).ToArray();
        var teamMembers=await db.TeamMembers.AsNoTracking()
            .Where(x=>memberIds.Contains(x.TeamId)).ToListAsync(ct);
        var peopleIds=teamMembers.Select(m=>m.PersonId).Distinct().ToArray();
        var active=await db.People.AsNoTracking()
            .Where(p=>peopleIds.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin)
            .ToDictionaryAsync(p=>p.Id,ct);
        var linkIds=links.Select(l=>l.Id).ToArray();
        var grants=(await db.TeamRoles.AsNoTracking().Where(r=>linkIds.Contains(r.GroupTeamId))
            .ToListAsync(ct)).ToDictionary(r=>(r.GroupTeamId,r.TeamMemberId),r=>r.Role);
        var desired=new Dictionary<Guid,(string Role,DateTime Date)>();
        foreach(var link in links) {
            foreach(var membership in teamMembers.Where(m=>m.TeamId==link.TeamId)) {
                if(!active.TryGetValue(membership.PersonId,out var person))continue;
                var role=ManpowerRoles.TeamRole(link.Role,person.RequestedRole,
                    grants.GetValueOrDefault((link.Id,membership.Id)));
                if(!desired.TryGetValue(person.Id,out var prior)||
                    Priority(role)>Priority(prior.Role)||
                    Priority(role)==Priority(prior.Role)&&link.AssignedOn.Date<prior.Date)
                    desired[person.Id]=(role,link.AssignedOn.Date);
            }
        }
        if(desired.Count>500)
            throw new WorkforceRuleException(400,"This group would exceed 500 active workers.");
        var existingRows=await db.Assignments.Where(a=>a.GroupId==groupId).ToListAsync(ct);
        var removed=existingRows.Where(a=>!desired.ContainsKey(a.PersonId))
            .Select(a=>a.PersonId).ToArray();
        foreach(var old in existingRows.Where(a=>!desired.ContainsKey(a.PersonId)))
            db.Assignments.Remove(old);
        var changed=new List<Guid>();
        foreach(var (personId,entry) in desired) {
            var old=existingRows.FirstOrDefault(a=>a.PersonId==personId);
            if(old is null) {
                db.Assignments.Add(new MmAssignment{GroupId=groupId,PersonId=personId,
                    Role=entry.Role,AssignedOn=entry.Date});
                changed.Add(personId);
            } else if(old.Role!=entry.Role||old.AssignedOn.Date!=entry.Date) {
                old.Role=entry.Role;old.AssignedOn=entry.Date;
                changed.Add(personId);
            }
        }
        var groupName=await db.Groups.AsNoTracking()
            .Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync(ct)??"your group";
        if(changed.Count>0)
            await notifications.EnqueueSystemEventAsync("Group team access updated",
                $"Your team was linked to {groupName}; open the group for chat, attendance and notices.",
                "operations","important",actorId,actorName,
                changed.Where(x=>x!=actorId),groupId,ct);
        if(removed.Length>0)
            await notifications.EnqueueSystemEventAsync("Group team access removed",
                $"Your team is no longer assigned to {groupName}. Existing attendance records remain unchanged.",
                "operations","important",actorId,actorName,
                removed.Where(x=>x!=actorId),groupId,ct);
        await db.SaveChangesAsync(ct);
        return desired.Count;
    }

    // Called in the existing team-update transaction, AFTER TeamMembers save.
    public async Task RefreshTeamAsync(Guid teamId,Guid? actorId,
        string actorName,CancellationToken ct=default) {
        var groupIds=await db.GroupTeams.AsNoTracking()
            .Where(t=>t.TeamId==teamId).Select(t=>t.GroupId).ToListAsync(ct);
        foreach(var groupId in groupIds)
            await ReconcileGroupAsync(groupId,actorId,actorName,ct);
    }

    // Must happen before deleting the team (GroupTeams has a restricted FK).
    public async Task RemoveDeletedTeamAsync(Guid teamId,Guid? actorId,
        string actorName,CancellationToken ct=default) {
        var links=await db.GroupTeams.Where(x=>x.TeamId==teamId).ToListAsync(ct);
        var groups=links.Select(x=>x.GroupId).Distinct().ToArray();
        db.GroupTeams.RemoveRange(links);
        await db.SaveChangesAsync(ct);
        foreach(var groupId in groups)
            await ReconcileGroupAsync(groupId,actorId,actorName,ct);
    }
}
