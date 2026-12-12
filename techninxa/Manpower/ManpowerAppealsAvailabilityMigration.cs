using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive, non-destructive migration for two-stage worker appeals and
// team-scoped notice disclosures. Legacy notices remain valid and private.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261212000100_ManpowerAppealsAvailability")]
public sealed class ManpowerAppealsAvailabilityMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmWorkNotices',N'U') IS NULL
    THROW 50000, 'Manpower notices must be migrated first.', 1;
IF COL_LENGTH(N'dbo.MmWorkNotices', N'TeamId') IS NULL
    ALTER TABLE dbo.MmWorkNotices ADD TeamId uniqueidentifier NULL;
IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE parent_object_id=OBJECT_ID(N'dbo.MmWorkNotices')
      AND name=N'FK_MmWorkNotices_MmTeams_TeamId')
    ALTER TABLE dbo.MmWorkNotices WITH CHECK ADD CONSTRAINT FK_MmWorkNotices_MmTeams_TeamId
        FOREIGN KEY (TeamId) REFERENCES dbo.MmTeams(Id) ON DELETE NO ACTION;
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmWorkNotices')
      AND name=N'IX_MmWorkNotices_WorkDate_TeamId')
    CREATE INDEX IX_MmWorkNotices_WorkDate_TeamId ON dbo.MmWorkNotices(WorkDate,TeamId);

IF OBJECT_ID(N'dbo.MmAppeals',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmAppeals (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmAppeals PRIMARY KEY,
        MemberId uniqueidentifier NOT NULL,
        GroupId uniqueidentifier NOT NULL,
        WorkDate datetime2 NOT NULL,
        Category nvarchar(40) NOT NULL,
        Explanation nvarchar(1000) NOT NULL,
        EngineerDecision nvarchar(12) NOT NULL CONSTRAINT DF_MmAppeals_Engineer DEFAULT N'pending',
        EngineerId uniqueidentifier NULL,
        EngineerDecidedAtUtc datetime2 NULL,
        AdminDecision nvarchar(12) NOT NULL CONSTRAINT DF_MmAppeals_Admin DEFAULT N'pending',
        AdminId uniqueidentifier NULL,
        AdminDecidedAtUtc datetime2 NULL,
        CancelledAtUtc datetime2 NULL,
        CreatedAtUtc datetime2 NOT NULL,
        RowVersion rowversion NOT NULL,
        CONSTRAINT FK_MmAppeals_Member FOREIGN KEY(MemberId) REFERENCES dbo.MmPeople(Id) ON DELETE NO ACTION,
        CONSTRAINT FK_MmAppeals_Group FOREIGN KEY(GroupId) REFERENCES dbo.MmGroups(Id) ON DELETE NO ACTION,
        CONSTRAINT CK_MmAppeals_Engineer CHECK(EngineerDecision IN(N'pending',N'approved',N'rejected')),
        CONSTRAINT CK_MmAppeals_Admin CHECK(AdminDecision IN(N'pending',N'approved',N'rejected'))
    );
END;
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmAppeals')
      AND name=N'IX_MmAppeals_MemberId_WorkDate_CreatedAtUtc')
    CREATE INDEX IX_MmAppeals_MemberId_WorkDate_CreatedAtUtc
        ON dbo.MmAppeals(MemberId,WorkDate,CreatedAtUtc);
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmAppeals')
      AND name=N'IX_MmAppeals_GroupId_EngineerDecision_AdminDecision')
    CREATE INDEX IX_MmAppeals_GroupId_EngineerDecision_AdminDecision
        ON dbo.MmAppeals(GroupId,EngineerDecision,AdminDecision);
""");
    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Appeal history is an audit record. Restore a verified database backup instead of removing it.");
}
