using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261201090000_ManpowerInitial")]
public sealed class ManpowerInitial : Migration
{
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
CREATE TABLE [dbo].[MmUsers] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [Name] nvarchar(120) NOT NULL,
    [Username] nvarchar(60) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
    [PasswordHash] nvarchar(max) NOT NULL,
    [IsAdmin] bit NOT NULL,
    [HourlyRate] decimal(18,2) NULL,
    [IsActive] bit NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmTeams] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [Name] nvarchar(150) NOT NULL,
    [Description] nvarchar(700) NOT NULL,
    [Archived] bit NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmTeamUsers] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [TeamId] int NOT NULL,
    [UserId] int NOT NULL
);
CREATE TABLE [dbo].[MmGroups] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [Name] nvarchar(150) NOT NULL,
    [Description] nvarchar(700) NOT NULL,
    [ImagePath] nvarchar(255) NULL,
    [Archived] bit NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmGroupUsers] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [GroupId] int NOT NULL,
    [UserId] int NOT NULL,
    [Role] nvarchar(20) NOT NULL,
    [AssignedOn] date NOT NULL
);
CREATE TABLE [dbo].[MmMessages] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [GroupId] int NOT NULL,
    [AuthorId] int NOT NULL,
    [Body] nvarchar(2000) NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmComplaints] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [GroupId] int NOT NULL,
    [AuthorId] int NOT NULL,
    [Body] nvarchar(4000) NOT NULL,
    [Status] nvarchar(24) NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmWorkNotices] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [AuthorId] int NOT NULL,
    [Company] nvarchar(150) NOT NULL,
    [Location] nvarchar(250) NOT NULL,
    [WorkDate] date NOT NULL,
    [ReportingTime] time(7) NOT NULL,
    [Instructions] nvarchar(1200) NOT NULL,
    [CreatedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmNoticeUsers] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [NoticeId] bigint NOT NULL,
    [UserId] int NOT NULL
);
CREATE TABLE [dbo].[MmAttendances] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [GroupId] int NOT NULL,
    [GroupNameSnapshot] nvarchar(150) NOT NULL,
    [AuthorId] int NOT NULL,
    [WorkDate] date NOT NULL,
    [PublishedAt] datetime2 NOT NULL,
    [PermitCode] nvarchar(5) NOT NULL,
    [PermitPhoto] nvarchar(300) NOT NULL,
    [ScannedAt] datetime2 NOT NULL,
    [OvertimeMultiplier] decimal(5,2) NOT NULL
);
CREATE TABLE [dbo].[MmAttendanceItems] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [AttendanceId] bigint NOT NULL,
    [UserId] int NOT NULL,
    [NameSnapshot] nvarchar(120) NOT NULL,
    [Present] bit NOT NULL,
    [Hours] decimal(5,2) NOT NULL,
    [HourlyRateSnapshot] decimal(18,2) NULL
);
CREATE TABLE [dbo].[MmApprovals] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [AttendanceId] bigint NOT NULL,
    [EngineerId] int NOT NULL,
    [EngineerNameSnapshot] nvarchar(120) NOT NULL,
    [ApprovedAt] datetime2 NOT NULL
);
CREATE TABLE [dbo].[MmSettings] (
    [Id] int IDENTITY(1,1) PRIMARY KEY,
    [OvertimeMultiplier] decimal(5,2) NOT NULL
);
CREATE TABLE [dbo].[MmAudits] (
    [Id] bigint IDENTITY(1,1) PRIMARY KEY,
    [ActorId] int NOT NULL,
    [Action] nvarchar(80) NOT NULL,
    [Subject] nvarchar(80) NOT NULL,
    [SubjectId] bigint NOT NULL,
    [Detail] nvarchar(800) NOT NULL,
    [OccurredAt] datetime2 NOT NULL
);
ALTER TABLE [dbo].[MmTeamUsers] ADD CONSTRAINT [FK_MmTeamUsers_MmTeams_TeamId] FOREIGN KEY ([TeamId]) REFERENCES [dbo].[MmTeams]([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[MmTeamUsers] ADD CONSTRAINT [FK_MmTeamUsers_MmUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmGroupUsers] ADD CONSTRAINT [FK_MmGroupUsers_MmGroups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[MmGroups]([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[MmGroupUsers] ADD CONSTRAINT [FK_MmGroupUsers_MmUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmMessages] ADD CONSTRAINT [FK_MmMessages_MmGroups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[MmGroups]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmMessages] ADD CONSTRAINT [FK_MmMessages_MmUsers_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmComplaints] ADD CONSTRAINT [FK_MmComplaints_MmGroups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[MmGroups]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmComplaints] ADD CONSTRAINT [FK_MmComplaints_MmUsers_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmWorkNotices] ADD CONSTRAINT [FK_MmWorkNotices_MmUsers_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmNoticeUsers] ADD CONSTRAINT [FK_MmNoticeUsers_MmWorkNotices_NoticeId] FOREIGN KEY ([NoticeId]) REFERENCES [dbo].[MmWorkNotices]([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[MmNoticeUsers] ADD CONSTRAINT [FK_MmNoticeUsers_MmUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmAttendances] ADD CONSTRAINT [FK_MmAttendances_MmGroups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[MmGroups]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmAttendances] ADD CONSTRAINT [FK_MmAttendances_MmUsers_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmAttendanceItems] ADD CONSTRAINT [FK_MmAttendanceItems_MmAttendances_AttendanceId] FOREIGN KEY ([AttendanceId]) REFERENCES [dbo].[MmAttendances]([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[MmAttendanceItems] ADD CONSTRAINT [FK_MmAttendanceItems_MmUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmApprovals] ADD CONSTRAINT [FK_MmApprovals_MmAttendances_AttendanceId] FOREIGN KEY ([AttendanceId]) REFERENCES [dbo].[MmAttendances]([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[MmApprovals] ADD CONSTRAINT [FK_MmApprovals_MmUsers_EngineerId] FOREIGN KEY ([EngineerId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
ALTER TABLE [dbo].[MmAudits] ADD CONSTRAINT [FK_MmAudits_MmUsers_ActorId] FOREIGN KEY ([ActorId]) REFERENCES [dbo].[MmUsers]([Id]) ON DELETE NO ACTION;
CREATE UNIQUE INDEX [IX_MmUsers_Username] ON [dbo].[MmUsers] ([Username]);
CREATE UNIQUE INDEX [IX_MmTeamUsers_TeamId_UserId] ON [dbo].[MmTeamUsers] ([TeamId],[UserId]);
CREATE UNIQUE INDEX [IX_MmGroupUsers_GroupId_UserId] ON [dbo].[MmGroupUsers] ([GroupId],[UserId]);
CREATE UNIQUE INDEX [IX_MmNoticeUsers_NoticeId_UserId] ON [dbo].[MmNoticeUsers] ([NoticeId],[UserId]);
CREATE INDEX [IX_MmAttendances_GroupId_WorkDate_PublishedAt] ON [dbo].[MmAttendances] ([GroupId],[WorkDate],[PublishedAt]);
CREATE UNIQUE INDEX [IX_MmAttendanceItems_AttendanceId_UserId] ON [dbo].[MmAttendanceItems] ([AttendanceId],[UserId]);
CREATE UNIQUE INDEX [IX_MmApprovals_AttendanceId_EngineerId] ON [dbo].[MmApprovals] ([AttendanceId],[EngineerId]);
CREATE INDEX [IX_MmMessages_GroupId_CreatedAt] ON [dbo].[MmMessages] ([GroupId],[CreatedAt]);
CREATE INDEX [IX_MmAudits_OccurredAt] ON [dbo].[MmAudits] ([OccurredAt]);
INSERT INTO [dbo].[MmSettings] ([OvertimeMultiplier]) VALUES (1.00);
""");
    protected override void Down(MigrationBuilder builder)
    {
        builder.DropTable("MmAudits");
        builder.DropTable("MmSettings");
        builder.DropTable("MmApprovals");
        builder.DropTable("MmAttendanceItems");
        builder.DropTable("MmAttendances");
        builder.DropTable("MmNoticeUsers");
        builder.DropTable("MmWorkNotices");
        builder.DropTable("MmComplaints");
        builder.DropTable("MmMessages");
        builder.DropTable("MmGroupUsers");
        builder.DropTable("MmGroups");
        builder.DropTable("MmTeamUsers");
        builder.DropTable("MmTeams");
        builder.DropTable("MmUsers");
    }
}
