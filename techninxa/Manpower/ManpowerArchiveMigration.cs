using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Archive accounts without deleting evidence, attendance, wages or audit trails.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261202010000_ManpowerArchiveAccounts")]
public sealed class ManpowerArchiveMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF COL_LENGTH(N'dbo.MmPeople',N'DeletedAtUtc') IS NULL
    ALTER TABLE dbo.MmPeople ADD DeletedAtUtc datetime2 NULL;
""");
    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Never discard historical workforce archive markers.");
}
