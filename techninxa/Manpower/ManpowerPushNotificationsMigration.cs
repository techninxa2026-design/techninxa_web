using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Device registrations and a transactional outbox for Android push delivery.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261203000200_ManpowerPushNotifications")]
public sealed class ManpowerPushNotificationsMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmPushDevices',N'U') IS NULL CREATE TABLE dbo.MmPushDevices (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmPushDevices PRIMARY KEY,
 PersonId uniqueidentifier NOT NULL,
 TokenHash nvarchar(64) NOT NULL,
 Token nvarchar(max) NOT NULL,
 Platform nvarchar(16) NOT NULL,
 UpdatedAtUtc datetime2 NOT NULL,
 CONSTRAINT FK_MmPushDevices_Person FOREIGN KEY(PersonId)
   REFERENCES dbo.MmPeople(Id) ON DELETE CASCADE
);
IF EXISTS (
 SELECT 1 FROM sys.columns
 WHERE object_id=OBJECT_ID(N'dbo.MmPushDevices')
   AND name=N'Token' AND max_length<>-1
)
 ALTER TABLE dbo.MmPushDevices ALTER COLUMN Token nvarchar(max) NOT NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushDevices') AND name='IX_MmPushDevices_TokenHash')
 CREATE UNIQUE INDEX IX_MmPushDevices_TokenHash ON dbo.MmPushDevices(TokenHash);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushDevices') AND name='IX_MmPushDevices_PersonId_UpdatedAtUtc')
 CREATE INDEX IX_MmPushDevices_PersonId_UpdatedAtUtc ON dbo.MmPushDevices(PersonId,UpdatedAtUtc DESC);

IF OBJECT_ID(N'dbo.MmPushOutbox',N'U') IS NULL CREATE TABLE dbo.MmPushOutbox (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmPushOutbox PRIMARY KEY,
 NotificationId uniqueidentifier NOT NULL,
 PersonId uniqueidentifier NOT NULL,
 Status nvarchar(20) NOT NULL,
 Attempts int NOT NULL,
 NextAttemptAtUtc datetime2 NOT NULL,
 CreatedAtUtc datetime2 NOT NULL,
 CompletedAtUtc datetime2 NULL,
 LastError nvarchar(1000) NULL,
 CONSTRAINT FK_MmPushOutbox_Recipient FOREIGN KEY(NotificationId,PersonId)
   REFERENCES dbo.MmNotificationRecipients(NotificationId,PersonId) ON DELETE CASCADE,
 CONSTRAINT CK_MmPushOutbox_Status CHECK(Status IN
   (N'pending',N'processing',N'sent',N'no-device',N'failed',N'expired'))
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushOutbox') AND name='IX_MmPushOutbox_NotificationId_PersonId')
 CREATE UNIQUE INDEX IX_MmPushOutbox_NotificationId_PersonId ON dbo.MmPushOutbox(NotificationId,PersonId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushOutbox') AND name='IX_MmPushOutbox_Status_NextAttemptAtUtc')
 CREATE INDEX IX_MmPushOutbox_Status_NextAttemptAtUtc ON dbo.MmPushOutbox(Status,NextAttemptAtUtc);

IF OBJECT_ID(N'dbo.MmPushDeliveries',N'U') IS NULL CREATE TABLE dbo.MmPushDeliveries (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmPushDeliveries PRIMARY KEY,
 OutboxId uniqueidentifier NOT NULL,
 TokenHash nvarchar(64) NOT NULL,
 Status nvarchar(20) NOT NULL,
 Attempts int NOT NULL,
 NextAttemptAtUtc datetime2 NOT NULL,
 SentAtUtc datetime2 NULL,
 LastError nvarchar(1000) NULL,
 CONSTRAINT FK_MmPushDeliveries_Outbox FOREIGN KEY(OutboxId)
   REFERENCES dbo.MmPushOutbox(Id) ON DELETE CASCADE,
 CONSTRAINT CK_MmPushDeliveries_Status CHECK(Status IN
   (N'pending',N'sent',N'invalid',N'failed'))
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushDeliveries') AND name='IX_MmPushDeliveries_OutboxId_TokenHash')
 CREATE UNIQUE INDEX IX_MmPushDeliveries_OutboxId_TokenHash ON dbo.MmPushDeliveries(OutboxId,TokenHash);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmPushDeliveries') AND name='IX_MmPushDeliveries_OutboxId_Status_NextAttemptAtUtc')
 CREATE INDEX IX_MmPushDeliveries_OutboxId_Status_NextAttemptAtUtc ON dbo.MmPushDeliveries(OutboxId,Status,NextAttemptAtUtc);
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Push delivery history is retained with notification records; restore a database backup instead of dropping it.");
}
