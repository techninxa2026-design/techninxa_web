namespace Techninxa.Manpower;

// Role choice during registration is a REQUEST, never an authorization grant.
// Effective rights remain scoped to an administrator-approved group assignment.
public static class ManpowerRoles
{
    public const string Member = "member";
    public const string Supervisor = "supervisor";
    public const string Engineer = "engineer";
    public static string Normalize(string? role) => role?.Trim().ToLowerInvariant() switch {
        "team leader" or "teamleader" or "team_leader" or "team-leader" => Supervisor,
        var value => value ?? ""
    };

    // Workers may be selected for work. Engineers remain eligible for review
    // and team membership, including when a team has a fixed member policy.
    public static IQueryable<MmPerson> Workers(ManpowerDbContext db,Guid? groupId=null) =>
        db.People.Where(p=>p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin&&
            p.RequestedRole!=Engineer&&!db.Teams.Any(t=>t.ResponsibleEngineerId==p.Id)&&!db.Assignments.Any(a=>a.PersonId==p.Id&&a.Role==Engineer&&
                (groupId==null||a.GroupId==groupId)&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived)));

    public static bool IsWorkerRole(string? role) =>
        string.Equals(role,Member,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Supervisor,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Engineer,StringComparison.OrdinalIgnoreCase);
    public static bool IsPaidWorkerRole(string? role) =>
        string.Equals(role,Member,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Supervisor,StringComparison.OrdinalIgnoreCase);
    public static string Label(string role) => role.Trim().ToLowerInvariant() switch {
        Supervisor => "Supervisor / Team Leader", Engineer => "Engineer",
        Member => "Member", _ => "Unknown"
    };
}
