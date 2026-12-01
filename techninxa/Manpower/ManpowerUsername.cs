using System.Text.RegularExpressions;

namespace Techninxa.Manpower;

/// <summary>
/// Validates historical handle-style names and email-style Manpower login names.
/// The username is an identifier, not proof that an email address is owned.
/// </summary>
public static partial class ManpowerUsername
{
    [GeneratedRegex(@"^[a-z0-9_.-]{3,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandlePattern();

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9._+-]{0,62}[a-z0-9])?@[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    public static string Normalize(string? value) => (value ?? "").Trim().ToLowerInvariant();

    public static bool IsValid(string? value)
    {
        var username = Normalize(value);
        if (username.Length > 80) return false;
        return HandlePattern().IsMatch(username) || EmailPattern().IsMatch(username);
    }
}
