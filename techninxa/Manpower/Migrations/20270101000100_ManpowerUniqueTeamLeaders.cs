using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20270101000100_ManpowerUniqueTeamLeaders")]
public sealed class ManpowerUniqueTeamLeaders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name:"IsTeamLeader",table:"MmTeamMembers",
            type:"bit",nullable:false,defaultValue:false);
        migrationBuilder.Sql("""
            -- Snapshot existing active grants before turning off implicit promotion.
            DECLARE @candidates TABLE (
                LinkId uniqueidentifier, MembershipId uniqueidentifier, TeamId uniqueidentifier,
                PersonId uniqueidentifier, ExplicitGrant bit, PRIMARY KEY(LinkId,MembershipId)
            );
            INSERT INTO @candidates
            SELECT l.Id,m.Id,m.TeamId,m.PersonId,CASE WHEN r.Role='supervisor' THEN 1 ELSE 0 END
            FROM MmTeamMembers m
            JOIN MmGroupTeams l ON l.TeamId=m.TeamId
            JOIN MmGroups g ON g.Id=l.GroupId AND g.IsArchived=0
            JOIN MmPeople p ON p.Id=m.PersonId AND p.IsActive=1 AND p.DeletedAtUtc IS NULL AND p.IsManpowerAdmin=0
            LEFT JOIN MmTeamRoles r ON r.GroupTeamId=l.Id AND r.TeamMemberId=m.Id
            WHERE r.Role='supervisor' OR
                (r.Role IS NULL AND p.RequestedRole='supervisor' AND
                    (l.Role='supervisor' OR (l.Role='auto' AND NOT EXISTS(
                        SELECT 1 FROM MmGroupTeams other
                        JOIN MmTeamMembers om ON om.TeamId=other.TeamId AND om.PersonId=m.PersonId
                        WHERE other.GroupId=l.GroupId AND other.TeamId<>l.TeamId))));

            -- An explicit choice takes precedence over an inferred appointment.
            -- Never resolve competing explicit choices by ID or arbitrary row order.
            DELETE c FROM @candidates c WHERE c.ExplicitGrant=0 AND EXISTS(
                SELECT 1 FROM @candidates e WHERE e.ExplicitGrant=1 AND
                    (e.PersonId=c.PersonId OR e.TeamId=c.TeamId));
            DELETE c FROM @candidates c WHERE EXISTS(
                SELECT 1 FROM @candidates other WHERE other.MembershipId<>c.MembershipId AND
                    (other.PersonId=c.PersonId OR other.TeamId=c.TeamId));

            UPDATE m SET IsTeamLeader=1 FROM MmTeamMembers m
            WHERE EXISTS(SELECT 1 FROM @candidates c WHERE c.MembershipId=m.Id);
            UPDATE r SET Role='member' FROM MmTeamRoles r
            WHERE r.Role='supervisor' AND NOT EXISTS(SELECT 1 FROM @candidates c
                WHERE c.LinkId=r.GroupTeamId AND c.MembershipId=r.TeamMemberId);
            INSERT INTO MmTeamRoles(GroupTeamId,TeamMemberId,Role)
                SELECT LinkId,MembershipId,'supervisor' FROM @candidates WHERE ExplicitGrant=0;

            UPDATE MmGroupTeams SET Role='member' WHERE Role='supervisor';

            -- Rebuild the group label only for the affected supervisor rows.
            -- Historical attendance, team membership and engineer approvals stay intact.
            UPDATE a SET Role='member' FROM MmAssignments a
            WHERE a.Role='supervisor' AND EXISTS(SELECT 1 FROM MmGroupTeams l WHERE l.GroupId=a.GroupId)
                AND NOT EXISTS(SELECT 1 FROM @candidates c JOIN MmGroupTeams l ON l.Id=c.LinkId
                               WHERE l.GroupId=a.GroupId AND c.PersonId=a.PersonId);
            """);
        migrationBuilder.CreateIndex("UX_MmTeamLeader_Team","MmTeamMembers","TeamId",
            unique:true,filter:"[IsTeamLeader] = 1");
        migrationBuilder.CreateIndex("UX_MmTeamLeader_Person","MmTeamMembers","PersonId",
            unique:true,filter:"[IsTeamLeader] = 1");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("UX_MmTeamLeader_Team","MmTeamMembers");
        migrationBuilder.DropIndex("UX_MmTeamLeader_Person","MmTeamMembers");
        migrationBuilder.DropColumn("IsTeamLeader","MmTeamMembers");
    }
}
