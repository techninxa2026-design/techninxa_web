using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Transactional permanent-worker selection belongs exclusively to team
/// creation/editing. Controllers must surround this call and the corresponding
/// membership update with one SERIALIZABLE SQL transaction.
/// </summary>
public sealed class ManpowerTeamPermanenceService(ManpowerDbContext db) {
    public async Task SyncAsync(Guid teamId,IReadOnlyCollection<Guid> members,
        IReadOnlyCollection<Guid>? permanentMembers,Guid? engineerId,
        Guid? actorId,CancellationToken ct=default) {
        var memberIds=members.Distinct().ToHashSet();
        var current=await db.PermanentWorkers.Where(p=>
            p.TeamId==teamId&&p.ReleasedAtUtc==null).ToListAsync(ct);
        // Old Android clients never send permanentMemberIds. Preserve existing
        // permanent workers unless that worker was removed from the team.
        var selected=(permanentMembers??current.Select(p=>p.WorkerId).ToArray())
            .Distinct().ToHashSet();
        if(selected.Except(memberIds).Any())
            throw new WorkforceRuleException(400,
                "A permanent worker must first be selected as a team member.");
        if(selected.Count>0) {
            if(engineerId is null && current.Count>0 &&
                current.Select(p=>p.EngineerId).Distinct().Count()==1)
                engineerId=current[0].EngineerId;
            if(engineerId is not Guid owner || !memberIds.Contains(owner))
                throw new WorkforceRuleException(400,
                    "Choose a responsible Engineer who is a selected team member.");
            if(selected.Contains(owner))
                throw new WorkforceRuleException(400,
                    "The responsible Engineer cannot be their own permanent worker.");
            var allowed=await db.People.AsNoTracking().AnyAsync(p=>p.Id==owner&&
                p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin&&
                (p.RequestedRole=="engineer"||db.Assignments.Any(a=>a.PersonId==owner&&
                    a.Role=="engineer"&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived))),ct);
            if(!allowed)throw new WorkforceRuleException(400,
                "Responsible Engineer must be registered or assigned as an Engineer.");
            var workerCount=await ManpowerRoles.Workers(db).AsNoTracking().CountAsync(p=>
                selected.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin,ct);
            if(workerCount!=selected.Count)
                throw new WorkforceRuleException(400,"Only active workers can be permanent.");
        }
        var conflicting=await db.PermanentWorkers.AsNoTracking().AnyAsync(p=>
            p.ReleasedAtUtc==null&&selected.Contains(p.WorkerId)&&p.TeamId!=teamId,ct);
        if(conflicting)throw new WorkforceRuleException(409,
            "This worker is already permanent in another team or under an old site assignment. Release that commitment first.");
        if(current.Any(p=>selected.Contains(p.WorkerId)&&p.EngineerId!=engineerId))
            throw new WorkforceRuleException(409,
                "First uncheck permanent and save before transferring a worker to a different Engineer.");
        var now=DateTime.UtcNow;
        var removed=current.Where(p=>!selected.Contains(p.WorkerId)).ToList();
        foreach(var row in removed){row.ReleasedAtUtc=now;row.ReleasedById=actorId;}
        await RevokePendingAsync(removed.Select(p=>p.WorkerId).ToArray(),now,ct);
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
                    TeamId=teamId,WorkerId=worker,EngineerId=engineerId!.Value,
                    Company="",Location="" // Team-owned records have no fixed site.
                });
        }
    }

    public async Task ReleaseForDeletedTeamAsync(Guid teamId,Guid? actorId,
        CancellationToken ct=default) {
        var current=await db.PermanentWorkers.Where(p=>
            p.TeamId==teamId&&p.ReleasedAtUtc==null).ToListAsync(ct);
        var now=DateTime.UtcNow;
        foreach(var p in current){p.ReleasedAtUtc=now;p.ReleasedById=actorId;}
        await RevokePendingAsync(current.Select(p=>p.WorkerId).ToArray(),now,ct);
    }

    private async Task RevokePendingAsync(Guid[] workers,DateTime now,CancellationToken ct) {
        if(workers.Length==0)return;
        var requests=await db.PermanentWorkRequests.Where(r=>
            workers.Contains(r.WorkerId)&&(r.Status=="pending"||r.Status=="approved"))
            .ToListAsync(ct);
        foreach(var request in requests){request.Status="rejected";request.DecidedAtUtc=now;}
    }
}
