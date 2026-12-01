using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive migration; existing workers and historical data are preserved.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261201233000_ManpowerRegistrationRoles")]
public sealed class ManpowerRegistrationRolesMigration : Migration
{
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF COL_LENGTH(N'dbo.MmPeople',N'RequestedRole') IS NULL
    ALTER TABLE dbo.MmPeople ADD RequestedRole nvarchar(20) NOT NULL
    CONSTRAINT DF_MmPeople_RequestedRole DEFAULT(N'member');
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Manpower workforce role history must be preserved.");
}
