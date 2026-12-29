using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Team links are the authorization boundary for every new Team workspace.
/// Group-wide MmAssignments is a derived union and must never grant another
/// team's chat, issue, attendance or permit access.
/// </summary>
public static class ManpowerTeamWorkspaceAccess {
    public static bool HasTeamRooms(ManpowerDbContext db, Guid groupId) =>
        db.GroupTeams.Any(link=>link.GroupId==groupId);

    public static bool CanEnter(ManpowerDbContext db, Guid groupId, Guid? teamId,
        Guid? personId, bool admin) {
        if(!db.Groups.Any(group=>group.Id==groupId&&!group.IsArchived))return false;
        if(HasTeamRooms(db,groupId)) {
            if(teamId is not Guid target)return false;
            if(!db.GroupTeams.Any(link=>link.GroupId==groupId&&link.TeamId==target))return false;
            return admin || personId is Guid id &&
                db.TeamMembers.Any(member=>member.TeamId==target&&member.PersonId==id) &&
                db.People.Any(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin);
        }
        if(teamId is not null)return false;
        return admin || personId is Guid legacyId &&
            db.Assignments.Any(a=>a.GroupId==groupId&&a.PersonId==legacyId);
    }

    public static string Role(ManpowerDbContext db, Guid groupId, Guid? teamId,
        Guid? personId, bool admin) {
        if(!CanEnter(db,groupId,teamId,personId,admin))return "";
        if(admin)return "admin";
        if(personId is not Guid id)return "";
        if(teamId is not Guid target)
            return db.Assignments.Where(a=>a.GroupId==groupId&&a.PersonId==id)
                .Select(a=>a.Role).FirstOrDefault()??"";
        var room=(from link in db.GroupTeams
                  join member in db.TeamMembers on link.TeamId equals member.TeamId
                  join person in db.People on member.PersonId equals person.Id
                  where link.GroupId==groupId&&link.TeamId==target&&member.PersonId==id
                  select new {link.Role,person.RequestedRole,Approved=db.TeamRoles
                    .Where(r=>r.GroupTeamId==link.Id&&r.TeamMemberId==member.Id)
                    .Select(r=>r.Role).FirstOrDefault()}).SingleOrDefault();
        return room==null?"":ManpowerRoles.TeamRole(room.Role,room.RequestedRole,room.Approved);
    }

    public static async Task<List<Guid>> SchedulingTeamsAsync(ManpowerDbContext db,Guid id,CancellationToken ct) {
        var rooms=await (from link in db.GroupTeams.AsNoTracking()
            join groupRow in db.Groups on link.GroupId equals groupRow.Id
            join m in db.TeamMembers on link.TeamId equals m.TeamId
            join p in db.People on m.PersonId equals p.Id
            where m.PersonId==id&&!groupRow.IsArchived&&p.IsActive&&p.DeletedAtUtc==null
            select new {link.TeamId,link.Role,p.RequestedRole,Approved=db.TeamRoles
                .Where(r=>r.GroupTeamId==link.Id&&r.TeamMemberId==m.Id).Select(r=>r.Role).FirstOrDefault()}).ToListAsync(ct);
        var ids=rooms.Where(r=>ManpowerRoles.TeamRole(r.Role,r.RequestedRole,r.Approved) is "supervisor" or "engineer")
            .Select(r=>r.TeamId).ToHashSet();
        // A legacy assignment cannot authorize a team linked to any group.
        if(await db.Assignments.AnyAsync(a=>a.PersonId==id&&(a.Role=="supervisor"||a.Role=="engineer")&&
            !db.GroupTeams.Any(l=>l.GroupId==a.GroupId)&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived),ct))
            ids.UnionWith(await db.TeamMembers.Where(m=>m.PersonId==id&&!db.GroupTeams.Any(l=>l.TeamId==m.TeamId))
                .Select(m=>m.TeamId).ToListAsync(ct));
        return ids.ToList();
    }

    public static bool CanPublish(ManpowerDbContext db, Guid groupId, Guid? teamId,
        Guid? personId, bool admin) =>
        Role(db,groupId,teamId,personId,admin) is "admin" or "supervisor";

    public static bool CanRaiseIssue(ManpowerDbContext db, Guid groupId, Guid? teamId,
        Guid? personId, bool admin) =>
        !admin && Role(db,groupId,teamId,personId,false)=="engineer";

    public static List<Guid> MemberIds(ManpowerDbContext db, Guid groupId, Guid? teamId) {
        if(teamId is Guid target) {
            if(!db.GroupTeams.Any(l=>l.GroupId==groupId&&l.TeamId==target))return [];
            return db.TeamMembers.AsNoTracking()
                .Where(m=>m.TeamId==target&&db.People.Any(p=>p.Id==m.PersonId&&
                    p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin))
                .Select(m=>m.PersonId).Distinct().ToList();
        }
        if(HasTeamRooms(db,groupId))return [];
        return db.Assignments.AsNoTracking().Where(a=>a.GroupId==groupId)
            .Select(a=>a.PersonId).Distinct().ToList();
    }

    public static List<Guid> MemberIdsForRole(ManpowerDbContext db, Guid groupId,
        Guid? teamId, string role, Guid? exclude=null) =>
        MemberIds(db,groupId,teamId).Where(id=>id!=exclude&&
            Role(db,groupId,teamId,id,false)==role).ToList();
}
