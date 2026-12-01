using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public static class ManpowerBootstrap
{
    private static readonly PasswordHasher<MmUser> Hasher = new();

    public static async Task CreateAdminAsync(ApplicationDbContext db,IConfiguration config)
    {
        var username=(config["ManpowerBootstrap:Username"]??"").Trim().ToLowerInvariant();
        var password=config["ManpowerBootstrap:Password"]??"";
        var name=(config["ManpowerBootstrap:Name"]??"Cytech Manpower Administrator").Trim();
        if(username.Length is < 3 or > 60 || password.Length is < 12 or > 128 || name.Length is < 2 or > 120)
            throw new InvalidOperationException("Set ManpowerBootstrap__Username (3-60), ManpowerBootstrap__Password (12-128) and optional ManpowerBootstrap__Name.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var user=await db.MmUsers.SingleOrDefaultAsync(x=>x.Username==username);
        if(user==null)
        {
            user=new MmUser { Username=username,Name=name,IsAdmin=true,IsActive=true };
            db.MmUsers.Add(user);
        }
        else if(!user.IsAdmin)
            throw new InvalidOperationException("This username belongs to a worker. Refusing privilege escalation.");
        user.Name=name;
        user.PasswordHash=Hasher.HashPassword(user,password);
        if(!await db.MmSettings.AnyAsync()) db.MmSettings.Add(new MmSettings { OvertimeMultiplier=1m });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public static string Hash(MmUser user,string password)=>Hasher.HashPassword(user,password);
    public static bool Verify(MmUser user,string password)=>
        !string.IsNullOrWhiteSpace(password)&&
        !string.IsNullOrWhiteSpace(user.PasswordHash)&&
        Hasher.VerifyHashedPassword(user,user.PasswordHash,password)!=PasswordVerificationResult.Failed;
}
