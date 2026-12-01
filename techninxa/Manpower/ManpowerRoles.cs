namespace Techninxa.Manpower;

// Role choice during registration is a REQUEST, never an authorization grant.
// Effective rights remain scoped to an administrator-approved group assignment.
public static class ManpowerRoles
{
    public const string Member = "member";
    public const string Supervisor = "supervisor";
    public const string Engineer = "engineer";
    public static bool IsWorkerRole(string? role) =>
        role is Member or Supervisor or Engineer;
    public static string Label(string role) => role switch {
        Supervisor => "Supervisor", Engineer => "Engineer",
        Member => "Member", _ => "Unknown"
    };
}
