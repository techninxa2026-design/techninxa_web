using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[Table("MmLateAttendanceRequests")]
public sealed class MmLateAttendanceRequest
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid? TeamId { get; set; }
    public Guid RequesterId { get; set; }
    [Column(TypeName="date")] public DateTime WorkDate { get; set; }
    [MaxLength(12)] public string State { get; set; } = "pending";
    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAtUtc { get; set; }
    public Guid? DecidedById { get; set; }
    [MaxLength(120)] public string? DecidedByName { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
}

public sealed record LateAttendanceItem(Guid Id, string RequesterName, string GroupName,
    string? TeamName, DateTime WorkDate, DateTime RequestedAtUtc);

public sealed record AttendanceGate(bool Published, string Status, int? RecheckAfterSeconds = null)
{
    public bool CanPublish => Status is "open" or "approved";
}

public sealed class ManpowerLateAttendanceService(ManpowerDbContext db, ManpowerNotificationService notifications)
{
    public const string LockedMessage =
        "Attendance is locked from 10:30 PM Bangladesh time. Request admin approval for this work date.";

    private IQueryable<MmLateAttendanceRequest> Active(Guid groupId, Guid? teamId, DateTime day) =>
        db.LateAttendanceRequests.Where(x => x.GroupId == groupId && x.TeamId == teamId &&
            x.WorkDate == day.Date && x.ClosedAtUtc == null);

    private bool CanRequest(Guid groupId, Guid? teamId, Guid personId) =>
        db.People.Any(p => p.Id == personId && p.IsActive && p.DeletedAtUtc == null && !p.IsManpowerAdmin) &&
        ManpowerTeamWorkspaceAccess.CanPublish(db, groupId, teamId, personId, false);

    public async Task<AttendanceGate> CheckAsync(Guid groupId, Guid? teamId, DateTime day,
        Guid? personId, bool admin, CancellationToken ct)
    {
        if (await ManpowerAttendancePublication.ExistsAsync(db, groupId, teamId, day, ct))
            return new(true, "published");
        if (admin) return new(false, "open");
        var instant = DateTimeOffset.UtcNow;
        if (!ManpowerAttendanceDeadline.RequiresApproval(day, instant))
        {
            var remaining = ManpowerAttendanceDeadline.Cutoff - ManpowerAttendanceDeadline.LocalTime(instant).TimeOfDay;
            return new(false, "open", (int)Math.Ceiling(remaining.TotalSeconds));
        }
        var state = await Active(groupId, teamId, day).Where(x => x.RequesterId == personId)
            .Select(x => x.State).SingleOrDefaultAsync(ct);
        return new(false, state ?? "locked");
    }

