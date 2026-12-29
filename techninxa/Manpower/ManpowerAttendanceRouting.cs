using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record AttendanceEngineerOption(Guid Id,string Name);
public sealed record AttendanceRoutingOptions(string[] Companies,AttendanceEngineerOption[] Engineers,Guid[] PermanentWorkerIds,Guid[] WorkerIds) {
    public static AttendanceRoutingOptions Empty => new([],[],[],[]);
}

public static class ManpowerAttendanceRouting
{
    // Apply the same effective role as the team room. A group can have
    // different roles for the same person in different teams.
    public static async Task<Guid[]> WorkerIdsAsync(ManpowerDbContext db,Guid groupId,Guid? teamId,CancellationToken ct=default) {
        var people=ManpowerRoles.Workers(db,groupId).AsNoTracking();
        if(teamId is Guid team){
            var link=await db.GroupTeams.AsNoTracking().SingleOrDefaultAsync(l=>l.GroupId==groupId&&l.TeamId==team,ct);
            if(link==null)return [];
            var roster=await (from member in db.TeamMembers.AsNoTracking()
                join worker in people on member.PersonId equals worker.Id
                where member.TeamId==team
                select new {worker.Id,worker.RequestedRole,Approved=db.TeamRoles
                    .Where(r=>r.GroupTeamId==link.Id&&r.TeamMemberId==member.Id)
                    .Select(r=>r.Role).FirstOrDefault()}).ToListAsync(ct);
            return roster.Where(p=>ManpowerRoles.TeamRole(link.Role,p.RequestedRole,p.Approved)!="engineer")
                .Select(p=>p.Id).ToArray();
        }else{
            if(ManpowerTeamWorkspaceAccess.HasTeamRooms(db,groupId))return [];
            people=people.Where(p=>db.Assignments.Any(a=>a.GroupId==groupId&&a.PersonId==p.Id&&a.Role!="engineer"));
        }
        return await people.Select(p=>p.Id).ToArrayAsync(ct);
    }

    // Companies already used for this Team/Group, including old notices assigned
    // to its workers before team/group context was introduced. No new master list.
    public static async Task<AttendanceRoutingOptions> OptionsAsync(ManpowerDbContext db, Guid groupId, Guid? teamId, Guid? actorId, CancellationToken ct = default)
    {
        var ids = await WorkerIdsAsync(db,groupId,teamId,ct);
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
            engineers, permanent.Select(p => p.WorkerId).Distinct().ToArray(), ids);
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
        var route = Resolve(options, company, selectedPersonId);
        if (route is not { } value) return null;
        return new ReportRoute(value.Company, value.Engineer?.Id,
            value.Engineer?.Name ?? "Cytech", value.Engineer != null);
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
    }

    public static bool IsCytech(MmAttendance report) =>
        report.ReviewEngineerId == null && report.ReviewEngineerName == "Cytech";

    // Existing unrouted reports retain historical access. New full reports are
    // available only to administrator, submitting supervisor and selected active engineer.
    public static bool CanRead(MmAttendance report, bool admin, Guid? actorId, bool engineerInGroup, bool legacyTeamAccess) =>
        admin || (report.ReviewEngineerId is Guid assigned
            ? legacyTeamAccess && actorId.HasValue && actorId == report.PublishedById || actorId == assigned && engineerInGroup
            : IsCytech(report) ? legacyTeamAccess && actorId.HasValue && actorId == report.PublishedById : engineerInGroup || legacyTeamAccess);

    public static bool CanReview(
        MmAttendance report,
        Guid? actorId,
        bool engineerInGroup)
    {
        if (!engineerInGroup)
            return false;

        // Cytech reports do not require engineer approval.

        if (IsCytech(report))
        {
            return false;
        }

        // Preserve historical reports and selected engineer access.

        return report.ReviewEngineerId == null ||
               report.ReviewEngineerId == actorId;
    }
}
