using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261221000200_ManpowerAttendanceRouting")]
public sealed class ManpowerAttendanceRoutingMigration : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
IF COL_LENGTH(N'dbo.MmAttendance', N'WorkedUnderCompany') IS NULL
    ALTER TABLE dbo.MmAttendance ADD WorkedUnderCompany nvarchar(160) NOT NULL CONSTRAINT DF_MmAttendance_WorkedUnderCompany DEFAULT '';
IF COL_LENGTH(N'dbo.MmAttendance', N'ReviewEngineerId') IS NULL
    ALTER TABLE dbo.MmAttendance ADD ReviewEngineerId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.MmAttendance', N'ReviewEngineerName') IS NULL
    ALTER TABLE dbo.MmAttendance ADD ReviewEngineerName nvarchar(120) NOT NULL CONSTRAINT DF_MmAttendance_ReviewEngineerName DEFAULT '';
UPDATE n SET n.Message=CONCAT(w.Title, ' starts ', CONVERT(varchar(10),w.StartDate,23), '.')
FROM dbo.MmNotifications n INNER JOIN dbo.MmWorkEvents w ON w.Id=n.WorkEventId;
""");
    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException("Restore a verified backup to roll back this additive migration.");
}
