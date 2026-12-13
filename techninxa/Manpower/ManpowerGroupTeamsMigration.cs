using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Non-destructive. Existing groups and their assignments remain unchanged until
// an Administrator explicitly selects the groups' source teams.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261213000300_ManpowerGroupTeams")]
public sealed class ManpowerGroupTeamsMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmGroupTeams',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.MmGroupTeams(
  Id uniqueidentifier NOT NULL CONSTRAINT PK_MmGroupTeams PRIMARY KEY,
  GroupId uniqueidentifier NOT NULL,
  TeamId uniqueidentifier NOT NULL,
  Role nvarchar(20) NOT NULL,
  AssignedOn datetime2 NOT NULL,
  CONSTRAINT FK_MmGroupTeams_Groups FOREIGN KEY(GroupId) REFERENCES dbo.MmGroups(Id),
  CONSTRAINT FK_MmGroupTeams_Teams FOREIGN KEY(TeamId) REFERENCES dbo.MmTeams(Id),
  CONSTRAINT CK_MmGroupTeams_Role CHECK(Role IN(N'auto',N'member',N'engineer',N'supervisor'))
 );
END;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmGroupTeams')
  AND name=N'IX_MmGroupTeams_GroupId_TeamId')
 CREATE UNIQUE INDEX IX_MmGroupTeams_GroupId_TeamId ON dbo.MmGroupTeams(GroupId,TeamId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MmGroupTeams')
  AND name=N'IX_MmGroupTeams_TeamId')
 CREATE INDEX IX_MmGroupTeams_TeamId ON dbo.MmGroupTeams(TeamId);
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Group team linkage history should not be dropped on a live system.");
}
