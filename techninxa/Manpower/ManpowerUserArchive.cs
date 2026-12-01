using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Soft-delete a non-admin user in one transaction. Historical payroll, approvals,
/// incident authorship and Work Permit evidence remain intact for audit purposes.
/// </summary>
public static class ManpowerUserArchive {
    public static async Task ArchiveAsync(ManpowerDbContext db, MmPerson person,
        CancellationToken cancellationToken=default) {
        if(person.IsManpowerAdmin)
            throw new InvalidOperationException("Manpower administrator accounts cannot be deleted.");
        if(person.DeletedAtUtc is not null)
            throw new InvalidOperationException("This user has already been deleted.");
        await using var tx=await db.Database.BeginTransactionAsync(cancellationToken);
        var now=DateTime.UtcNow;
        person.IsActive=false;
        person.DeletedAtUtc=now;
        var sessions=await db.ApiSessions.Where(s=>s.PersonId==person.Id&&s.RevokedAtUtc==null)
            .ToListAsync(cancellationToken);
        foreach(var session in sessions)session.RevokedAtUtc=now;
        db.TeamMembers.RemoveRange(await db.TeamMembers.Where(t=>t.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        db.Assignments.RemoveRange(await db.Assignments.Where(a=>a.PersonId==person.Id)
            .ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }
}
