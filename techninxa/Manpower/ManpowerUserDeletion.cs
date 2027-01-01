using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Permanently removes a non-admin account and its access links. Business history
/// such as attendance, payroll snapshots, notices, and approvals remains intact.
/// </summary>
public static class ManpowerUserDeletion {
    public static async Task DeleteAsync(ManpowerDbContext db, MmPerson person,
        CancellationToken cancellationToken=default) {
        if(person.IsManpowerAdmin)
            throw new InvalidOperationException("Manpower administrator accounts cannot be deleted.");

        await using var tx=await db.Database.BeginTransactionAsync(cancellationToken);

        await ManpowerTeamPermanenceService.ClearEngineerAsync(db,person.Id,cancellationToken);
        db.ApiSessions.RemoveRange(await db.ApiSessions
            .Where(session=>session.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.TeamMembers.RemoveRange(await db.TeamMembers
            .Where(member=>member.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.Assignments.RemoveRange(await db.Assignments
            .Where(assignment=>assignment.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.NotificationRecipients.RemoveRange(await db.NotificationRecipients
            .Where(recipient=>recipient.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.PushDevices.RemoveRange(await db.PushDevices
            .Where(device=>device.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.WorkNoticeMembers.RemoveRange(await db.WorkNoticeMembers
            .Where(member=>member.PersonId==person.Id)
            .ToListAsync(cancellationToken));

        // Older attendance rows may rely on the account's current hourly rate
        // when no row snapshot exists. Freeze that same value before removing
        // the account so monthly payroll totals remain unchanged.
        var attendanceLines=await db.AttendanceLines
            .Where(line=>line.PersonId==person.Id&&line.RateSnapshot==null)
            .ToListAsync(cancellationToken);
        foreach(var line in attendanceLines)
            line.RateSnapshot=person.HourlyRate;

        // Keep notifications and their author-name snapshot, but remove the FK
        // that would otherwise prevent deleting the account row.
        var authoredNotifications=await db.Notifications
            .Where(notification=>notification.CreatedById==person.Id)
            .ToListAsync(cancellationToken);
        foreach(var notification in authoredNotifications)
            notification.CreatedById=null;

        db.People.Remove(person);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }
}
