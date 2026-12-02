using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Durable cross-client notification inbox with per-worker read state.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261202220000_ManpowerNotifications")]
public sealed class ManpowerNotificationsMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmNotifications',N'U') IS NULL CREATE TABLE dbo.MmNotifications (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmNotifications PRIMARY KEY,
 Title nvarchar(120) NOT NULL,
 Message nvarchar(2000) NOT NULL,
 Category nvarchar(30) NOT NULL,
 Priority nvarchar(20) NOT NULL,
 AudienceType nvarchar(20) NOT NULL,
 GroupId uniqueidentifier NULL,
 CreatedById uniqueidentifier NULL,
 CreatedByName nvarchar(120) NOT NULL,
 CreatedAtUtc datetime2 NOT NULL,
 CONSTRAINT FK_MmNotifications_Group FOREIGN KEY(GroupId)
   REFERENCES dbo.MmGroups(Id) ON DELETE NO ACTION,
 CONSTRAINT FK_MmNotifications_Creator FOREIGN KEY(CreatedById)
   REFERENCES dbo.MmPeople(Id) ON DELETE NO ACTION,
 CONSTRAINT CK_MmNotifications_Category CHECK(Category IN
   (N'general',N'operations',N'maintenance',N'safety')),
 CONSTRAINT CK_MmNotifications_Priority CHECK(Priority IN
   (N'normal',N'important',N'urgent')),
 CONSTRAINT CK_MmNotifications_Audience CHECK(AudienceType IN
   (N'all',N'group',N'people'))
);
IF OBJECT_ID(N'dbo.MmNotificationRecipients',N'U') IS NULL CREATE TABLE dbo.MmNotificationRecipients (
 NotificationId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL,
 ReadAtUtc datetime2 NULL,
 CONSTRAINT PK_MmNotificationRecipients PRIMARY KEY(NotificationId,PersonId),
 CONSTRAINT FK_MmNotificationRecipients_Notification FOREIGN KEY(NotificationId)
   REFERENCES dbo.MmNotifications(Id) ON DELETE NO ACTION,
 CONSTRAINT FK_MmNotificationRecipients_Person FOREIGN KEY(PersonId)
   REFERENCES dbo.MmPeople(Id) ON DELETE NO ACTION
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmNotifications') AND name='IX_MmNotifications_CreatedAtUtc')
 CREATE INDEX IX_MmNotifications_CreatedAtUtc ON dbo.MmNotifications(CreatedAtUtc DESC);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmNotificationRecipients') AND name='IX_MmNotificationRecipients_PersonId_ReadAtUtc')
 CREATE INDEX IX_MmNotificationRecipients_PersonId_ReadAtUtc ON dbo.MmNotificationRecipients(PersonId,ReadAtUtc);
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Notification history is retained for audit. Restore a database backup instead of dropping it.");
}
