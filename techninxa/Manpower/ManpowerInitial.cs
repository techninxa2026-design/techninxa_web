using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261201130000_ManpowerInitial")]
public sealed class ManpowerInitial : Migration {
    protected override void Up(MigrationBuilder builder) {
        builder.Sql("""
IF OBJECT_ID(N'dbo.MmPeople',N'U') IS NULL CREATE TABLE dbo.MmPeople (
 Id uniqueidentifier NOT NULL PRIMARY KEY, Name nvarchar(120) NOT NULL,
 Username nvarchar(80) NOT NULL, PasswordHash nvarchar(300) NOT NULL,
 HourlyRate decimal(18,2) NULL, IsActive bit NOT NULL,
 CreatedAtUtc datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmTeams',N'U') IS NULL CREATE TABLE dbo.MmTeams (
 Id uniqueidentifier NOT NULL PRIMARY KEY, Name nvarchar(140) NOT NULL,
 Description nvarchar(1000) NOT NULL
);
IF OBJECT_ID(N'dbo.MmTeamMembers',N'U') IS NULL CREATE TABLE dbo.MmTeamMembers (
 Id uniqueidentifier NOT NULL PRIMARY KEY, TeamId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL
);
IF OBJECT_ID(N'dbo.MmGroups',N'U') IS NULL CREATE TABLE dbo.MmGroups (
 Id uniqueidentifier NOT NULL PRIMARY KEY, Name nvarchar(140) NOT NULL,
 Description nvarchar(1000) NOT NULL, ImagePath nvarchar(300) NULL,
 IsArchived bit NOT NULL
);
IF OBJECT_ID(N'dbo.MmAssignments',N'U') IS NULL CREATE TABLE dbo.MmAssignments (
 Id uniqueidentifier NOT NULL PRIMARY KEY, GroupId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL, Role nvarchar(20) NOT NULL,
 AssignedOn datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmEvents',N'U') IS NULL CREATE TABLE dbo.MmEvents (
 Id uniqueidentifier NOT NULL PRIMARY KEY, GroupId uniqueidentifier NOT NULL,
 AuthorId uniqueidentifier NULL, Kind nvarchar(25) NOT NULL,
 Text nvarchar(3000) NOT NULL, ReferenceId uniqueidentifier NULL,
 CreatedAtUtc datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmAttendance',N'U') IS NULL CREATE TABLE dbo.MmAttendance (
 Id uniqueidentifier NOT NULL PRIMARY KEY, GroupId uniqueidentifier NOT NULL,
 GroupName nvarchar(140) NOT NULL, PublishedById uniqueidentifier NULL,
 PublisherName nvarchar(120) NOT NULL, WorkDate datetime2 NOT NULL,
 PublishedAtUtc datetime2 NOT NULL, PermitCode nvarchar(5) NOT NULL,
 PermitPhotoPath nvarchar(300) NOT NULL, ScannedAtUtc datetime2 NOT NULL,
 OvertimeMultiplier decimal(4,2) NOT NULL, IsSuperseded bit NOT NULL
);
IF OBJECT_ID(N'dbo.MmAttendanceLines',N'U') IS NULL CREATE TABLE dbo.MmAttendanceLines (
 Id uniqueidentifier NOT NULL PRIMARY KEY, AttendanceId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL, PersonName nvarchar(120) NOT NULL,
 Present bit NOT NULL, Hours decimal(5,2) NOT NULL,
 RateSnapshot decimal(18,2) NULL
);
IF OBJECT_ID(N'dbo.MmApprovals',N'U') IS NULL CREATE TABLE dbo.MmApprovals (
 Id uniqueidentifier NOT NULL PRIMARY KEY, AttendanceId uniqueidentifier NOT NULL,
 EngineerId uniqueidentifier NOT NULL, EngineerName nvarchar(120) NOT NULL,
 ApprovedAtUtc datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmComplaints',N'U') IS NULL CREATE TABLE dbo.MmComplaints (
 Id uniqueidentifier NOT NULL PRIMARY KEY, GroupId uniqueidentifier NOT NULL,
 AuthorId uniqueidentifier NOT NULL, Text nvarchar(3000) NOT NULL,
 Status nvarchar(30) NOT NULL, CreatedAtUtc datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmWorkNotices',N'U') IS NULL CREATE TABLE dbo.MmWorkNotices (
 Id uniqueidentifier NOT NULL PRIMARY KEY, AuthorId uniqueidentifier NULL,
 AuthorName nvarchar(120) NOT NULL, Company nvarchar(160) NOT NULL,
 Location nvarchar(250) NOT NULL, WorkDate datetime2 NOT NULL,
 ReportingTime nvarchar(20) NOT NULL, Instructions nvarchar(1500) NOT NULL,
 CreatedAtUtc datetime2 NOT NULL
);
IF OBJECT_ID(N'dbo.MmWorkNoticeMembers',N'U') IS NULL CREATE TABLE dbo.MmWorkNoticeMembers (
 Id uniqueidentifier NOT NULL PRIMARY KEY, NoticeId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL
);
IF OBJECT_ID(N'dbo.MmSettings',N'U') IS NULL CREATE TABLE dbo.MmSettings (
 Id int NOT NULL PRIMARY KEY, OvertimeMultiplier decimal(4,2) NOT NULL
);
IF NOT EXISTS(SELECT 1 FROM dbo.MmSettings WHERE Id=1)
 INSERT INTO dbo.MmSettings(Id,OvertimeMultiplier) VALUES(1,1.00);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPeople') AND name='IX_MmPeople_Username')
 CREATE UNIQUE INDEX IX_MmPeople_Username ON dbo.MmPeople(Username);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmTeamMembers') AND name='IX_MmTeamMembers_TeamId_PersonId')
 CREATE UNIQUE INDEX IX_MmTeamMembers_TeamId_PersonId ON dbo.MmTeamMembers(TeamId,PersonId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmAssignments') AND name='IX_MmAssignments_GroupId_PersonId')
 CREATE UNIQUE INDEX IX_MmAssignments_GroupId_PersonId ON dbo.MmAssignments(GroupId,PersonId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmWorkNoticeMembers') AND name='IX_MmWorkNoticeMembers_NoticeId_PersonId')
 CREATE UNIQUE INDEX IX_MmWorkNoticeMembers_NoticeId_PersonId ON dbo.MmWorkNoticeMembers(NoticeId,PersonId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmApprovals') AND name='IX_MmApprovals_AttendanceId_EngineerId')
 CREATE UNIQUE INDEX IX_MmApprovals_AttendanceId_EngineerId ON dbo.MmApprovals(AttendanceId,EngineerId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmAttendanceLines') AND name='IX_MmAttendanceLines_AttendanceId_PersonId')
 CREATE UNIQUE INDEX IX_MmAttendanceLines_AttendanceId_PersonId ON dbo.MmAttendanceLines(AttendanceId,PersonId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmAttendance') AND name='IX_MmAttendance_GroupId_WorkDate_PublishedAtUtc')
 CREATE INDEX IX_MmAttendance_GroupId_WorkDate_PublishedAtUtc ON dbo.MmAttendance(GroupId,WorkDate,PublishedAtUtc);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmTeamMembers_Team')
 ALTER TABLE dbo.MmTeamMembers ADD CONSTRAINT FK_MmTeamMembers_Team FOREIGN KEY(TeamId) REFERENCES dbo.MmTeams(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmTeamMembers_Person')
 ALTER TABLE dbo.MmTeamMembers ADD CONSTRAINT FK_MmTeamMembers_Person FOREIGN KEY(PersonId) REFERENCES dbo.MmPeople(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmAssignments_Group')
 ALTER TABLE dbo.MmAssignments ADD CONSTRAINT FK_MmAssignments_Group FOREIGN KEY(GroupId) REFERENCES dbo.MmGroups(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmAssignments_Person')
 ALTER TABLE dbo.MmAssignments ADD CONSTRAINT FK_MmAssignments_Person FOREIGN KEY(PersonId) REFERENCES dbo.MmPeople(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmAttendanceLines_Report')
 ALTER TABLE dbo.MmAttendanceLines ADD CONSTRAINT FK_MmAttendanceLines_Report FOREIGN KEY(AttendanceId) REFERENCES dbo.MmAttendance(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmApprovals_Report')
 ALTER TABLE dbo.MmApprovals ADD CONSTRAINT FK_MmApprovals_Report FOREIGN KEY(AttendanceId) REFERENCES dbo.MmAttendance(Id);
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_MmWorkNoticeMembers_Notice')
 ALTER TABLE dbo.MmWorkNoticeMembers ADD CONSTRAINT FK_MmWorkNoticeMembers_Notice FOREIGN KEY(NoticeId) REFERENCES dbo.MmWorkNotices(Id);
""");
    }
    protected override void Down(MigrationBuilder builder) {
        throw new NotSupportedException("Manpower records are financial/audit evidence. Restore a backup instead of destructive down migration.");
    }
}
