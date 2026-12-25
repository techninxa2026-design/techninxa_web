using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record AttendanceEngineerOption(Guid Id,string Name);
public sealed record AttendanceRoutingOptions(string[] Companies,AttendanceEngineerOption[] Engineers,Guid[] PermanentWorkerIds) {
    public static AttendanceRoutingOptions Empty => new([],[],[]);
}

public static class ManpowerAttendanceRouting
{
    // Companies already used for this Team/Group, including old notices assigned
    // to its workers before team/group context was introduced. No new master list.
    public static async Task<AttendanceRoutingOptions> OptionsAsync(ManpowerDbContext db, Guid groupId, Guid? teamId, Guid? actorId, CancellationToken ct = default)
    {
        var ids = ManpowerTeamWorkspaceAccess.MemberIds(db, groupId, teamId).ToArray();
        var companies = await db.WorkNotices.AsNoTracking().Where(n =>
            (n.GroupId == groupId && (n.TeamId == null || n.TeamId == teamId)) ||
            (teamId != null && n.GroupId == null && n.TeamId == teamId) ||
            (n.GroupId == null && n.TeamId == null && db.WorkNoticeMembers.Any(m => m.NoticeId == n.Id && ids.Contains(m.PersonId))))
            .Select(n => n.Company).Distinct().ToListAsync(ct);
        var permanent = await db.PermanentWorkers.AsNoTracking()
            .Where(p => p.ReleasedAtUtc == null && p.TeamId == teamId && teamId != null && ids.Contains(p.WorkerId))
            .Select(p => new { p.WorkerId, p.Company }).ToListAsync(ct);
        var engineers = await db.People.AsNoTracking().Where(p => p.Id != actorId && p.IsActive && p.DeletedAtUtc == null && !p.IsManpowerAdmin &&
            db.Assignments.Any(a => a.GroupId == groupId && a.PersonId == p.Id && a.Role == "engineer"))
            .OrderBy(p => p.Name).Select(p => new AttendanceEngineerOption(p.Id, p.Name)).ToArrayAsync(ct);
        return new(companies.Concat(permanent.Select(p => p.Company)).Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c).ToArray(),
            engineers, permanent.Select(p => p.WorkerId).Distinct().ToArray());
    }
    public sealed record ReportRoute(
    string Company,
    Guid? EngineerId,
    string ReportOwnerName,
    bool RequiresEngineerApproval
);

    public static ReportRoute? ResolveReport(
        AttendanceRoutingOptions options,
        string? company,
        Guid? selectedPersonId)
    {
        var companyName = "";

        if (!string.IsNullOrWhiteSpace(company))
        {
            var match = options.Companies.FirstOrDefault(c =>
                string.Equals(
                    c,
                    company.Trim(),
                    StringComparison.OrdinalIgnoreCase));

            if (match == null)
                return null;

            companyName = match;
        }

        if (selectedPersonId.HasValue)
        {
            var engineer = options.Engineers.FirstOrDefault(
                e => e.Id == selectedPersonId.Value);

            if (engineer != null)
            {
                return new ReportRoute(
                    companyName,
                    engineer.Id,
                    engineer.Name,
                    true
                );
            }

            // Unknown or non-engineer IDs must be validated
            // against authorized people in the database first.
            return null;
        }

        return new ReportRoute(
            companyName,
            null,
            "Admin",
            false
        );
    }

    public static (string Company, AttendanceEngineerOption? Engineer)?
        Resolve(
            AttendanceRoutingOptions options,
            string? company,
            Guid? engineerId)
    {
        string companyName = "Cytech";

        if (!string.IsNullOrWhiteSpace(company))
        {
            var match = options.Companies.FirstOrDefault(c =>
                string.Equals(
                    c,
                    company.Trim(),
                    StringComparison.OrdinalIgnoreCase));

            if (match == null)
                return null;

            companyName = match;
        }

        AttendanceEngineerOption? engineer = null;

        if (engineerId.HasValue)
        {
            engineer = options.Engineers.FirstOrDefault(
                e => e.Id == engineerId.Value);

            if (engineer == null)
                return null;
        }

        return (companyName, engineer);
    }// Existing unrouted reports retain historical access. New full reports are
    // available only to administrator, submitting supervisor and selected active engineer.
    public static bool CanRead(MmAttendance report, bool admin, Guid? actorId, bool engineerInGroup, bool legacyTeamAccess) =>
        admin || (report.ReviewEngineerId is Guid assigned
            ? actorId == report.PublishedById || actorId == assigned && engineerInGroup
            : engineerInGroup || legacyTeamAccess);

    public static bool CanReview(
        MmAttendance report,
        Guid? actorId,
        bool engineerInGroup)
    {
        if (!engineerInGroup)
            return false;

        // Cytech reports do not require engineer approval.

        if (report.ReviewEngineerId == null &&
            report.ReviewEngineerName == "Cytech")
        {
            return false;
        }

        // Preserve historical reports and selected engineer access.

        return report.ReviewEngineerId == null ||
               report.ReviewEngineerId == actorId;
    }
}
