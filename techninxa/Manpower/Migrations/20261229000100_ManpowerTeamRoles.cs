using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261229000100_ManpowerTeamRoles")]
public sealed class ManpowerTeamRoles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE [MmTeamRoles] (
                [GroupTeamId] uniqueidentifier NOT NULL REFERENCES [MmGroupTeams]([Id]) ON DELETE CASCADE,
                [TeamMemberId] uniqueidentifier NOT NULL REFERENCES [MmTeamMembers]([Id]) ON DELETE CASCADE,
                [Role] nvarchar(20) NOT NULL CHECK ([Role] IN ('member','supervisor','engineer')),
                CONSTRAINT [PK_MmTeamRoles] PRIMARY KEY ([GroupTeamId],[TeamMemberId])
            );
            CREATE INDEX [IX_MmTeamRoles_TeamMemberId] ON [MmTeamRoles]([TeamMemberId]);

            -- Old web assignments had only a group key. Preserve an individual
            -- approval when exactly one linked team can account for it. Never
            -- copy one group grant to several teams or infer it from signup.
            WITH candidates AS (
                SELECT l.Id LinkId, m.Id MemberId, a.Role, l.Role Policy, p.RequestedRole,
                    COUNT(*) OVER (PARTITION BY a.GroupId,a.PersonId) AS Matches
                FROM MmAssignments a
                JOIN MmGroupTeams l ON l.GroupId=a.GroupId
                JOIN MmTeamMembers m ON m.TeamId=l.TeamId AND m.PersonId=a.PersonId
                JOIN MmPeople p ON p.Id=a.PersonId
            )
            INSERT INTO MmTeamRoles (GroupTeamId,TeamMemberId,Role)
            SELECT LinkId,MemberId,Role FROM candidates
            WHERE Matches=1 AND Role IN ('member','supervisor','engineer')
                AND Role <> CASE WHEN Policy='auto' THEN RequestedRole ELSE Policy END;

            -- Revoke old blanket supervisor labels without touching legacy groups,
            -- explicit grants, registered single-team supervisors or history.
            UPDATE a SET Role='member'
            FROM MmAssignments a
            JOIN MmPeople p ON p.Id=a.PersonId
            WHERE a.Role='supervisor'
                AND EXISTS(SELECT 1 FROM MmGroupTeams l WHERE l.GroupId=a.GroupId)
                AND NOT EXISTS(
                    SELECT 1 FROM MmGroupTeams l
                    JOIN MmTeamMembers m ON m.TeamId=l.TeamId AND m.PersonId=a.PersonId
                    LEFT JOIN MmTeamRoles r ON r.GroupTeamId=l.Id AND r.TeamMemberId=m.Id
                    WHERE l.GroupId=a.GroupId AND (r.Role='supervisor' OR
                        (r.Role IS NULL AND p.RequestedRole='supervisor' AND
                        (l.Role='supervisor' OR (l.Role='auto' AND NOT EXISTS(
                            SELECT 1 FROM MmGroupTeams other
                            JOIN MmTeamMembers om ON om.TeamId=other.TeamId AND om.PersonId=a.PersonId
                            WHERE other.GroupId=a.GroupId AND other.TeamId<>l.TeamId))))));
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("MmTeamRoles");
}
