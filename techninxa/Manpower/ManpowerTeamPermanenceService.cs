using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Transactional permanent-worker selection belongs exclusively to team
/// creation/editing. Controllers must surround this call and the corresponding
/// membership update with one SERIALIZABLE SQL transaction.
/// </summary>
public sealed class ManpowerTeamPermanenceService(ManpowerDbContext db) {
    public async Task SyncAsync(MmTeam team,IReadOnlyCollection<Guid> members,
        IReadOnlyCollection<Guid>? permanentMembers,Guid? engineerId,
        Guid? actorId,CancellationToken ct=default) {
        var teamId=team.Id;
        var memberIds=members.Distinct().ToHashSet();
        // Both clients send a roster. The former permanentEngineerId is only
        // a compatibility hint and may never appoint a non-member or a worker.
        var candidates=await db.People.AsNoTracking().Where(p=>memberIds.Contains(p.Id)&&
            p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin&&
            (p.RequestedRole=="engineer"||p.Id==team.ResponsibleEngineerId||
                db.Assignments.Any(a=>a.PersonId==p.Id&&a.Role=="engineer"&&
                    db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived))))
            .Select(p=>p.Id).Take(2).ToListAsync(ct);
        if(candidates.Count>1)
            throw new WorkforceRuleException(409,"A team can have only one engineer. Choose one or select No engineer.");
        if(engineerId.HasValue&&!candidates.Contains(engineerId.Value))
            throw new WorkforceRuleException(400,"Select an active engineer from this team.");
        engineerId=candidates.Count==0?null:candidates[0];
        var current=await db.PermanentWorkers.Where(p=>
            p.TeamId==teamId&&p.ReleasedAtUtc==null).ToListAsync(ct);
        // Old Android clients never send permanentMemberIds. Preserve existing
        // permanent workers unless that worker was removed from the team.
        var selected=(permanentMembers??current.Select(p=>p.WorkerId).Where(memberIds.Contains).ToArray())
            .Distinct().ToHashSet();
        if(selected.Except(memberIds).Any())
            throw new WorkforceRuleException(400,
                "A permanent worker must first be selected as a team member.");
        if(selected.Count>0) {
            if(engineerId is Guid owner&&selected.Contains(owner))
                throw new WorkforceRuleException(400,"An engineer cannot also be a permanent worker.");
            var workerCount=await ManpowerRoles.Workers(db).AsNoTracking().CountAsync(p=>
                selected.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin,ct);
            if(workerCount!=selected.Count)
                throw new WorkforceRuleException(400,"Only active workers can be permanent.");
        }
        var conflicting=await db.PermanentWorkers.AsNoTracking().AnyAsync(p=>
            p.ReleasedAtUtc==null&&selected.Contains(p.WorkerId)&&p.TeamId!=teamId,ct);
        if(conflicting)throw new WorkforceRuleException(409,
            "This worker is already permanent in another team or under an old site assignment. Release that commitment first.");
        await SetEngineerAsync(db,team,engineerId,ct,selected);
        var now=DateTime.UtcNow;
        var removed=current.Where(p=>!selected.Contains(p.WorkerId)).ToList();
        foreach(var row in removed){row.ReleasedAtUtc=now;row.ReleasedById=actorId;}
        await RevokePendingAsync(db,removed.Select(p=>p.WorkerId).ToArray(),now,ct);
        var newIds=selected.Except(current.Select(p=>p.WorkerId)).ToArray();
        if(newIds.Length>0) {
            var existingNotices=await (from m in db.WorkNoticeMembers.AsNoTracking()
                join n in db.WorkNotices.AsNoTracking() on m.NoticeId equals n.Id
                where newIds.Contains(m.PersonId)&&n.WorkDate>DateTime.Today
                select new {m.PersonId,n.AuthorId}).ToListAsync(ct);
            if(existingNotices.Any(n=>n.AuthorId!=engineerId))
                throw new WorkforceRuleException(409,
                    "A worker already has upcoming work assigned outside the responsible Engineer. Resolve those bookings before making them permanent.");
            foreach(var worker in newIds)
                db.PermanentWorkers.Add(new MmPermanentWorker {
                    TeamId=teamId,WorkerId=worker,EngineerId=engineerId,
                    Company="",Location="" // Team-owned records have no fixed site.
                });
        }
    }

    // Called inside the team/role transaction. Invalidate every unused permit
    // from the previous approver, including when the engineer is cleared.
    public static async Task SetEngineerAsync(ManpowerDbContext db,MmTeam team,
        Guid? engineerId,CancellationToken ct,IReadOnlySet<Guid>? retained=null) {
        var affected=await db.PermanentWorkers.Where(p=>p.TeamId==team.Id&&p.ReleasedAtUtc==null&&
            p.EngineerId!=engineerId).ToListAsync(ct);
        // Retain the historical approver on rows released in this same edit.
        if(retained!=null)affected.RemoveAll(w=>!retained.Contains(w.WorkerId));
        team.ResponsibleEngineerId=engineerId;
        foreach(var worker in affected)worker.EngineerId=engineerId;
        await RevokePendingAsync(db,affected.Select(p=>p.WorkerId).ToArray(),DateTime.UtcNow,ct);
    }

    public static async Task ClearEngineerAsync(ManpowerDbContext db,Guid id,CancellationToken ct) {
        foreach(var team in await db.Teams.Where(t=>t.ResponsibleEngineerId==id).ToListAsync(ct))
            await SetEngineerAsync(db,team,null,ct);
    }

    public async Task ReleaseForDeletedTeamAsync(Guid teamId,Guid? actorId,
        CancellationToken ct=default) {
        var current=await db.PermanentWorkers.Where(p=>
            p.TeamId==teamId&&p.ReleasedAtUtc==null).ToListAsync(ct);
        var now=DateTime.UtcNow;
        foreach(var p in current){p.ReleasedAtUtc=now;p.ReleasedById=actorId;}
        await RevokePendingAsync(db,current.Select(p=>p.WorkerId).ToArray(),now,ct);
    }

    private static async Task RevokePendingAsync(ManpowerDbContext db,Guid[] workers,DateTime now,CancellationToken ct) {
        if(workers.Length==0)return;
        var requests=await db.PermanentWorkRequests.Where(r=>
            workers.Contains(r.WorkerId)&&(r.Status=="pending"||r.Status=="approved"))
            .ToListAsync(ct);
        foreach(var request in requests){request.Status="rejected";request.DecidedAtUtc=now;}
    }
}
