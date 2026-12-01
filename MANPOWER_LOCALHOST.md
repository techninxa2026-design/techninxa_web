# Cytech Manpower Management — localhost setup

This is the SQL Server-backed ASP.NET Core MVC web implementation of Cytech Manpower's Flutter UI workflows. No changes have been deployed to cytechbd.com. All new data is placed in independent Mm* tables and private uploaded-file storage. The existing public-site Projects, User, TeamMembers, catalogue, scheduling and chat systems are preserved.

## Implemented workflows

- Separate real password-hashed registration, login and admin bootstrap (not the corporate admin login).
- Admin workers, hourly wage rates, multiple teams, group creation/editing, optional cover image, dated member assignment and per-group supervisor/engineer/member roles.
- Group chat using SignalR notifications, official attendance notices, engineer complaint and supervisor issue review.
- Public work notices with company, work site, reporting date/time, instructions and selected registered team members.
- Work Permit camera/gallery scan with server-side OCR; only a server-generated, verified five-digit permit code and unexpired scan token allows attendance publication. Stored photos, permit numbers, hours, rates, date and overtime policy survive across server restarts.
- Engineer approval inbox: independent group-scoped approvals, engineer names and timestamps; new revisions require new approvals.
- Admin search and daily attendance PDF export with optional Work Permit image pages; approved text green, pending red.
- Monthly accounts with regular/overtime hours, saved hourly rates, worker statements, and monthly gross wage PDF.
- Archive groups and teams without erasing historical attendance, wage and approval evidence.

Flutter's pre-existing device-local records are NOT automatically synced with this new MVC web backend. This implementation is for the web browser first; a future Flutter API integration will require a separate release.

## Pull this localhost feature branch (PowerShell)

~~~powershell
git clone -b feature/manpower-mvc-localhost https://github.com/techninxa2026-design/techninxa_web.git
cd techninxa_web
git pull --ff-only origin feature/manpower-mvc-localhost
dotnet --version
~~~

If the repo is already cloned:

~~~powershell
git fetch origin
git switch feature/manpower-mvc-localhost
git pull --ff-only origin feature/manpower-mvc-localhost
~~~

Requires .NET 10 SDK, SQL Server Express or LocalDB and Tesseract OCR with English language data.

## Local SQL Server connection string

Choose ONE of the following. Each uses Windows authentication and a new LOCAL database named CytechManpowerLocal (never use your live Kali database):

LocalDB / Visual Studio:

~~~powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=CytechManpowerLocal;Integrated Security=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
~~~

SQL Server Express named instance:

~~~powershell
$env:ConnectionStrings__DefaultConnection = "Server=localhost\SQLEXPRESS;Database=CytechManpowerLocal;Integrated Security=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
~~~

Keep the variable set in the SAME PowerShell process for all steps. Run migrations, then create a separate Manpower administrator:

~~~powershell
dotnet restore .\techninxa.sln
dotnet run --project .\techninxa\techninxa.csproj --no-launch-profile -- --migrate

$env:ManpowerBootstrap__Username = "cytechadmin"
$env:ManpowerBootstrap__Name = "Cytech Manpower Administrator"
$secure = Read-Host "New password (12 to 128 characters)" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $env:ManpowerBootstrap__Password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
}
dotnet run --project .\techninxa\techninxa.csproj --no-launch-profile -- --bootstrap-manpower
Remove-Item Env:\ManpowerBootstrap__Password
Remove-Item Env:\ManpowerBootstrap__Username
Remove-Item Env:\ManpowerBootstrap__Name
~~~

Install Tesseract OCR with English language data. If it is not in PATH, set the executable in this shell:

~~~powershell
$env:Manpower__OcrExecutable = "C:\Program Files\Tesseract-OCR\tesseract.exe"
& $env:Manpower__OcrExecutable --version
$env:ASPNETCORE_URLS = "http://localhost:5088"
dotnet run --project .\techninxa\techninxa.csproj --no-launch-profile
~~~

Open http://localhost:5088/manpower

Sign in as cytechadmin with the bootstrap password you selected. Do not reuse your corporate admin password.

## QA and limits

~~~powershell
dotnet build .\techninxa.sln -c Release
node --check .\techninxa\wwwroot\js\manpower.js
~~~

GitHub CI builds the .NET solution, applies the official EF migration to disposable SQL Server and tests both original Cytech website and new Manpower APIs with role-aware smoke checks. This branch remains local-only until those checks complete and you approve any live deployment.

Work Permit OCR was calibrated against the provided 16385 sample photo using a 90-degree counterclockwise rotation, but recognition can fail for blurred, angled or alternate form templates. The operator must confirm the detected code matches the source photo. Invalid or missing OCR always blocks publication.

Payroll rules: regular hours = min(hours, 8); overtime hours = max(hours - 8, 0). Wage = regular hours * wage snapshot + overtime hours * wage snapshot * saved overtime multiplier (1.0x, 1.5x, or 2.0x). Latest group/date attendance is used; superseded reports remain in the audit history. Reports show estimated gross wages, not proof of disbursement or statutory payslips.

Private stored data lives under techninxa/data/manpower on local Windows or Docker's manpower-data volume. Back up the SQL database, private photos and ASP.NET Data Protection keys together. Uploaded scans are not accessible from wwwroot. Do not place work-permit photos, wage data or password secrets in GitHub.

Do NOT run live production migrations or deploy this feature against Kali's existing database until separately approved.
