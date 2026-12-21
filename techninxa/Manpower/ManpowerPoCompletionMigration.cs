using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261221000100_ManpowerPoCompletion")]
public sealed class ManpowerPoCompletionMigration : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
IF COL_LENGTH(N'dbo.MmWorkEvents', N'RequiredWorkerCount') IS NULL
    ALTER TABLE dbo.MmWorkEvents ADD RequiredWorkerCount int NULL;
IF COL_LENGTH(N'dbo.MmWorkEvents', N'CompletedWorkerCount') IS NULL
    ALTER TABLE dbo.MmWorkEvents ADD CompletedWorkerCount int NOT NULL CONSTRAINT DF_MmWorkEvents_CompletedWorkerCount DEFAULT 0;
IF COL_LENGTH(N'dbo.MmAttendance', N'WorkEventId') IS NULL
    ALTER TABLE dbo.MmAttendance ADD WorkEventId uniqueidentifier NULL;
""");
    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException("Restore a verified backup to roll back this additive migration.");
}
