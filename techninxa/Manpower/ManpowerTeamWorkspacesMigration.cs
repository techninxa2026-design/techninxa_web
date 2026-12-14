using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive: legacy group events, attendance, complaints and notices retain NULL TeamId.
// A team room never claims historical group-wide records as its own.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261214000100_ManpowerTeamWorkspaces")]
public sealed class ManpowerTeamWorkspacesMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF COL_LENGTH(N'dbo.MmEvents', N'TeamId') IS NULL
    ALTER TABLE dbo.MmEvents ADD TeamId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.MmAttendance', N'TeamId') IS NULL
    ALTER TABLE dbo.MmAttendance ADD TeamId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.MmComplaints', N'TeamId') IS NULL
    ALTER TABLE dbo.MmComplaints ADD TeamId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.MmWorkNotices', N'GroupId') IS NULL
    ALTER TABLE dbo.MmWorkNotices ADD GroupId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.MmNotifications', N'TeamId') IS NULL
    ALTER TABLE dbo.MmNotifications ADD TeamId uniqueidentifier NULL;
IF OBJECT_ID(N'dbo.MmTeamNotices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmTeamNotices(
      Id uniqueidentifier NOT NULL CONSTRAINT PK_MmTeamNotices PRIMARY KEY,
      GroupId uniqueidentifier NOT NULL,
      TeamId uniqueidentifier NOT NULL,
      AuthorId uniqueidentifier NULL,
      AuthorName nvarchar(120) NOT NULL,
      Title nvarchar(140) NOT NULL,
      Text nvarchar(3000) NOT NULL,
      CreatedAtUtc datetime2 NOT NULL
    );
END;
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmEvents') AND name=N'IX_MmEvents_GroupId_TeamId_CreatedAtUtc')
    CREATE INDEX IX_MmEvents_GroupId_TeamId_CreatedAtUtc ON dbo.MmEvents(GroupId,TeamId,CreatedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmAttendance') AND name=N'IX_MmAttendance_GroupId_TeamId_WorkDate_PublishedAtUtc')
    CREATE INDEX IX_MmAttendance_GroupId_TeamId_WorkDate_PublishedAtUtc ON dbo.MmAttendance(GroupId,TeamId,WorkDate,PublishedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmComplaints') AND name=N'IX_MmComplaints_GroupId_TeamId_CreatedAtUtc')
    CREATE INDEX IX_MmComplaints_GroupId_TeamId_CreatedAtUtc ON dbo.MmComplaints(GroupId,TeamId,CreatedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmTeamNotices') AND name=N'IX_MmTeamNotices_GroupId_TeamId_CreatedAtUtc')
    CREATE INDEX IX_MmTeamNotices_GroupId_TeamId_CreatedAtUtc ON dbo.MmTeamNotices(GroupId,TeamId,CreatedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmWorkNotices') AND name=N'IX_MmWorkNotices_GroupId_TeamId_CreatedAtUtc')
    CREATE INDEX IX_MmWorkNotices_GroupId_TeamId_CreatedAtUtc ON dbo.MmWorkNotices(GroupId,TeamId,CreatedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.indexes
              WHERE object_id=OBJECT_ID(N'dbo.MmNotifications') AND name=N'IX_MmNotifications_GroupId_TeamId_CreatedAtUtc')
    CREATE INDEX IX_MmNotifications_GroupId_TeamId_CreatedAtUtc ON dbo.MmNotifications(GroupId,TeamId,CreatedAtUtc);
""");
    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Team-workspace history must be retained in production.");
}
