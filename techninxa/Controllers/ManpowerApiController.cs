using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

/// <summary>
/// Versioned workforce API. Mobile requests never inherit corporate web cookies:
/// all protected endpoints demand a revocable database-backed bearer session.
/// </summary>
[ApiController]
[Route("api/v1/manpower")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class ManpowerApiController(
    ManpowerDbContext db, ManpowerPermitReader reader, ILogger<ManpowerApiController> logger) : ControllerBase
{
    private static readonly PasswordHasher<MmPerson> Hasher = new();
    private static readonly Regex UsernameRule = new(@"^[a-z0-9_.-]{3,60}$", RegexOptions.Compiled);
    private static readonly Regex TokenRule = new(@"^[A-Za-z0-9_-]{43}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions InputJson = new(JsonSerializerDefaults.Web);

    private async Task<MmPerson?> Current(CancellationToken ct = default)
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        if (!TokenRule.IsMatch(token)) return null;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var now = DateTime.UtcNow;
        var session = await db.ApiSessions.AsNoTracking().SingleOrDefaultAsync(
            s => s.TokenHash == hash && s.RevokedAtUtc == null && s.ExpiresAtUtc > now, ct);
        return session == null ? null : await db.People.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == session.PersonId && p.IsActive, ct);
    }
    private async Task<MmApiSession?> ActiveSession(CancellationToken ct = default)
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        if (!TokenRule.IsMatch(token)) return null;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        return await db.ApiSessions.SingleOrDefaultAsync(s => s.TokenHash == hash
            && s.RevokedAtUtc == null && s.ExpiresAtUtc > DateTime.UtcNow, ct);
    }
    private bool Member(MmPerson p, Guid groupId) => p.IsManpowerAdmin ||
        db.Groups.Any(g=>g.Id==groupId && !g.IsArchived) &&
        db.Assignments.Any(a=>a.GroupId==groupId && a.PersonId==p.Id);
    private bool Supervisor(MmPerson p, Guid groupId) => p.IsManpowerAdmin ||
        db.Groups.Any(g=>g.Id==groupId&&!g.IsArchived) &&
        db.Assignments.Any(a=>a.GroupId==groupId&&a.PersonId==p.Id&&a.Role=="supervisor");
    private bool Engineer(MmPerson p, Guid groupId) => !p.IsManpowerAdmin &&
        db.Groups.Any(g=>g.Id==groupId&&!g.IsArchived) &&
        db.Assignments.Any(a=>a.GroupId==groupId&&a.PersonId==p.Id&&a.Role=="engineer");
    private bool NoticePublisher(MmPerson p) => p.IsManpowerAdmin ||
        db.Assignments.Any(a=>a.PersonId==p.Id&&a.Role=="supervisor"&&
            db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived));
    private object PublicPerson(MmPerson p, bool admin) => new {
        id=p.Id.ToString(), name=p.Name, username=p.Username, isAdmin=p.IsManpowerAdmin,
        hourlyRate=admin?p.HourlyRate:null as decimal?
    };
    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Iso(DateTime d) => d.ToUniversalTime().ToString("O",CultureInfo.InvariantCulture);
    public sealed record LoginRequest(string Username, string Password);
    public sealed record RegisterRequest(string Name, string Username, string Password);

    [HttpPost("auth/login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var username=(request.Username??"").Trim().ToLowerInvariant();
        var person=await db.People.SingleOrDefaultAsync(p=>p.Username==username&&p.IsActive,ct);
        if(person==null||string.IsNullOrEmpty(request.Password) ||
            Hasher.VerifyHashedPassword(person,person.PasswordHash,request.Password)==PasswordVerificationResult.Failed)
            return Unauthorized(new {error="Invalid username or password."});
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
        var expiry = DateTime.UtcNow.AddHours(12);
        db.ApiSessions.Add(new MmApiSession {PersonId=person.Id,
            TokenHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
            ExpiresAtUtc=expiry});
        await db.SaveChangesAsync(ct);
        return Ok(new {token, expiresAt=Iso(expiry), user=PublicPerson(person,person.IsManpowerAdmin)});
    }

    [HttpPost("auth/register")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var name=(request.Name??"").Trim();
        var username=(request.Username??"").Trim().ToLowerInvariant();
        if(name.Length is < 2 or > 120 || !UsernameRule.IsMatch(username) ||
           request.Password is null || request.Password.Length is < 8 or > 128)
            return BadRequest(new {error="Provide a name, valid username and password (8–128 characters)."});
        if(await db.People.AnyAsync(p=>p.Username==username,ct))
            return Conflict(new {error="Username already exists."});
        var person=new MmPerson{Name=name,Username=username};
        person.PasswordHash=Hasher.HashPassword(person,request.Password);
        db.People.Add(person);
        try {await db.SaveChangesAsync(ct);}
        catch(DbUpdateException) {return Conflict(new {error="Username already exists."});}
        return StatusCode(201,new {id=person.Id.ToString(), message="Account created. Sign in to continue."});
    }

    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var session=await ActiveSession(ct);
        if(session==null)return Unauthorized();
        if(await db.People.AnyAsync(p=>p.Id==session.PersonId&&p.IsActive,ct)==false)
            return Unauthorized();
        session.RevokedAtUtc=DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("auth/me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var p=await Current(ct);
        if(p==null)return Unauthorized();
        var assigned=await db.Assignments.AsNoTracking()
            .Where(a=>a.PersonId==p.Id&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived))
            .Select(a=>new {groupId=a.GroupId.ToString(),role=a.Role}).ToListAsync(ct);
        return Ok(new {user=PublicPerson(p,p.IsManpowerAdmin),assignments=assigned});
    }

    // One consistent SQL-backed snapshot for both the web workflows and Flutter client.
    // Every non-admin collection is scoped to the signed-in worker's assignments.
    [HttpGet("bootstrap")]
    public async Task<IActionResult> Bootstrap(CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        var admin=actor.IsManpowerAdmin;
        var assignments=await db.Assignments.AsNoTracking().ToListAsync(ct);
        var groupsAll=await db.Groups.AsNoTracking().Where(g=>!g.IsArchived).ToListAsync(ct);
        var permittedIds=admin?groupsAll.Select(g=>g.Id).ToHashSet():
            assignments.Where(a=>a.PersonId==actor.Id).Select(a=>a.GroupId)
                .Where(g=>groupsAll.Any(x=>x.Id==g)).ToHashSet();
        var groupAssignments=assignments.Where(a=>permittedIds.Contains(a.GroupId)).ToList();
        var groups=groupsAll.Where(g=>permittedIds.Contains(g.Id)).ToList();
        var teamMembersAll=await db.TeamMembers.AsNoTracking().ToListAsync(ct);
        var teamIds=admin?(await db.Teams.AsNoTracking().Select(t=>t.Id).ToListAsync(ct)).ToHashSet():
            teamMembersAll.Where(t=>t.PersonId==actor.Id).Select(t=>t.TeamId).ToHashSet();
        var teams=await db.Teams.AsNoTracking().Where(t=>teamIds.Contains(t.Id)).ToListAsync(ct);
        var tm=teamMembersAll.Where(t=>teamIds.Contains(t.TeamId)).ToList();
        var visiblePeopleIds=admin ? null :
            tm.Select(t=>t.PersonId).Concat(groupAssignments.Select(a=>a.PersonId))
              .Append(actor.Id).ToHashSet();
        var people=await db.People.AsNoTracking().Where(p=>admin ||
            visiblePeopleIds!.Contains(p.Id)).ToListAsync(ct);
        var events=await db.Events.AsNoTracking().Where(e=>permittedIds.Contains(e.GroupId))
            .OrderByDescending(e=>e.CreatedAtUtc).Take(2000).ToListAsync(ct);
        var complaints=await db.Complaints.AsNoTracking().Where(c=>permittedIds.Contains(c.GroupId))
            .OrderByDescending(c=>c.CreatedAtUtc).Take(1000).ToListAsync(ct);
        var attendance=await db.Attendance.AsNoTracking().Where(a=>admin||permittedIds.Contains(a.GroupId))
            .OrderByDescending(a=>a.WorkDate).Take(2000).ToListAsync(ct);
        var attIds=attendance.Select(a=>a.Id).ToHashSet();
        var lines=await db.AttendanceLines.AsNoTracking().Where(a=>attIds.Contains(a.AttendanceId)).ToListAsync(ct);
        var approvals=await db.Approvals.AsNoTracking().Where(a=>attIds.Contains(a.AttendanceId)).ToListAsync(ct);
        var notices=await db.WorkNotices.AsNoTracking()
            .Where(n=>admin||n.AuthorId==actor.Id||
                db.WorkNoticeMembers.Any(m=>m.NoticeId==n.Id&&m.PersonId==actor.Id))
            .OrderByDescending(n=>n.CreatedAtUtc).Take(1000).ToListAsync(ct);
        var noticeIds=notices.Select(n=>n.Id).ToHashSet();
        var noticeMembers=await db.WorkNoticeMembers.AsNoTracking()
            .Where(m=>noticeIds.Contains(m.NoticeId)).ToListAsync(ct);
        var wagePolicy=await db.Settings.AsNoTracking().Where(s=>s.Id==1)
            .Select(s=>s.OvertimeMultiplier).FirstOrDefaultAsync(ct);
        var mappedReports=attendance.Select(a=>{
            var entries=lines.Where(l=>l.AttendanceId==a.Id).ToList();
            var approvalsFor=approvals.Where(x=>x.AttendanceId==a.Id).ToList();
            return new {
                id=a.Id.ToString(),groupId=a.GroupId.ToString(),groupName=a.GroupName,
                date=Day(a.WorkDate),authorId=a.PublishedById?.ToString()??"",
                createdAt=Iso(a.PublishedAtUtc),isSuperseded=a.IsSuperseded,
                present=entries.ToDictionary(l=>l.PersonId.ToString(),l=>l.Present),
                hours=entries.ToDictionary(l=>l.PersonId.ToString(),l=>(double)l.Hours),
                rateSnapshot=entries.ToDictionary(l=>l.PersonId.ToString(),l=>l.RateSnapshot),
                otMultiplier=(double)a.OvertimeMultiplier,
                permit=new {code=a.PermitCode,imagePath=$"/api/v1/manpower/attendance/{a.Id}/permit",
                    scannedAt=Iso(a.ScannedAtUtc)},
                approvals=approvalsFor.ToDictionary(x=>x.EngineerId.ToString(),
                    x=>new{engineerId=x.EngineerId.ToString(),engineerName=x.EngineerName,
                        approvedAt=Iso(x.ApprovedAtUtc)})
            };
        }).ToList();
        return Ok(new {
            schemaVersion=1, currentUserId=actor.Id.ToString(),user=PublicPerson(actor,admin),
            overtimeMultiplier=(double)(wagePolicy==0?1:wagePolicy),
            people=people.Select(p=>PublicPerson(p,admin)).ToList(),
            teams=teams.Select(t=>new{id=t.Id.ToString(),t.Name,t.Description,
                memberIds=tm.Where(x=>x.TeamId==t.Id).Select(x=>x.PersonId.ToString()).ToList()}),
            groups=groups.Select(g=>new{id=g.Id.ToString(),g.Name,g.Description,
                imageUrl=g.ImagePath==null?null:$"/api/v1/manpower/groups/{g.Id}/image",
                members=groupAssignments.Where(a=>a.GroupId==g.Id).Select(a=>
                    new{personId=a.PersonId.ToString(),a.Role,assignedOn=Day(a.AssignedOn)})}),
            events=events.Select(e=>new{id=e.Id.ToString(),groupId=e.GroupId.ToString(),
                e.Kind,authorId=e.AuthorId?.ToString()??"",e.Text,
                timestamp=Iso(e.CreatedAtUtc),referenceId=e.ReferenceId?.ToString()}),
            attendance=mappedReports,
            complaints=complaints.Select(c=>new{id=c.Id.ToString(),groupId=c.GroupId.ToString(),
                authorId=c.AuthorId.ToString(),c.Text,c.Status,createdAt=Iso(c.CreatedAtUtc)}),
            workNotices=notices.Select(n=>new{id=n.Id.ToString(),authorId=n.AuthorId?.ToString()??"",
                n.Company,n.Location,date=Day(n.WorkDate),n.ReportingTime,n.Instructions,
                createdAt=Iso(n.CreatedAtUtc),
                memberIds=noticeMembers.Where(m=>m.NoticeId==n.Id).Select(m=>m.PersonId.ToString())})
        });
    }
}
