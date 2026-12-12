using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Non-destructive: existing workers and notices do not acquire permanent status.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261213000100_ManpowerPermanentWorkers")]
public sealed class ManpowerPermanentWorkersMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmPermanentWorkers',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmPermanentWorkers (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmPermanentWorkers PRIMARY KEY,
        WorkerId uniqueidentifier NOT NULL,
        EngineerId uniqueidentifier NOT NULL,
        Company nvarchar(160) NOT NULL,
        Location nvarchar(250) NOT NULL,
        CreatedAtUtc datetime2 NOT NULL,
        ReleasedAtUtc datetime2 NULL,
        ReleasedById uniqueidentifier NULL,
        RowVersion rowversion NOT NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmPermanentWorkers')
      AND name=N'IX_MmPermanentWorkers_WorkerId')
    CREATE UNIQUE INDEX IX_MmPermanentWorkers_WorkerId
      ON dbo.MmPermanentWorkers(WorkerId) WHERE ReleasedAtUtc IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmPermanentWorkers')
      AND name=N'IX_MmPermanentWorkers_EngineerId_ReleasedAtUtc')
    CREATE INDEX IX_MmPermanentWorkers_EngineerId_ReleasedAtUtc
      ON dbo.MmPermanentWorkers(EngineerId,ReleasedAtUtc);
IF OBJECT_ID(N'dbo.MmPermanentWorkRequests',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmPermanentWorkRequests (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmPermanentWorkRequests PRIMARY KEY,
        WorkerId uniqueidentifier NOT NULL,
        EngineerId uniqueidentifier NOT NULL,
        RequesterId uniqueidentifier NOT NULL,
        TeamId uniqueidentifier NULL,
        Company nvarchar(160) NOT NULL,
        Location nvarchar(250) NOT NULL,
        WorkDate datetime2 NOT NULL,
        Status nvarchar(12) NOT NULL CONSTRAINT DF_MmPermanentWorkRequests_Status DEFAULT N'pending',
        RequestedAtUtc datetime2 NOT NULL,
        DecidedAtUtc datetime2 NULL,
        ConsumedAtUtc datetime2 NULL,
        RowVersion rowversion NOT NULL,
        CONSTRAINT CK_MmPermanentWorkRequests_Status CHECK
            (Status IN(N'pending',N'approved',N'rejected',N'used'))
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmPermanentWorkRequests')
      AND name=N'IX_MmPermanentWorkRequests_WorkerId_WorkDate_Status')
    CREATE INDEX IX_MmPermanentWorkRequests_WorkerId_WorkDate_Status
      ON dbo.MmPermanentWorkRequests(WorkerId,WorkDate,Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmPermanentWorkRequests')
      AND name=N'IX_MmPermanentWorkRequests_EngineerId_Status_RequestedAtUtc')
    CREATE INDEX IX_MmPermanentWorkRequests_EngineerId_Status_RequestedAtUtc
      ON dbo.MmPermanentWorkRequests(EngineerId,Status,RequestedAtUtc);
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Permanent worker approval history is auditable. Restore a verified database backup instead of deleting it.");
}
