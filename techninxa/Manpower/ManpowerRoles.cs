namespace Techninxa.Manpower;

// Role choice during registration is a REQUEST, never an authorization grant.
// Effective rights remain scoped to an administrator-approved group assignment.
public static class ManpowerRoles
{
    public const string Member = "member";
    public const string Supervisor = "supervisor";
    public const string Engineer = "engineer";
    public static bool IsWorkerRole(string? role) =>
        string.Equals(role,Member,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Supervisor,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Engineer,StringComparison.OrdinalIgnoreCase);
    public static bool IsPaidWorkerRole(string? role) =>
        string.Equals(role,Member,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role,Supervisor,StringComparison.OrdinalIgnoreCase);
    public static string Label(string role) => role.Trim().ToLowerInvariant() switch {
        Supervisor => "Supervisor", Engineer => "Engineer",
        Member => "Member", _ => "Unknown"
    };
}
