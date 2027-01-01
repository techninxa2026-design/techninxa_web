using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed class ManpowerPermanentWorkService(ManpowerDbContext db,
    ManpowerNotificationService notifications) {
    private IQueryable<MmAssignment> ActiveAssignments =>
        db.Assignments.Where(a=>db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived));

    public bool IsEngineer(Guid? actor) => actor is Guid id &&
        ActiveAssignments.Any(a=>a.PersonId==id&&a.Role=="engineer");

    public bool CanSchedule(Guid? actor,bool admin) => admin || actor is Guid id &&
        ActiveAssignments.Any(a=>a.PersonId==id&&(a.Role=="engineer"||a.Role=="supervisor"));

    private static bool SameSite(string company,string location,string otherCompany,string otherLocation) =>
        string.Equals(company.Trim(),otherCompany.Trim(),StringComparison.OrdinalIgnoreCase) &&
        string.Equals(location.Trim(),otherLocation.Trim(),StringComparison.OrdinalIgnoreCase);

    private static bool MatchesRequest(MmPermanentWorkRequest r,Guid requester,
        Guid? team,string company,string location,DateTime date) =>
        r.RequesterId==requester && r.TeamId==team && r.WorkDate==date.Date &&
        SameSite(r.Company,r.Location,company,location);

    private static void ValidateSite(string company,string location,DateTime date) {
        if(string.IsNullOrWhiteSpace(company)||company.Trim().Length>160 ||
           string.IsNullOrWhiteSpace(location)||location.Trim().Length>250 || date==default)
            throw new WorkforceRuleException(400,"Company, work location and date are required.");
    }

    private async Task ValidateTeamAsync(Guid? actor,bool admin,Guid? teamId,
        IReadOnlyCollection<Guid> workers,CancellationToken ct) {
        if(!CanSchedule(actor,admin))
            throw new WorkforceRuleException(403,"Engineer, Supervisor or Admin access is required.");
        if(workers.Count==0)
            throw new WorkforceRuleException(400,"Select at least one worker.");
        if(teamId is Guid team) {
            if(!await db.Teams.AnyAsync(t=>t.Id==team,ct))
                throw new WorkforceRuleException(400,"Choose a valid team.");
            if(!admin && (actor is not Guid id ||
                !(await ManpowerTeamWorkspaceAccess.SchedulingTeamsAsync(db,id,ct)).Contains(team)))
                throw new WorkforceRuleException(403,"Only your assigned team is permitted.");
            var count=await db.TeamMembers.AsNoTracking().Where(t=>
                t.TeamId==team&&workers.Contains(t.PersonId) &&
                db.People.Any(p=>p.Id==t.PersonId&&p.IsActive&&p.DeletedAtUtc==null))
                .Select(t=>t.PersonId).Distinct().CountAsync(ct);
            if(count!=workers.Count)
                throw new WorkforceRuleException(400,"Selected workers must be active members of that team.");
        } else if(!admin) {
            throw new WorkforceRuleException(400,"Choose your responsible team.");
        }
        if(await ManpowerRoles.Workers(db).CountAsync(p=>workers.Contains(p.Id),ct)!=workers.Count)
            throw new WorkforceRuleException(400,"Choose active workers only.");
    }

    // Safe for both browser and mobile: only the owner sees their assignment details.
    public async Task<List<MmPermanentWorker>> VisiblePermanentAsync(Guid? actor,
        bool admin,CancellationToken ct=default) {
        if(!CanSchedule(actor,admin))
            throw new WorkforceRuleException(403,"Workforce management permission required.");
        return await db.PermanentWorkers.AsNoTracking()
            .Where(p=>p.ReleasedAtUtc==null&&(admin||actor.HasValue&&p.EngineerId==actor))
            .OrderBy(p=>p.Company).ThenBy(p=>p.WorkerId).Take(500).ToListAsync(ct);
    }

    public async Task<List<MmPermanentWorkRequest>> VisibleRequestsAsync(Guid? actor,
        bool admin,CancellationToken ct=default) {
        if(!CanSchedule(actor,admin))
            throw new WorkforceRuleException(403,"Workforce management permission required.");
        return await db.PermanentWorkRequests.AsNoTracking()
            .Where(p=>admin||p.EngineerId==actor||p.RequesterId==actor)
            .OrderByDescending(p=>p.RequestedAtUtc).Take(500).ToListAsync(ct);
    }

    // Used during the existing SERIALIZABLE work-notice transaction. No client
    // checkbox or role-claimed ID can bypass this gate.
    public async Task VerifyNoticePermissionAsync(Guid? actor,bool admin,
        Guid? teamId,DateTime date,IReadOnlyCollection<Guid> workers,
        string company,string location,CancellationToken ct=default) {
        ValidateSite(company,location,date);
        if(!CanSchedule(actor,admin))throw new WorkforceRuleException(403,"Publisher access required.");
        var permanents=await db.PermanentWorkers.AsNoTracking()
            .Where(p=>p.ReleasedAtUtc==null&&workers.Contains(p.WorkerId)).ToListAsync(ct);
        if(permanents.Count==0)return;
        var approvals=await db.PermanentWorkRequests.AsNoTracking()
            .Where(r=>r.Status=="approved"&&r.WorkDate==date.Date&&
                workers.Contains(r.WorkerId)).ToListAsync(ct);
        foreach(var owner in permanents) {
            if(!owner.EngineerId.HasValue)
                throw new WorkforceRuleException(409,"This permanent worker has no team engineer. Ask an admin to assign one in Teams before requesting outside work.");
            if(owner.EngineerId==actor || owner.TeamId==null && SameSite(owner.Company,owner.Location,company,location))
                continue;
            var requester=actor??(admin?Guid.Empty:throw new WorkforceRuleException(403,"Sign in to request Engineer approval."));
            if(!approvals.Any(r=>r.EngineerId==owner.EngineerId&&r.WorkerId==owner.WorkerId&&
                MatchesRequest(r,requester,teamId,company,location,date)))
                throw new WorkforceRuleException(409,
                    "A selected permanent worker requires their Engineer's approval for this site. Request approval before publishing.");
        }
    }

    // Must be called inside the same SERIALIZABLE transaction as VerifyNotice
    // and notice insertion. Consumes one-use Engineer approvals atomically.
    public async Task ApplyNoticePermissionsAsync(Guid? actor,bool admin,Guid? teamId,
        DateTime date,IReadOnlyCollection<Guid> workers,IReadOnlyCollection<Guid> markPermanent,
        string company,string location,CancellationToken ct=default) {
        if(markPermanent.Count>0)
            throw new WorkforceRuleException(400,
                "Permanent workers are selected in Create/Edit Team, not in a work notice.");
        await VerifyNoticePermissionAsync(actor,admin,teamId,date,workers,company,location,ct);
        var existing=await db.PermanentWorkers.Where(p=>
            p.ReleasedAtUtc==null&&workers.Contains(p.WorkerId)).ToListAsync(ct);
        var approvals=await db.PermanentWorkRequests.Where(r=>
            r.Status=="approved"&&r.WorkDate==date.Date&&workers.Contains(r.WorkerId)).ToListAsync(ct);
        foreach(var owner in existing) {
            if(!owner.EngineerId.HasValue)
                throw new WorkforceRuleException(409,"This permanent worker has no team engineer. Ask an admin to assign one in Teams before requesting outside work.");
            if(owner.EngineerId==actor || owner.TeamId==null && SameSite(owner.Company,owner.Location,company,location))
                continue;
            var permit=approvals.First(r=>r.EngineerId==owner.EngineerId&&
                r.WorkerId==owner.WorkerId&&MatchesRequest(r,actor??Guid.Empty,teamId,company,location,date));
            permit.Status="used";permit.ConsumedAtUtc=DateTime.UtcNow;
        }

    }

    private async Task AssertEngineerWorkerAsync(Guid engineer,Guid worker,
        Guid? teamId,CancellationToken ct) {
        if(!IsEngineer(engineer))
            throw new WorkforceRuleException(403,"Engineer role required.");
        if(teamId is not Guid team ||
           !await db.TeamMembers.AnyAsync(t=>t.PersonId==engineer&&t.TeamId==team,ct) ||
           !await db.TeamMembers.AnyAsync(t=>t.PersonId==worker&&t.TeamId==team,ct) ||
           !await db.People.AnyAsync(p=>p.Id==worker&&!p.IsManpowerAdmin&&p.IsActive&&p.DeletedAtUtc==null,ct) ||
           !await ActiveAssignments.AnyAsync(a=>a.PersonId==engineer&&a.Role=="engineer"&&
               db.Assignments.Any(w=>w.GroupId==a.GroupId&&w.PersonId==worker&&w.Role=="member"),ct))
            throw new WorkforceRuleException(403,
                "Permanent ownership requires the Engineer and worker to share a team and active group.");
        if(!await ManpowerRoles.Workers(db).AnyAsync(p=>p.Id==worker,ct))
            throw new WorkforceRuleException(400,"Choose an active worker.");
    }

    private async Task AssertNoFutureOtherSiteNoticeAsync(Guid worker,
        string company,string location,CancellationToken ct) {
        var booked=await (from m in db.WorkNoticeMembers.AsNoTracking()
            join n in db.WorkNotices.AsNoTracking() on m.NoticeId equals n.Id
            where m.PersonId==worker&&n.WorkDate>=DateTime.Today
            select new {n.Company,n.Location}).ToListAsync(ct);
        if(booked.Any(n=>!SameSite(n.Company,n.Location,company,location)))
            throw new WorkforceRuleException(409,
                "Worker has an upcoming assignment at another site; resolve it before making them permanent.");
    }

    public async Task SetPermanentAsync(Guid? actor,bool admin,Guid worker,Guid? teamId,
        string company,string location,bool active,CancellationToken ct=default) {
        if(admin||actor is not Guid engineer||!IsEngineer(engineer))
            throw new WorkforceRuleException(403,"Only an Engineer may manage their permanent workers.");
        ValidateSite(company,location,DateTime.Today);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var prior=await db.PermanentWorkers.SingleOrDefaultAsync(p=>
            p.WorkerId==worker&&p.ReleasedAtUtc==null,ct);
        if(active)
            throw new WorkforceRuleException(410,
                "Set permanent status in Create/Edit Team, not from Public notices.");
        if(active) {
            await AssertEngineerWorkerAsync(engineer,worker,teamId,ct);
            if(prior is not null) {
                if(prior.EngineerId!=engineer ||
                    !SameSite(prior.Company,prior.Location,company,location))
                    throw new WorkforceRuleException(409,
                        "Worker already has a permanent Engineer/site. Release first.");
            } else {
                await AssertNoFutureOtherSiteNoticeAsync(worker,company,location,ct);
                db.PermanentWorkers.Add(new MmPermanentWorker {
                    WorkerId=worker,EngineerId=engineer,Company=company.Trim(),
                    Location=location.Trim()
                });
            }
        } else {
            if(prior is null||prior.EngineerId!=engineer)
                throw new WorkforceRuleException(403,"Only the owning Engineer may release a worker.");
            if(prior.TeamId is not null)
                throw new WorkforceRuleException(409,
                    "Team-owned permanent status must be removed from Edit Team.");
            prior.ReleasedAtUtc=DateTime.UtcNow;prior.ReleasedById=engineer;
            var obsolete=await db.PermanentWorkRequests.Where(r=>r.WorkerId==worker&&
                r.EngineerId==engineer&&(r.Status=="pending"||r.Status=="approved")).ToListAsync(ct);
            foreach(var r in obsolete){r.Status="rejected";r.DecidedAtUtc=DateTime.UtcNow;}
        }
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> RequestForNoticeAsync(Guid? actor,bool admin,Guid? teamId,
        DateTime day,IReadOnlyCollection<Guid> workers,string company,string location,
        CancellationToken ct=default) {
        ValidateSite(company,location,day);
        if(teamId is null)
            throw new WorkforceRuleException(400,"Choose a team before requesting outside-site approval.");
        await ValidateTeamAsync(actor,admin,teamId,workers,ct);
        var requester=actor??(admin?Guid.Empty:throw new WorkforceRuleException(403,
            "Sign in to request Engineer approval."));
        if(day.Date<DateTime.Today)
            throw new WorkforceRuleException(400,"Approval requests must be for today or a future work date.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var permanents=await db.PermanentWorkers.AsNoTracking().Where(p=>
            p.ReleasedAtUtc==null&&workers.Contains(p.WorkerId)).ToListAsync(ct);
        var old=await db.PermanentWorkRequests.Where(r=>
            r.RequesterId==requester&&r.WorkDate==day.Date&&workers.Contains(r.WorkerId)&&
            (r.Status=="pending"||r.Status=="approved")).ToListAsync(ct);
        var count=0;
        foreach(var p in permanents) {
            if(p.EngineerId is not Guid approver)
                throw new WorkforceRuleException(409,"This permanent worker has no team engineer. Ask an admin to assign one in Teams before requesting outside work.");
            if(approver==requester||p.TeamId==null&&SameSite(p.Company,p.Location,company,location))
                continue;
            if(old.Any(r=>r.WorkerId==p.WorkerId&&r.EngineerId==p.EngineerId&&
                MatchesRequest(r,requester,teamId,company,location,day)))continue;
            if(!await db.People.AnyAsync(w=>w.Id==p.EngineerId&&w.IsActive&&w.DeletedAtUtc==null,ct))
                throw new WorkforceRuleException(409,
                    "An owning Engineer is inactive; contact the administrator.");
            db.PermanentWorkRequests.Add(new MmPermanentWorkRequest {
                WorkerId=p.WorkerId,EngineerId=approver,RequesterId=requester,
                TeamId=teamId,Company=company.Trim(),Location=location.Trim(),WorkDate=day.Date
            });
            var requesterName=requester==Guid.Empty?"Cytech Administrator":
                await db.People.Where(x=>x.Id==requester)
                    .Select(x=>x.Name).FirstOrDefaultAsync(ct)??"A scheduler";
            await notifications.EnqueueSystemEventAsync("Permanent worker approval requested",
                $"{requesterName} requested a temporary site assignment for a permanent worker on {day:dd MMM yyyy}. Review it under Public notices.",
                "operations","important",requester==Guid.Empty?null:requester,
                requesterName,[approver],ct:ct);
            count++;
        }
        if(count==0)
            throw new WorkforceRuleException(409,
                "No new outside-site approvals are needed. Publish the notice, or check existing requests.");
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }

    public async Task ReviewAsync(Guid? actor,bool admin,Guid requestId,bool approve,
        CancellationToken ct=default) {
        var request=await db.PermanentWorkRequests.SingleOrDefaultAsync(r=>r.Id==requestId,ct);
        if(request is null)throw new WorkforceRuleException(404,"Approval request not found.");
        if(admin||actor is not Guid engineer||request.EngineerId!=engineer)
            throw new WorkforceRuleException(403,"Only the owning Engineer can approve outside work.");
        if(!IsEngineer(engineer))
            throw new WorkforceRuleException(403,
                "Only an active Engineer group member may approve outside work.");
        if(!await db.People.AnyAsync(p=>p.Id==engineer&&p.IsActive&&p.DeletedAtUtc==null,ct))
            throw new WorkforceRuleException(403,"The Engineer account is inactive.");
        if(request.Status!="pending")
            throw new WorkforceRuleException(409,"This request is no longer pending.");
        var owner=await db.PermanentWorkers.AsNoTracking().SingleOrDefaultAsync(p=>
            p.WorkerId==request.WorkerId&&p.ReleasedAtUtc==null,ct);
        if(owner?.EngineerId!=engineer)
            throw new WorkforceRuleException(409,"Permanent ownership changed; the old request is invalid.");
        if(request.WorkDate.Date<DateTime.Today)
            throw new WorkforceRuleException(409,"Requests for past work dates cannot be approved.");
        request.Status=approve?"approved":"rejected";
        request.DecidedAtUtc=DateTime.UtcNow;
        await notifications.EnqueueSystemEventAsync(approve?"Outside work approved":"Outside work declined",
            approve?"Engineer granted one-time approval. Publish your work notice for the approved site and date.":
                "Engineer declined your permanent worker assignment request.",
            "operations","important",engineer,"Engineer",
            request.RequesterId==Guid.Empty?Array.Empty<Guid>():new[]{request.RequesterId},ct:ct);
        await SaveAsync(ct);
    }

    private async Task SaveAsync(CancellationToken ct) {
        try {await db.SaveChangesAsync(ct);}
        catch(DbUpdateConcurrencyException) {
            throw new WorkforceRuleException(409,"Permanent workforce record was modified. Refresh and retry.");
        } catch(DbUpdateException) {
            throw new WorkforceRuleException(409,"A conflicting permanent assignment or approval exists. Refresh and retry.");
        }
    }
}
