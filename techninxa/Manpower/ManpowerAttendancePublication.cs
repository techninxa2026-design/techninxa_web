using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public static class ManpowerAttendancePublication
{
    public static string DuplicateMessage(DateTime day) =>
        $"Attendance has already been published for this group on {day:yyyy-MM-dd}. Choose another work date.";

    // One current report per group and work date, regardless of team, permit or publisher.
    // Existing reports and their approvals remain intact.
    public static Task<bool> ExistsAsync(ManpowerDbContext db, Guid groupId, DateTime date,
        CancellationToken ct, bool lockForPublish = false)
    {
        var day = date.Date;
        var tomorrow = day.AddDays(1);
        IQueryable<MmAttendance> reports = db.Attendance;
        if (lockForPublish)
        {
            if (db.Database.CurrentTransaction == null)
                throw new InvalidOperationException("Publishing attendance requires a transaction.");
            // Use the existing group/date index. A SQL Server update range lock also
            // protects an empty slot until commit when web and mobile submit together.
            if (db.Database.IsSqlServer())
                reports = db.Attendance.FromSqlRaw(
                    "SELECT * FROM [MmAttendance] WITH (UPDLOCK, HOLDLOCK)");
        }
        return reports.AsNoTracking().AnyAsync(a => a.GroupId == groupId &&
            a.WorkDate >= day && a.WorkDate < tomorrow && !a.IsSuperseded, ct);
    }
}
