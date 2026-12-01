using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Explicit operator-only account creation. Invoke from an authenticated Kali
/// Docker shell with --create-manpower-admin. NEVER expose this via HTTP.
/// </summary>
public static class ManpowerAdminProvisioning
{
    public static async Task CreateAsync(ManpowerDbContext db, IConfiguration config)
    {
        var username = ManpowerUsername.Normalize(config["ManpowerProvision:Username"]);
        var password = config["ManpowerProvision:Password"];
        var name = (config["ManpowerProvision:Name"] ?? "Cytech Manpower Administrator").Trim();

        if (!ManpowerUsername.IsValid(username))
            throw new InvalidOperationException("Valid ManpowerProvision__Username is required.");
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 14 or > 128)
            throw new InvalidOperationException("A password of 14 to 128 characters is required.");
        if (name.Length is < 2 or > 120)
            throw new InvalidOperationException("Admin display name must be 2 to 120 characters.");
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Apply Manpower database migrations first.");
        if (await db.People.AnyAsync(p => p.Username == username))
            throw new InvalidOperationException("This username already exists; no existing account was modified.");

        var person = new MmPerson
        {
            Name = name,
            Username = username,
            IsActive = true,
            IsManpowerAdmin = true,
        };
        person.PasswordHash = new PasswordHasher<MmPerson>().HashPassword(person, password);
        db.People.Add(person);
        await db.SaveChangesAsync();
        Console.WriteLine("New Manpower administrator account created successfully.");
        // Never write plaintext passwords, hashed secrets or API tokens to logs.
    }
}
