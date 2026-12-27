using Microsoft.AspNetCore.Authentication;
using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Techninxa;
using Techninxa.Hubs;
using Techninxa.Services;
using Techninxa.Manpower;

var migrateOnly = args.Contains("--migrate");
var resetAdmin = args.Contains("--reset-admin");
var createManpowerAdmin = args.Contains("--create-manpower-admin");
var builder = WebApplication.CreateBuilder(args.Where(x => x is not ("--migrate" or "--reset-admin" or "--create-manpower-admin")).ToArray());
var connection = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connection))
    throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection.");
builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
builder.Services.AddAuthentication("CompanyChat").AddCookie("CompanyChat", options =>
{
    options.Cookie.Name = ".Techninxa.Chat";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Configuration.GetValue<bool>("ReverseProxy:EdgeTerminatesHttps") ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthentication().AddCookie("Manpower", options =>
{
    options.Cookie.Name = ".Cytech.Manpower";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Configuration.GetValue<bool>("ReverseProxy:EdgeTerminatesHttps") ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthorization();
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(connection));
builder.Services.AddDbContext<ManpowerDbContext>(options => options.UseSqlServer(connection,
    sql => sql.MigrationsHistoryTable("__ManpowerMigrationsHistory")));
builder.Services.AddScoped<ManpowerPermitReader>();
builder.Services.AddScoped<ManpowerInventoryFiles>();
builder.Services.AddScoped<ManpowerInventoryService>();
builder.Services.AddScoped<ManpowerNotificationService>();
builder.Services.AddScoped<ManpowerLateAttendanceService>();
builder.Services.AddScoped<ManpowerWorkEventService>();
builder.Services.AddScoped<ManpowerHardDeleteService>();
builder.Services.AddScoped<ManpowerSchedulingService>();
builder.Services.AddScoped<ManpowerPermanentWorkService>();
builder.Services.AddScoped<ManpowerTeamPermanenceService>();
builder.Services.AddScoped<ManpowerGroupTeamService>();
builder.Services.AddSingleton<ManpowerPushSender>();
builder.Services.AddHostedService<ManpowerPushOutboxWorker>();
builder.Services.AddHostedService<ManpowerWorkEventReminderWorker>();
builder.Services.AddScoped<ProductCatalogue>();
builder.Services.AddScoped<ManagedUploads>();
builder.Services.AddDistributedMemoryCache();
var edge = builder.Configuration.GetValue<bool>("ReverseProxy:EdgeTerminatesHttps");
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".Techninxa.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = edge ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.IdleTimeout = TimeSpan.FromMinutes(30);
});
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.SecurePolicy = edge ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});
var protection = builder.Services.AddDataProtection().SetApplicationName("techninxa-web");
var keys = builder.Configuration["DataProtection:KeyDirectory"];
if (!string.IsNullOrWhiteSpace(keys))
{
    Directory.CreateDirectory(keys);
    protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
}
if (edge)
{
    var proxy = builder.Configuration["ReverseProxy:KnownProxy"];
    if (!IPAddress.TryParse(proxy, out var address))
        throw new InvalidOperationException("Set ReverseProxy__KnownProxy to the trusted Docker gateway.");
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedFor;
        options.KnownProxies.Add(address);
        options.ForwardLimit = 1;
    });
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    foreach (var (name, limit) in new[] { ("login", 10), ("public-write", 20), ("appeal-write", 60) })
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
            }));
});
var app = builder.Build();
if (migrateOnly || resetAdmin || createManpowerAdmin)
{
    if (createManpowerAdmin && (migrateOnly || resetAdmin))
        throw new InvalidOperationException("Manpower admin provisioning must run as a separate command.");
    await using var scope = app.Services.CreateAsyncScope();
    if (createManpowerAdmin)
    {
        var manpowerDb = scope.ServiceProvider.GetRequiredService<ManpowerDbContext>();
        await ManpowerAdminProvisioning.CreateAsync(manpowerDb, app.Configuration);
        return;
    }
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    if (migrateOnly)
    {
        await db.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<ManpowerDbContext>().Database.MigrateAsync();
    }

    if (await AdminCredentials.BootstrapAsync(db, app.Configuration, required: resetAdmin))
        Console.WriteLine("Admin credentials saved. Sign in at /AdminAccess.");
    return;
}
if (edge) app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}
if (!edge) app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    await next();
});
app.UseRouting();
app.UseSession();
app.UseAuthentication();
// The manpower portal uses its own cookie while the corporate site keeps the CompanyChat scheme.
// Attach the independently authenticated workforce identity without changing legacy defaults.
app.Use(async (context, next) =>
{
    var manpower = await context.AuthenticateAsync("Manpower");
    if (manpower.Succeeded && manpower.Principal is not null)
        context.User = new System.Security.Claims.ClaimsPrincipal(
            context.User.Identities.Concat(manpower.Principal.Identities));
    await next();
});
// Chat attachments are not public website assets.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/uploads/chat", StringComparison.OrdinalIgnoreCase) &&
        context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = 401;
        return;
    }
    if (context.Request.Path.StartsWithSegments("/uploads/chat", StringComparison.OrdinalIgnoreCase))
        context.Response.Headers.CacheControl = "private, no-store";
    await next();
});
app.UseStaticFiles();
var bundledTeamPhotos = Path.Combine(app.Environment.WebRootPath, ItIotMedia.BundledTeamPhotos);
if (Directory.Exists(bundledTeamPhotos))
{
    // The uploads mount takes priority. Ship the old portraits outside it so an existing volume cannot hide them.
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(bundledTeamPhotos),
        RequestPath = "/uploads/teams"
    });
}
app.UseRateLimiter();
app.UseAuthorization();
app.Map("/error", () => Results.Problem("An unexpected error occurred.", statusCode: 500));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (ApplicationDbContext db, ManpowerDbContext manpower, CancellationToken ct) =>
{
    try
    {
        if (await db.Database.CanConnectAsync(ct)
            && await manpower.Database.CanConnectAsync(ct)
            && !(await db.Database.GetPendingMigrationsAsync(ct)).Any()
            && !(await manpower.Database.GetPendingMigrationsAsync(ct)).Any())
            return Results.Ok(new { status = "ready" });
    }
    catch (Exception) when (!ct.IsCancellationRequested) { }
    return Results.StatusCode(503);
});
app.MapStaticAssets();
app.MapHub<CompanyChatHub>("/companyChatHub");
app.MapControllerRoute("it-iot-services", "it-iot-services", new { controller = "Home", action = "Index" }).WithStaticAssets();
app.MapControllerRoute("default", "{controller=SitePages}/{action=Home}/{id?}").WithStaticAssets();
app.Run();
public partial class Program { }