    // The request, decision and publication paths acquire the same workspace/day
    // lock first. One open row per publisher also prevents repeated notifications.
    public async Task<AttendanceGate> RequestAsync(Guid groupId, Guid? teamId, DateTime day,
        Guid personId, string name, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await ManpowerAttendancePublication.ExistsAsync(db, groupId, teamId, day, ct, lockForPublish:true))
            return new(true, "published");
        if (!CanRequest(groupId, teamId, personId)) return new(false, "forbidden");
        if (!ManpowerAttendanceDeadline.RequiresApproval(day, DateTimeOffset.UtcNow))
            return new(false, "open");
        var current = await Active(groupId, teamId, day).SingleOrDefaultAsync(x => x.RequesterId == personId, ct);
        if (current != null)
        {
            if (current.State != "declined") return new(false, current.State);
            // A retry has a new ID. An old browser tab cannot approve the retry.
            current.ClosedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        var request = new MmLateAttendanceRequest {
            GroupId = groupId, TeamId = teamId, WorkDate = day.Date, RequesterId = personId
        };
        db.LateAttendanceRequests.Add(request);
        var scope = await DescribeAsync(request, ct);
        await notifications.EnqueueForAdminsAsync("Late attendance request",
            $"{name} wants to publish attendance for {scope}. Review the request on Overview.",
            "operations", "important", personId, name, groupId, ct, teamId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(false, "pending");
    }

    private async Task<string> DescribeAsync(MmLateAttendanceRequest request, CancellationToken ct)
    {
        var group = await db.Groups.Where(g => g.Id == request.GroupId).Select(g => g.Name).SingleAsync(ct);
        var team = request.TeamId == null ? null :
            await db.Teams.Where(t => t.Id == request.TeamId).Select(t => t.Name).SingleAsync(ct);
        return string.Join(" · ", new[] { group, team, request.WorkDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    public Task<List<LateAttendanceItem>> PendingAsync(CancellationToken ct) =>
        (from request in db.LateAttendanceRequests.AsNoTracking()
         join person in db.People on request.RequesterId equals person.Id
         join site in db.Groups on request.GroupId equals site.Id
         where request.ClosedAtUtc == null && request.State == "pending" &&
               !site.IsArchived && person.IsActive && person.DeletedAtUtc == null && !person.IsManpowerAdmin &&
               (request.TeamId == null
                ? !db.GroupTeams.Any(l => l.GroupId == request.GroupId) &&
                  db.Assignments.Any(a => a.GroupId == request.GroupId && a.PersonId == person.Id && a.Role == "supervisor")
                : db.GroupTeams.Any(l => l.GroupId == request.GroupId && l.TeamId == request.TeamId &&
                    (l.Role == "supervisor" || l.Role == "auto" && person.RequestedRole == "supervisor")) &&
                  db.TeamMembers.Any(m => m.TeamId == request.TeamId && m.PersonId == person.Id))
         orderby request.RequestedAtUtc, request.Id
         select new LateAttendanceItem(request.Id, person.Name, site.Name,
            db.Teams.Where(t => t.Id == request.TeamId).Select(t => t.Name).FirstOrDefault(),
            request.WorkDate, request.RequestedAtUtc)).ToListAsync(ct);

    public async Task<bool> DecideAsync(Guid id, bool approve, Guid? adminId, string adminName, CancellationToken ct)
    {
        var r = await db.LateAttendanceRequests.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == id && x.State == "pending" && x.ClosedAtUtc == null, ct);
        if (r == null || r.RequesterId == adminId) return false;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await ManpowerAttendancePublication.ExistsAsync(db, r.GroupId, r.TeamId, r.WorkDate, ct, lockForPublish:true)
            || !CanRequest(r.GroupId, r.TeamId, r.RequesterId)) return false;
        var state = approve ? "approved" : "declined";
        var count = await db.LateAttendanceRequests.Where(x =>
            x.Id == id && x.ClosedAtUtc == null && x.State == "pending")
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.State, state)
                .SetProperty(x => x.DecidedAtUtc, DateTime.UtcNow)
                .SetProperty(x => x.DecidedById, adminId)
                .SetProperty(x => x.DecidedByName, adminName), ct);
        if (count != 1) return false;
        var scope = await DescribeAsync(r, ct);
        await notifications.EnqueueSystemEventAsync($"Late attendance {state}",
            approve ? $"You can now publish attendance once for {scope}." :
                      $"Your request to publish attendance for {scope} was declined.",
            "operations", "important", adminId, adminName, [r.RequesterId], r.GroupId, ct, r.TeamId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    // Called just before saving inside the publication transaction, after the
    // duplicate check and permit validation. A failed save rolls back the grant.
    public async Task<bool> AuthorizePublicationAsync(Guid groupId, Guid? teamId, DateTime day,
        Guid? personId, bool admin, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("An attendance transaction is required.");
        var requests = Active(groupId, teamId, day);
        if (!admin)
        {
            if (personId is not Guid publisher || !CanRequest(groupId, teamId, publisher)) return false;
            if (ManpowerAttendanceDeadline.RequiresApproval(day, DateTimeOffset.UtcNow) &&
                !await requests.AnyAsync(x => x.RequesterId == publisher && x.State == "approved", ct))
                return false;
        }
        // Any successful report fills this slot, including an admin submission.
        // Deleting a report must never reactivate a previous approval.
        await requests.ExecuteUpdateAsync(update => update.SetProperty(x => x.ClosedAtUtc, DateTime.UtcNow), ct);
        return true;
    }
}
