using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive correction: the permanent flag belongs to a registered team member,
// not to a one-off work notice. Existing site-based permanent records are kept.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261213000200_ManpowerPermanentTeam")]
public sealed class ManpowerPermanentTeamMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmPermanentWorkers',N'U') IS NULL
    THROW 50000, 'Permanent workforce migration must run before team ownership migration.', 1;
IF COL_LENGTH(N'dbo.MmPermanentWorkers', N'TeamId') IS NULL
    ALTER TABLE dbo.MmPermanentWorkers ADD TeamId uniqueidentifier NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmPermanentWorkers')
      AND name=N'IX_MmPermanentWorkers_TeamId_ReleasedAtUtc')
    CREATE INDEX IX_MmPermanentWorkers_TeamId_ReleasedAtUtc
      ON dbo.MmPermanentWorkers(TeamId,ReleasedAtUtc);
""");
    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Permanent assignment history must remain auditable; restore a verified backup.");
}
