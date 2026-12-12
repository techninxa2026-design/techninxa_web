using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed class WorkforceRuleException(int statusCode, string message) : Exception(message) {
    public int StatusCode { get; } = statusCode;
}

public sealed record WorkerAvailability(Guid WorkerId, string WorkerName, bool Available,
    string Status, string? TeamName, string? Company);

/// <summary>Authoritative server-only scheduling and two-stage leave/appeal workflow.
/// Date-level commitments (not time-slot commitments) are intentional.
/// Other teams' names and client assignments are never projected to non-members.
/// </summary>
public sealed class ManpowerSchedulingService(
    ManpowerDbContext db, ManpowerNotificationService notifications,
    ManpowerPermanentWorkService permanentWork) {
    public static readonly IReadOnlyDictionary<string,string> AppealCategories =
        new Dictionary<string,string> {
            ["illness"]="Illness / sick leave",
            ["family_emergency"]="Family emergency",
            ["urgent_personal"]="Urgent personal matter",
            ["medical_appointment"]="Medical appointment",
            ["transport_issue"]="Transport disruption",
            ["other"]="Other reason"
        };

    private IQueryable<MmAssignment> ActiveAssignments =>
        db.Assignments.Where(a=>db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived));

    public bool CanViewAvailability(Guid? userId, bool admin) => admin || userId is Guid id &&
        ActiveAssignments.Any(a=>a.PersonId==id &&
            (a.Role=="supervisor"||a.Role=="engineer"));

    public bool CanPublishNotice(Guid? userId, bool admin) => CanViewAvailability(userId,admin);

    public bool CanSubmitAppeal(Guid? userId, bool admin) => !admin && userId is Guid id &&
        ActiveAssignments.Any(a=>a.PersonId==id&&a.Role=="member");

    public Task<List<Guid>> VisibleNoticeTeamIdsAsync(Guid? userId, bool admin, CancellationToken ct=default) =>
        admin ? db.Teams.Select(t=>t.Id).ToListAsync(ct) :
        userId is Guid id && CanViewAvailability(userId,false) ?
            db.TeamMembers.Where(t=>t.PersonId==id).Select(t=>t.TeamId).ToListAsync(ct) :
            Task.FromResult(new List<Guid>());

    public async Task<List<WorkerAvailability>> AvailabilityAsync(Guid? userId, bool admin,
        DateTime day, CancellationToken ct=default) {
        if(!CanViewAvailability(userId,admin))
            throw new WorkforceRuleException(403,"Supervisor, Engineer or Admin access required.");
        var date=day.Date;
        var visibleTeams=(await VisibleNoticeTeamIdsAsync(userId,admin,ct)).ToHashSet();
        var workers=await db.People.AsNoTracking()
            .Where(p=>p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin &&
                db.TeamMembers.Any(t=>t.PersonId==p.Id))
            .OrderBy(p=>p.Name).Select(p=>new {p.Id,p.Name}).ToListAsync(ct);
        var booked=await (from n in db.WorkNotices.AsNoTracking()
            join m in db.WorkNoticeMembers.AsNoTracking() on n.Id equals m.NoticeId
            where n.WorkDate==date
            select new {m.PersonId,n.TeamId,n.Company}).ToListAsync(ct);
        var teamNames=await db.Teams.AsNoTracking()
            .Where(t=>visibleTeams.Contains(t.Id))
            .ToDictionaryAsync(t=>t.Id,t=>t.Name,ct);
        var permanentOwners=(await db.PermanentWorkers.AsNoTracking()
            .Where(p=>p.ReleasedAtUtc==null).Select(p=>new{p.WorkerId,p.EngineerId})
            .ToListAsync(ct)).ToDictionary(p=>p.WorkerId,p=>p.EngineerId);
        var leaves=(await db.Appeals.AsNoTracking().Where(a=>a.WorkDate==date &&
            a.CancelledAtUtc==null&&a.EngineerDecision=="approved"&&a.AdminDecision=="approved")
            .Select(a=>a.MemberId).ToListAsync(ct)).ToHashSet();
        return workers.Select(worker=>{
            // Finalized leave overrides prior bookings; a pending appeal does not.
            if(leaves.Contains(worker.Id))
                return new WorkerAvailability(worker.Id,worker.Name,false,"approved_leave",null,null);
            var assignments=booked.Where(b=>b.PersonId==worker.Id).ToList();
            if(assignments.Count==0) {
                if(permanentOwners.TryGetValue(worker.Id,out var ownerId)&&ownerId!=userId)
                    return new WorkerAvailability(worker.Id,worker.Name,false,
                        "permanent_approval_required",null,null);
                return new WorkerAvailability(worker.Id,worker.Name,true,"available",null,null);
            }
            // Mixed/legacy/other-team bookings remain opaque, even when one
            // of the bookings belongs to a team that the viewer can access.
            var readable=assignments.All(a=>a.TeamId is Guid team && teamNames.ContainsKey(team));
            var oneTeam=assignments.Select(a=>a.TeamId).Distinct().Count()==1;
            return new WorkerAvailability(worker.Id,worker.Name,false,"assigned",
                readable&&oneTeam ? teamNames[assignments[0].TeamId!.Value] : null,
                admin&&readable&&oneTeam ? assignments[0].Company : null);
        }).ToList();
    }

    public async Task CheckNoticeAsync(Guid? userId,bool admin,Guid? teamId,DateTime day,
        IReadOnlyCollection<Guid> workers,string company,string location,CancellationToken ct=default) {
        if(!CanPublishNotice(userId,admin))
            throw new WorkforceRuleException(403,"You are not allowed to publish work notices.");
        if(workers.Count==0 || day==default)
            throw new WorkforceRuleException(400,"Choose a work date and at least one worker.");
        if(teamId is Guid tid) {
            var allowed=await VisibleNoticeTeamIdsAsync(userId,admin,ct);
            if(!allowed.Contains(tid))
                throw new WorkforceRuleException(403,"You may publish only to your assigned team.");
            var members=await db.TeamMembers.Where(t=>t.TeamId==tid&&workers.Contains(t.PersonId))
                .Select(t=>t.PersonId).Distinct().CountAsync(ct);
            if(members!=workers.Count)
                throw new WorkforceRuleException(400,"Every selected worker must belong to the chosen team.");
        } else if(!admin && userId is Guid nonAdmin &&
            ActiveAssignments.Any(a=>a.PersonId==nonAdmin&&a.Role=="engineer")) {
            // An Engineer's first notice cannot be an unscoped company-wide booking.
            // Existing supervisor clients may still omit TeamId for compatibility.
            var supervisor=ActiveAssignments.Any(a=>a.PersonId==nonAdmin&&a.Role=="supervisor");
            if(!supervisor)
                throw new WorkforceRuleException(400,"Choose the team responsible for this notice.");
        }
        var booked=await db.WorkNoticeMembers.AsNoTracking().AnyAsync(m=>workers.Contains(m.PersonId) &&
            db.WorkNotices.Any(n=>n.Id==m.NoticeId&&n.WorkDate==day.Date),ct);
        if(booked)throw new WorkforceRuleException(409,
            "One or more workers already have a work notice on this date. Choose another date or crew.");
        var leave=await db.Appeals.AsNoTracking().AnyAsync(a=>workers.Contains(a.MemberId) &&
            a.WorkDate==day.Date&&a.CancelledAtUtc==null&&
            a.EngineerDecision=="approved"&&a.AdminDecision=="approved",ct);
        if(leave)throw new WorkforceRuleException(409,
            "A selected worker has an approved appeal for this date.");
        await permanentWork.VerifyNoticePermissionAsync(userId,admin,teamId,day,workers,
            company,location,ct);
    }

    public async Task<List<MmAppeal>> AppealsAsync(Guid? userId,bool admin,CancellationToken ct=default) {
        if(!admin&&userId is null)throw new WorkforceRuleException(403,"Sign in first.");
        var engineerGroups=admin?[]:await ActiveAssignments
            .Where(a=>a.PersonId==userId&&a.Role=="engineer")
            .Select(a=>a.GroupId).ToListAsync(ct);
        return await db.Appeals.AsNoTracking()
            .Where(a=>admin || a.MemberId==userId || engineerGroups.Contains(a.GroupId))
            .OrderByDescending(a=>a.CreatedAtUtc).Take(300).ToListAsync(ct);
    }

    public bool CanEngineerReview(Guid? userId,bool admin,Guid groupId) => !admin &&
        userId is Guid id && ActiveAssignments.Any(a=>a.GroupId==groupId&&a.PersonId==id&&a.Role=="engineer");

    public async Task<MmAppeal> SubmitAppealAsync(Guid memberId,Guid groupId,DateTime day,
        string? category,string? explanation,CancellationToken ct=default) {
        if(!CanSubmitAppeal(memberId,false) ||
            !ActiveAssignments.Any(a=>a.PersonId==memberId&&a.GroupId==groupId&&a.Role=="member"))
            throw new WorkforceRuleException(403,"An assigned group member must submit this appeal.");
        if(day.Date<DateTime.Today.AddDays(-7)||day.Date>DateTime.Today.AddDays(90))
            throw new WorkforceRuleException(400,"Choose a date within the last seven or next ninety days.");
        if(category is null || !AppealCategories.ContainsKey(category))
            throw new WorkforceRuleException(400,"Choose a valid appeal reason.");
        var clean=(explanation??"").Trim();
        if(clean.Length>1000 || category=="other"&&clean.Length<5)
            throw new WorkforceRuleException(400,"Provide a short explanation (up to 1,000 characters).");
        // Without an assigned Engineer the required first approval is impossible.
        // Reject the request instead of leaving a member with an unreviewable appeal.
        var engineerIds=await notifications.GetActiveGroupRecipientIdsAsync(
            groupId,["engineer"],memberId,ct);
        if(engineerIds.Count==0)
            throw new WorkforceRuleException(409,
                "This group needs an assigned Engineer before appeals can be reviewed.");
        // Read and insert while holding SERIALIZABLE isolation to prevent
        // duplicate active appeals for the same member/group/date.
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var exists=await db.Appeals.AnyAsync(a=>a.MemberId==memberId&&a.GroupId==groupId&&
            a.WorkDate==day.Date&&a.CancelledAtUtc==null&&
            a.EngineerDecision!="rejected"&&a.AdminDecision!="rejected",ct);
        if(exists)throw new WorkforceRuleException(409,"You already have an active appeal for this date and group.");
        var appeal=new MmAppeal{MemberId=memberId,GroupId=groupId,WorkDate=day.Date,
            Category=category,Explanation=clean};
        db.Appeals.Add(appeal);
        var memberName=await db.People.Where(p=>p.Id==memberId)
            .Select(p=>p.Name).FirstOrDefaultAsync(ct)??"A member";
        var adminIds=await notifications.GetActiveAdminIdsAsync(memberId,ct);
        await notifications.EnqueueSystemEventAsync("New member appeal",
            $"{memberName} submitted an appeal. Open Appeals to review.",
            "operations","important",memberId,memberName,
            engineerIds.Concat(adminIds),groupId,ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return appeal;
    }

    public async Task<MmAppeal> CancelAsync(Guid memberId,Guid id,CancellationToken ct=default) {
        var appeal=await db.Appeals.SingleOrDefaultAsync(a=>a.Id==id,ct);
        if(appeal is null)throw new WorkforceRuleException(404,"Appeal not found.");
        if(appeal.MemberId!=memberId)throw new WorkforceRuleException(403,"You may cancel only your appeal.");
        if(appeal.Status is "rejected" or "approved" or "cancelled")
            throw new WorkforceRuleException(409,"Only appeals awaiting a decision can be cancelled.");
        appeal.CancelledAtUtc=DateTime.UtcNow;
        var engineerIds=await notifications.GetActiveGroupRecipientIdsAsync(appeal.GroupId,["engineer"],memberId,ct);
        var adminIds=await notifications.GetActiveAdminIdsAsync(memberId,ct);
        await notifications.EnqueueSystemEventAsync("Appeal cancelled",
            "A member cancelled a pending appeal. Open Appeals for the audit record.",
            "operations","normal",memberId,"Member",
            engineerIds.Concat(adminIds),appeal.GroupId,ct);
        await PersistDecisionAsync(ct);
        return appeal;
    }

    public async Task<MmAppeal> DecideAsync(Guid? reviewerId,bool admin,Guid id,
        string stage,bool approve,CancellationToken ct=default) {
        var appeal=await db.Appeals.SingleOrDefaultAsync(a=>a.Id==id,ct);
        if(appeal is null)throw new WorkforceRuleException(404,"Appeal not found.");
        // Authorize before disclosing workflow state. Unauthorized users must
        // never learn whether a guessed appeal ID was approved or cancelled.
        if(stage=="engineer"&&!CanEngineerReview(reviewerId,admin,appeal.GroupId))
            throw new WorkforceRuleException(403,"Only an assigned group Engineer may review this appeal.");
        if(stage=="admin"&&!admin)
            throw new WorkforceRuleException(403,"Admin approval is required.");
        if(stage is not ("admin" or "engineer"))
            throw new WorkforceRuleException(400,"Invalid approval stage.");
        if(appeal.Status is "cancelled" or "rejected" or "approved")
            throw new WorkforceRuleException(409,"This appeal is already finalized.");
        if(stage=="engineer") {
            if(!CanEngineerReview(reviewerId,admin,appeal.GroupId))
                throw new WorkforceRuleException(403,"Only an assigned group Engineer may review this appeal.");
            if(appeal.EngineerDecision!="pending")
                throw new WorkforceRuleException(409,"Engineer review was already completed.");
            appeal.EngineerDecision=approve?"approved":"rejected";
            appeal.EngineerId=reviewerId;appeal.EngineerDecidedAtUtc=DateTime.UtcNow;
        } else if(stage=="admin") {
            if(!admin)throw new WorkforceRuleException(403,"Admin approval is required.");
            if(appeal.EngineerDecision!="approved"||appeal.AdminDecision!="pending")
                throw new WorkforceRuleException(409,"Engineer approval must precede Admin approval.");
            appeal.AdminDecision=approve?"approved":"rejected";
            appeal.AdminId=reviewerId;appeal.AdminDecidedAtUtc=DateTime.UtcNow;
        } else throw new WorkforceRuleException(400,"Invalid approval stage.");
        var recipients=new List<Guid>{appeal.MemberId};
        if(stage=="engineer")recipients.AddRange(await notifications.GetActiveAdminIdsAsync(reviewerId,ct));
        await notifications.EnqueueSystemEventAsync(
            approve ? (stage=="admin"?"Appeal fully approved":"Appeal awaiting Admin approval") : "Appeal rejected",
            approve ? (stage=="admin"?"Both approvals are complete.":"Engineer approved; final Admin review is still required.") :
                "Your appeal was rejected. Open Appeals to review the status.",
            "operations","important",reviewerId,"Cytech Manpower",
            recipients.Distinct(),appeal.GroupId,ct);
        await PersistDecisionAsync(ct);
        return appeal;
    }

    private async Task PersistDecisionAsync(CancellationToken ct) {
        try { await db.SaveChangesAsync(ct); }
        catch(DbUpdateConcurrencyException) {
            throw new WorkforceRuleException(409,"Appeal changed meanwhile. Refresh before acting.");
        }
    }
}
