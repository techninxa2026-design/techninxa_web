using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record GroupTeamSelection(Guid TeamId,string Role,DateTime AssignedOn);

// Group permissions remain in MmAssignments for attendance, messages, appeals
// and legacy clients; only existing teams can create/refresh those assignments.
public sealed class ManpowerGroupTeamService(ManpowerDbContext db,
    ManpowerNotificationService notifications) {
    public static bool ValidRole(string? role) =>
        role is "auto" or "member" or "engineer";

    // Serialize the short admin grant transaction before reading either side
    // of the relationship. SQL unique indexes also protect concurrent writes.
    private async Task LockAssignmentsAsync(CancellationToken ct) {
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @status int;
            EXEC @status=sys.sp_getapplock @Resource=N'Cytech.Manpower.TeamLeader',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
            IF @status<0 THROW 51001, 'Team leadership is being updated.', 1;
            """,ct);
    }

    private async Task CheckLeadershipAsync(Guid personId,Guid teamId,CancellationToken ct) {
        var conflict=await (from m in db.TeamMembers.AsNoTracking()
            join team in db.Teams on m.TeamId equals team.Id
            join person in db.People on m.PersonId equals person.Id
            where m.IsTeamLeader&&((m.TeamId==teamId&&m.PersonId!=personId)||
                                  (m.PersonId==personId&&m.TeamId!=teamId))
            orderby m.TeamId
            select new {Team=team.Name,Leader=person.Name}).FirstOrDefaultAsync(ct);
        if(conflict!=null)
            throw new WorkforceRuleException(409,
                $"{conflict.Leader} already leads {conflict.Team}. Each team has one leader and each person can lead only one team. Change that role to Member first.");
    }

    // On unlink or deletion the database cascades the room approval. A shared
    // team keeps its leader only while another approved room still exists.
    public static Task ReleaseUnusedAsync(ManpowerDbContext db,Guid[] teamIds,CancellationToken ct) =>
        db.TeamMembers.Where(m=>m.IsTeamLeader&&teamIds.Contains(m.TeamId)&&
            !db.TeamRoles.Any(r=>r.TeamMemberId==m.Id&&r.Role=="supervisor"))
            .ExecuteUpdateAsync(set=>set.SetProperty(m=>m.IsTeamLeader,false),ct);


    // Called only by admin endpoints inside their assignment transaction.
    public async Task<bool> AssignUserAsync(Guid id, Guid teamId, Guid groupId, string role,
        Guid? actorId, string actorName, CancellationToken ct) {
        try {
            await LockAssignmentsAsync(ct);
            return await SaveAssignmentAsync(id,teamId,groupId,role,actorId,actorName,ct);
        } catch(Microsoft.Data.SqlClient.SqlException ex) when(ex.Number is 51001 or 1205) {
            throw new WorkforceRuleException(409,"Another admin is updating team roles. Refresh and try again.");
        } catch(DbUpdateException ex) when(ex.InnerException is Microsoft.Data.SqlClient.SqlException sql&&
            (sql.Number is 2601 or 2627 or 1205)) {
            throw new WorkforceRuleException(409,"The team or person already has a leader assignment. Refresh and check Users & roles.");
        }
    }

    private async Task<bool> SaveAssignmentAsync(Guid id, Guid teamId, Guid groupId, string role,
        Guid? actorId, string actorName, CancellationToken ct) {
        if(!ManpowerRoles.IsWorkerRole(role)||
           !await db.People.AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin,ct))
            throw new WorkforceRuleException(400,"Choose an active non-admin account and a valid role.");
        var link=await db.GroupTeams.SingleOrDefaultAsync(l=>l.GroupId==groupId&&l.TeamId==teamId,ct);
        if(link==null&&await db.GroupTeams.AnyAsync(l=>l.GroupId==groupId,ct))
            throw new WorkforceRuleException(409,"Choose a team linked to this group.");
        if(role=="supervisor"){
            if(link==null)throw new WorkforceRuleException(409,
                "Link the team to this group in Groups before assigning a Team Leader.");
            await CheckLeadershipAsync(id,teamId,ct);
        }
        var team=await db.Teams.SingleAsync(t=>t.Id==teamId,ct);
        var profileEngineer=await db.People.AnyAsync(p=>p.Id==id&&p.RequestedRole=="engineer",ct);
        var member=await db.TeamMembers.SingleOrDefaultAsync(m=>m.TeamId==teamId&&m.PersonId==id,ct);
        var added=member==null;
        if((role=="engineer"||added&&profileEngineer)&&team.ResponsibleEngineerId is Guid current&&current!=id)
            throw new WorkforceRuleException(409,
                "This team already has an engineer. Change the engineer in Teams first.");
        // A requested profile is not approval. Only an explicit Engineer role
        // or the engineer choice in Teams can appoint an approver.
        if(role=="engineer") {
            if(await db.PermanentWorkers.AnyAsync(w=>w.WorkerId==id&&w.ReleasedAtUtc==null,ct))
                throw new WorkforceRuleException(409,"Release this worker's permanent assignment before assigning an engineer role.");
            if(await db.TeamRoles.AnyAsync(r=>r.Role=="engineer"&&db.TeamMembers.Any(m=>
                    m.Id==r.TeamMemberId&&m.TeamId==teamId&&m.PersonId!=id),ct))
                throw new WorkforceRuleException(409,"Review existing engineers in Teams before assigning a different engineer.");
            await ManpowerTeamPermanenceService.SetEngineerAsync(db,team,id,ct);
        }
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
        if(grant?.Role=="engineer"&&role!="engineer"&&!profileEngineer&&team.ResponsibleEngineerId==id&&
           !await db.TeamRoles.AnyAsync(r=>r.TeamMemberId==member.Id&&r.GroupTeamId!=link.Id&&r.Role=="engineer",ct))
            await ManpowerTeamPermanenceService.SetEngineerAsync(db,team,null,ct);
        if(role=="supervisor")member.IsTeamLeader=true;
        else if(member.IsTeamLeader)
            member.IsTeamLeader=await db.TeamRoles.AnyAsync(r=>r.TeamMemberId==member.Id&&
                r.GroupTeamId!=link.Id&&r.Role=="supervisor",ct);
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
        // Legacy clients can send the retired blanket engineer policy.
        // Retain the link while applying only the designated team engineer.
        selected=selected.Select(x=>x.Role=="engineer"?x with {Role="auto"}:x).ToArray();
        if(selected.Any(x=>x.Role=="supervisor"))
            throw new WorkforceRuleException(409,"Choose one Team Leader in Users & roles. Leadership cannot be assigned to an entire team.");
        if(selected.Count>100||selected.Select(x=>x.TeamId).Distinct().Count()!=selected.Count||
            selected.Any(x=>x.TeamId==Guid.Empty||!ValidRole(x.Role)||x.AssignedOn==default))
            throw new WorkforceRuleException(400,"Select distinct existing teams, a valid role and date.");
        if(!await db.Groups.AnyAsync(g=>g.Id==groupId&&!g.IsArchived,ct))
            throw new WorkforceRuleException(404,"Active group not found.");
        var ids=selected.Select(x=>x.TeamId).ToArray();
        if(await db.Teams.CountAsync(t=>ids.Contains(t.Id),ct)!=ids.Length)
            throw new WorkforceRuleException(400,"One or more selected teams no longer exist.");
        var current=await db.GroupTeams.Where(x=>x.GroupId==groupId).ToListAsync(ct);
        var removedTeams=current.Where(x=>!ids.Contains(x.TeamId)).Select(x=>x.TeamId).ToArray();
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
        if(removedTeams.Length>0)await ReleaseUnusedAsync(db,removedTeams,ct);
        return await ReconcileGroupAsync(groupId,actorId,actorName,ct);
    }

    public async Task<int> ReconcileGroupAsync(Guid groupId,Guid? actorId=null,
        string actorName="Cytech Manpower",CancellationToken ct=default) {
        var rooms=await ManpowerTeamWorkspaceAccess.RoomRoles(db).Where(r=>r.GroupId==groupId).ToListAsync(ct);
        var desired=new Dictionary<Guid,(string Role,DateTime Date)>();
        foreach(var room in rooms) {
            if(!desired.TryGetValue(room.PersonId,out var prior)||
                Priority(room.Role)>Priority(prior.Role)||
                Priority(room.Role)==Priority(prior.Role)&&room.AssignedOn.Date<prior.Date)
                desired[room.PersonId]=(room.Role,room.AssignedOn.Date);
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

    public async Task RefreshProfileAsync(Guid personId,Guid? actorId,string actorName,CancellationToken ct) {
        if(!await db.People.AnyAsync(p=>p.Id==personId&&p.IsActive&&!p.IsManpowerAdmin&&p.DeletedAtUtc==null,ct)){
            // Disable the grant, too. Reactivation must not restore a former leader.
            await ManpowerTeamPermanenceService.ClearEngineerAsync(db,personId,ct);
            // An unlinked team does not run ReconcileGroupAsync below.
            await db.SaveChangesAsync(ct);
            await db.TeamRoles.Where(r=>r.Role=="engineer"&&db.TeamMembers.Any(m=>m.Id==r.TeamMemberId&&m.PersonId==personId))
                .ExecuteUpdateAsync(set=>set.SetProperty(r=>r.Role,"member"),ct);
            var memberships=db.TeamMembers.Where(m=>m.PersonId==personId);
            await db.TeamRoles.Where(r=>r.Role=="supervisor"&&memberships.Any(m=>m.Id==r.TeamMemberId))
                .ExecuteUpdateAsync(set=>set.SetProperty(r=>r.Role,"member"),ct);
            await memberships.Where(m=>m.IsTeamLeader)
                .ExecuteUpdateAsync(set=>set.SetProperty(m=>m.IsTeamLeader,false),ct);
        }
        var groups=await db.GroupTeams.Where(l=>db.TeamMembers.Any(m=>
            m.TeamId==l.TeamId&&m.PersonId==personId)&&db.Groups.Any(g=>g.Id==l.GroupId&&!g.IsArchived))
            .Select(l=>l.GroupId).Distinct().ToListAsync(ct);
        foreach(var groupId in groups)
            await ReconcileGroupAsync(groupId,actorId,actorName,ct);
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
