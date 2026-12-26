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
        if(db.TeamMembers.Any(m=>m.TeamId==target&&m.PersonId==id&&m.IsTeamLeader))
            return "supervisor";
        var linkRole=db.GroupTeams.Where(l=>l.GroupId==groupId&&l.TeamId==target)
            .Select(l=>l.Role).FirstOrDefault();
        if(linkRole!="auto")return linkRole??"";
        var requested=db.People.Where(p=>p.Id==id).Select(p=>p.RequestedRole).FirstOrDefault();
        return ManpowerRoles.IsWorkerRole(requested)?requested!.ToLowerInvariant():"member";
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
