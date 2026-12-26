using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record GroupTeamSelection(Guid TeamId,string Role,DateTime AssignedOn);

// Group permissions remain in MmAssignments for attendance, messages, appeals
// and legacy clients; only existing teams can create/refresh those assignments.
public sealed class ManpowerGroupTeamService(ManpowerDbContext db,
    ManpowerNotificationService notifications) {
    public static bool ValidRole(string? role) =>
        role is "auto" or "member" or "engineer" or "supervisor";

    private static string EffectiveRole(MmGroupTeam link,MmPerson person) =>
        link.Role=="auto" && ManpowerRoles.IsWorkerRole(person.RequestedRole)
            ? person.RequestedRole.ToLowerInvariant()
            : link.Role=="auto"?"member":link.Role;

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
        var desired=new Dictionary<Guid,(string Role,DateTime Date)>();
        foreach(var link in links) {
            foreach(var membership in teamMembers.Where(m=>m.TeamId==link.TeamId)) {
                if(!active.TryGetValue(membership.PersonId,out var person))continue;
                var role=membership.IsTeamLeader?"supervisor":EffectiveRole(link,person);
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
