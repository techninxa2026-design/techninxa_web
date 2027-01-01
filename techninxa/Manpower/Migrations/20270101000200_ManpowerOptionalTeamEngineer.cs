using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20270101000200_ManpowerOptionalTeamEngineer")]
public sealed class ManpowerOptionalTeamEngineer : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("ResponsibleEngineerId","MmTeams","uniqueidentifier",nullable:true);
        migrationBuilder.AlterColumn<Guid>("EngineerId","MmPermanentWorkers","uniqueidentifier",
            nullable:true,oldClrType:typeof(Guid),oldType:"uniqueidentifier");
        migrationBuilder.Sql("""
            -- Preserve a sole existing owner, otherwise use one unambiguous team
            -- engineer. Never remove an existing membership or pick by row order.
            ;WITH eligible AS (
                SELECT m.TeamId,m.PersonId,
                  CASE WHEN EXISTS(SELECT 1 FROM MmPermanentWorkers w
                      WHERE w.TeamId=m.TeamId AND w.EngineerId=m.PersonId AND w.ReleasedAtUtc IS NULL)
                    THEN 1 ELSE 0 END AS IsOwner
                FROM MmTeamMembers m JOIN MmPeople p ON p.Id=m.PersonId
                WHERE p.IsActive=1 AND p.DeletedAtUtc IS NULL AND p.IsManpowerAdmin=0
                  AND (p.RequestedRole='engineer' OR EXISTS(
                    SELECT 1 FROM MmTeamRoles r JOIN MmGroupTeams l ON l.Id=r.GroupTeamId
                    JOIN MmGroups g ON g.Id=l.GroupId AND g.IsArchived=0
                    WHERE r.TeamMemberId=m.Id AND r.Role='engineer') OR EXISTS(
                    SELECT 1 FROM MmPermanentWorkers w WHERE w.TeamId=m.TeamId
                     AND w.EngineerId=m.PersonId AND w.ReleasedAtUtc IS NULL))
            ), candidates AS (
                SELECT *,COUNT(*) OVER(PARTITION BY TeamId) AS Total,
                    SUM(IsOwner) OVER(PARTITION BY TeamId) AS Owners FROM eligible
            )
            UPDATE t SET ResponsibleEngineerId=c.PersonId FROM MmTeams t
              JOIN candidates c ON c.TeamId=t.Id
              WHERE c.Total=1 OR (c.Owners=1 AND c.IsOwner=1);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS(SELECT 1 FROM MmPermanentWorkers WHERE EngineerId IS NULL)
                THROW 51002, 'Resolve unassigned permanent worker records before downgrading.', 1;
            """);
        migrationBuilder.AlterColumn<Guid>("EngineerId","MmPermanentWorkers","uniqueidentifier",
            nullable:false,oldClrType:typeof(Guid),oldType:"uniqueidentifier",oldNullable:true);
        migrationBuilder.DropColumn("ResponsibleEngineerId","MmTeams");
    }
}
