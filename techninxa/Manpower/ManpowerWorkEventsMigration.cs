using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive, repeat-safe deployment migration. Work-event documents remain
// inside SQL backups and are never exposed through a public static directory.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261214000200_ManpowerWorkEvents")]
public sealed class ManpowerWorkEventsMigration : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
IF COL_LENGTH(N'dbo.MmNotifications', N'WorkEventId') IS NULL
    ALTER TABLE dbo.MmNotifications ADD WorkEventId uniqueidentifier NULL;
IF OBJECT_ID(N'dbo.MmWorkEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmWorkEvents (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmWorkEvents PRIMARY KEY,
        GroupId uniqueidentifier NOT NULL,
        TeamId uniqueidentifier NOT NULL,
        Title nvarchar(160) NOT NULL,
        Description nvarchar(3000) NOT NULL,
        StartDate datetime2 NOT NULL,
        PlannedEndDate datetime2 NULL,
        EndedAtUtc datetime2 NULL,
        EndedById uniqueidentifier NULL,
        StartReminderSentAtUtc datetime2 NULL,
        EndReminderSentAtUtc datetime2 NULL,
        CreatedById uniqueidentifier NULL,
        CreatedByName nvarchar(120) NOT NULL,
        CreatedAtUtc datetime2 NOT NULL,
        DocumentName nvarchar(180) NULL,
        DocumentType nvarchar(100) NULL,
        DocumentBytes varbinary(max) NULL,
        RowVersion rowversion NOT NULL
    );
END;
IF OBJECT_ID(N'dbo.MmWorkEventMembers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmWorkEventMembers (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmWorkEventMembers PRIMARY KEY,
        WorkEventId uniqueidentifier NOT NULL,
        PersonId uniqueidentifier NOT NULL,
        CONSTRAINT FK_MmWorkEventMembers_WorkEventId FOREIGN KEY (WorkEventId)
            REFERENCES dbo.MmWorkEvents(Id) ON DELETE NO ACTION
    );
END;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmWorkEvents')
    AND name=N'IX_MmWorkEvents_GroupId_TeamId_StartDate')
    CREATE INDEX IX_MmWorkEvents_GroupId_TeamId_StartDate
        ON dbo.MmWorkEvents(GroupId,TeamId,StartDate);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmWorkEvents')
    AND name=N'IX_MmWorkEvents_EndedAtUtc_StartDate_PlannedEndDate')
    CREATE INDEX IX_MmWorkEvents_EndedAtUtc_StartDate_PlannedEndDate
        ON dbo.MmWorkEvents(EndedAtUtc,StartDate,PlannedEndDate);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmWorkEventMembers')
    AND name=N'IX_MmWorkEventMembers_WorkEventId_PersonId')
    CREATE UNIQUE INDEX IX_MmWorkEventMembers_WorkEventId_PersonId
        ON dbo.MmWorkEventMembers(WorkEventId,PersonId);
""");
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Production work-event records require deliberate administrative deletion.");
}
