using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using techninxa.Models;
namespace Techninxa.Services;
public static class AdminCredentials
{
    private const string Prefix = "identity:";
    private static readonly PasswordHasher<AdminUser> Hasher = new();
    public static bool Verify(AdminUser user, string password)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrEmpty(user.Password) || !user.Password.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        try { return Hasher.VerifyHashedPassword(user, user.Password[Prefix.Length..], password) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }
    }
    public static async Task<bool> BootstrapAsync(ApplicationDbContext db, IConfiguration config, bool required)
    {
        var email = config["BootstrapAdmin:Email"]?.Trim();
        var password = config["BootstrapAdmin:Password"];
        if (!required && string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(password)) return false;
        if (string.IsNullOrWhiteSpace(email) || email.Length > 150 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) || string.IsNullOrWhiteSpace(password) || password.Length is < 14 or > 128)
            throw new InvalidOperationException("Set BootstrapAdmin__Email to a valid email and BootstrapAdmin__Password to a password of 14 to 128 characters.");

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var user = await db.User.SingleOrDefaultAsync(x => x.Username == email);
        if (user == null) { user = new AdminUser { Username = email }; db.User.Add(user); }
        user.Password = Prefix + Hasher.HashPassword(user, password);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }
}
