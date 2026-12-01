# Cytech Manpower MVC — Localhost Testing

The manpower portal is at /manpower within the existing ASP.NET Core 10 MVC website. It uses the same SQL Server connection as the corporate app, but its own Mm* tables, ManpowerDbContext and __ManpowerMigrationsHistory. No existing tables are removed.

## Windows local setup

Requirements: .NET 10 SDK, SQL Server Express/Developer and Tesseract OCR and ImageMagick installed with their executables on PATH, including Tesseract English language data, with tesseract.exe available on PATH. Set a database connection in a terminal; do not commit passwords.

```powershell
git fetch origin
git switch main
git pull --ff-only origin main
dotnet restore techninxa.sln
dotnet build techninxa.sln -c Debug
$env:ConnectionStrings__DefaultConnection = 'Server=.\SQLEXPRESS;Database=CytechMvcLocal;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;'
dotnet run --project techninxa/techninxa.csproj -- --migrate
dotnet run --project techninxa/techninxa.csproj --urls http://localhost:5100
```

Open http://localhost:5100/manpower/register to register a worker and /AdminAccess to use the existing website administrator. After signing in as admin visit http://localhost:5100/manpower.

If SQL Server is installed as a default instance rather than SQLEXPRESS, use `Server=localhost` in the Windows Authentication connection string. For a SQL-authenticated local instance, the equivalent format is:

```text
Server=localhost,1433;Database=CytechMvcLocal;User Id=YOUR_SQL_USER;Password=YOUR_SQL_PASSWORD;Encrypt=True;TrustServerCertificate=True;
```

First admin bootstrap/reset (change both placeholders, never commit secrets):

```powershell
$env:BootstrapAdmin__Email = 'admin@example.test'
$env:BootstrapAdmin__Password = '<use-your-own-strong-14-character-or-longer-password>'
dotnet run --project techninxa/techninxa.csproj -- --migrate
Remove-Item Env:\BootstrapAdmin__Email
Remove-Item Env:\BootstrapAdmin__Password
```

## Implemented workflows

- Password-hashed worker registration/login and separate existing Cytech admin session.
- Team CRUD, multiple member assignments, optional group covers, supervisor/engineer/member group roles and assignment dates.
- Server-backed group chat, highlighted engineer complaints and supervisor/admin complaint resolution.
- Supervisor/admin daily attendance with 8-hour regular time, extra overtime, and per-person captured rate snapshots.
- Mandatory Work Permit photo, server-side OCR with Tesseract and explicit confirmation of the detected five-digit PTW code. Protected photos are not public static files.
- Work notices targeted to selected team members with company, site, date, time and instructions.
- Engineer approval queue, individual approval names and times, corrected report audit trail and duplicate-approval prevention.
- Admin day-wise attendance records, printing (including status colors), monthly payroll and worker breakdowns; select Save as PDF from browser print dialog.
- Historical attendance retained on group archive and superseding rules for newer group/date reports.

## Key limitations and safety

This is a separately persisted WEB implementation, not an automatic synchronization service for the existing offline Flutter app. No offline Flutter records are imported. Work Permit OCR cannot guarantee number recognition or document authenticity; test the provided photo 16385 and other real permit formats. Tesseract must be installed. Use a disposable or backed-up local database for testing. Do not deploy to your live server until you explicitly approve production deployment.

Private evidence is written outside wwwroot at App_Data/Manpower/Permits (Docker uses persistent manpower-evidence volume). Back up BOTH SQL Server and evidence files. Never run docker compose down -v against production.

## Acceptance tests

1. Register two workers, test wrong passwords and unique usernames.
2. Authenticate with existing Cytech admin, set worker rates and create teams and groups.
3. Assign group roles and verify nonmembers cannot see group data or attachments.
4. Post chat and engineer complaints; mark complaints Under Review and Resolved.
5. Send Public Notices to selected workers; confirm only recipients and author/admin see them.
6. Upload an unclear Work Permit: publishing must fail. Scan a clear permit, read and visually confirm its printed number; publish one worker for 8h and another for 9h.
7. Verify Admin attendance records, private permit image, regular hours and overtime.
8. Engineer approves, cannot approve twice, and the notice shows their name and timestamp. Publish corrected attendance and verify new approval is required.
9. Verify monthly payroll with wage rate snapshots and selected month/group; print and save day and month PDFs.
10. Archive group; audit history and payroll must remain intact.
11. Run clean .NET build, migrations and end-to-end smoke tests before publishing.

## Permit scanner QA clarification

The reader first validates full-page landmarks and checks five-digit PTW serial candidates. On difficult but clear real photographs where one digit is dropped by the first full-page OCR pass, it now crops the detected upper-right `PTW No.` region, enlarges/sharpens it and requires two independent number-only Tesseract passes (`psm 6` and `psm 11`) to agree before accepting the code. It never accepts a missing, conflicting, non-five-digit or unconfirmed serial. This behavior was checked using the supplied example whose expected code is `16385`. Keep the whole permit visible when photographing. OCR remains a readability check rather than authenticity verification.
