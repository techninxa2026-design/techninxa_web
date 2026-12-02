Warning: truncated output (original token count: 16206)
Total output lines: 999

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
using Techninxa.Services;

namespace techninxa.Controllers;

/// <summary>
/// Versioned workforce API. Mobile requests never inherit corporate web cookies:
/// all protected endpoints demand a revocable database-backed bearer session.
/// </summary>
[ApiController]
[Route("api/v1/manpower")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class ManpowerApiController : ControllerBase
{
    private readonly ManpowerDbContext db;
    private readonly ManpowerPermitReader reader;
    private readonly ManpowerInventoryService inventory;
    private readonly ManpowerInventoryFiles inventoryFiles;
    private readonly ManpowerNotificationService notifications;
    private readonly ILogger<ManpowerApiController> logger;

    public ManpowerApiController(ManpowerDbContext db, ManpowerPermitReader reader,
        ManpowerInventoryService inventory, ManpowerInventoryFiles inventoryFiles,
        ManpowerNotificationService notifications,
        ILogger<ManpowerApiController> logger)
    {
        this.db = db;
        this.reader = reader;
        this.inventory = inventory;
        this.inventoryFiles = inventoryFiles;
        this.notifications = notifications;
        this.logger = logger;
    }

    private static readonly PasswordHasher<MmPerson> Hasher = new();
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
            .SingleOrDefaultAsync(p => p.Id == session.PersonId && p.IsActive && p.DeletedAtUtc==null, ct);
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
        hourlyRate=admin?p.HourlyRate:null, requestedRole=p.RequestedRole,
        isActive=admin?p.IsActive:true, isDeleted=admin&&p.DeletedAtUtc!=null
    };
    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Iso(DateTime d) => DateTime.SpecifyKind(d,DateTimeKind.Utc).ToString("O",CultureInfo.InvariantCulture);
    public sealed record LoginRequest(string Username, string Password);
    public sealed record RegisterRequest(string Name, string Username, string Password,string? Role=null);

    [HttpPost("auth/login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var username=(request.Username??"").Trim().ToLowerInvariant();
        var person=await db.People.SingleOrDefaultAsync(p=>p.Username==username&&p.IsActive&&p.DeletedAtUtc==null,ct);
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
        if(name.Length is < 2 or > 120 || !ManpowerUsername.IsValid(username) ||
           request.Password is null || request.Password.Length is < 8 or > 128)
            return BadRequest(new {error="Provide a name, valid username and password (8–128 characters)."});
        if(await db.People.AnyAsync(p=>p.Username==username,ct))
            return Conflict(new {error="Username already exists."});
        var role=string.IsNullOrWhiteSpace(request.Role)?ManpowerRoles.Member:
            request.Role.Trim().ToLowerInvariant();
        if(!ManpowerRoles.IsWorkerRole(role))
            return BadRequest(new{error="Choose Member, Supervisor or Engineer. Admin is assigned separately."});
        var person=new MmPerson{Name=name,Username=username,RequestedRole=role};
        person.PasswordHash=Hasher.HashPassword(person,request.Password);
        db.People.Add(person);
        await notifications.EnqueueForAdminsAsync("New account awaiting approval",
            $"{person.Name} registered as a {ManpowerRoles.Label(person.RequestedRole)}. Review the account and assign a team and group role.",
            "operations","important",person.Id,person.Name,ct:ct);
        try {await db.SaveChangesAsync(ct);}
        catch(DbUpdateException ex) {
            if(ManpowerUsername.IsDuplicateUsernameViolation(ex))
                return Conflict(new {error="Username already exists."});
            logger.LogError(ex,"Manpower API registration failed while saving the account.");
            return Problem(statusCode:StatusCodes.Status500InternalServerError,
                title:"Registration failed",
                detail:"We couldn't create your account right now. Please try again.");
        }
        return StatusCode(201,new {id=person.Id.ToString(),
            message="Account request sent. An administrator must assign you to a team and group before you can access workspaces."});
    }

    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var session=await ActiveSession(ct);
        if(session==null)return Unauthorized();
        if(await db.People.AnyAsync(p=>p.Id==session.PersonId&&p.IsActive&&p.DeletedAtUtc==null,ct)==false)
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
            (p.DeletedAtUtc==null&&visiblePeopleIds!.Contains(p.Id))).ToListAsync(ct);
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
                rateSnapshot=entries.ToDictionary(l=>l.PersonId.ToString(),l=>admin?l.RateSnapshot:null),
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
    public sealed record TeamInput(Guid? Id,string Name,string? Description,List<Guid>? MemberIds);
    public sealed record GroupInput(Guid? Id,string Name,string? Description);
    public sealed record AssignmentInput(Guid GroupId,List<Guid> PersonIds,string Role,DateTime AssignedOn);
    public sealed record MessageInput(string Text);
    public sealed record ComplaintStatusInput(string Status);
    public sealed record NoticeInput(string Company,string Location,DateTime Date,
        string ReportingTime,string? Instructions,List<Guid> MemberIds);
    public sealed record WorkerInput(Guid? Id,string Name,string Username,string? Password,decimal? HourlyRate,string? RequestedRole=null);
    public sealed record RateInput(decimal Multiplier);

    [HttpPost("teams")]
    public async Task<IActionResult> SaveTeam([FromBody] TeamInput input, CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>140||
           (input.Description??"").Length>1000)return BadRequest(new{error="Invalid team details."});
        var members=(input.MemberIds??[]).Distinct().ToList();
        if(await db.People.CountAsync(p=>members.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null,ct)!=members.Count)
            return BadRequest(new{error="All team members must be active workers."});
        var team=input.Id.HasValue?await db.Teams.FindAsync([input.Id.Value],ct):null;
        if(input.Id.HasValue&&team==null)return NotFound();
        var created=team==null;
        if(team==null){team=new MmTeam();db.Teams.Add(team);}
        team.Name=input.Name.Trim();team.Description=(input.Description??"").Trim();
        var previous=await db.TeamMembers.Where(m=>m.TeamId==team.Id).ToListAsync(ct);
        var removedIds=previous.Where(m=>!members.Contains(m.PersonId)).Select(m=>m.PersonId).Distinct().ToArray();
        var addedIds=members.Where(id=>previous.All(m=>m.PersonId!=id)).ToArray();
        db.TeamMembers.RemoveRange(previous.Where(m=>!members.Contains(m.PersonId)));
        foreach(var member in addedIds)
            db.TeamMembers.Add(new MmTeamMember{TeamId=team.Id,PersonId=member});
        var addedRecipients=addedIds.Where(id=>id!=actor.Id).ToArray();
        if(addedRecipients.Length>0)
            await notifications.EnqueueSystemEventAsync("Added to a team",
                $"You were added to the {team.Name} team.","operations","normal",
                actor.Id,actor.Name,addedRecipients,ct:ct);
        var removedRecipients=removedIds.Where(id=>id!=actor.Id).ToArray();
        if(removedRecipients.Length>0)
            await notifications.EnqueueSystemEventAsync("Removed from a team",
                $"You were removed from the {team.Name} team.","operations","important",
                actor.Id,actor.Name,removedRecipients,ct:ct);
        if(created)
            await notifications.EnqueueForAdminsAsync("New team created",
                $"{actor.Name} created the {team.Name} team.","operations","normal",
                actor.Id,actor.Name,ct:ct);
        await db.SaveChangesAsync(ct);
        return Ok(new{id=team.Id.ToString(),message="Team saved."});
    }
    [HttpDelete("teams/{id:guid}")]
    public async Task<IActionResult> DeleteTeam(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var team=await db.Teams.FindAsync([id],ct);if(team==null)return NotFound();
        var members=await db.TeamMembers.Where(m=>m.TeamId==id).Select(m=>m.PersonId).Distinct().ToListAsync(ct);
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(m=>m.TeamId==id));
        var recipients=members.Where(personId=>personId!=actor.Id)
            .Concat(await notifications.GetActiveAdminIdsAsync(actor.Id,ct)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("Team removed",
            $"The {team.Name} team was removed by {actor.Name}. Contact an administrator if this changes your work access.",
            "operations","important",actor.Id,actor.Name,recipients,ct:ct);
        db.Teams.Remove(team);await db.SaveChangesAsync(ct);return NoContent();
    }
    [HttpPost("groups")]
    public async Task<IActionResult> SaveGroup([FromBody] GroupInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>140||
           (input.Description??"").Length>1000)return BadRequest(new{error="Invalid group details."});
        var group=input.Id.HasValue?await db.Groups.FindAsync([input.Id.Value],ct):null;
…6206 tokens truncated… and ",accountChanges)} for {person.Name}.","operations","normal",
                actor.Id,actor.Name,ct:ct);
        return Ok(new{user=PublicPerson(person,true)});
    }

    // Soft-delete from every active client and revoke all bearer sessions.
    [HttpDelete("users/{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id,CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var worker=await db.People.FindAsync([id],ct);
        if(worker==null||worker.DeletedAtUtc!=null)return NotFound();
        if(worker.IsManpowerAdmin||worker.Id==actor.Id)
            return StatusCode(403,new{error="Administrator accounts cannot be deleted."});
        var archivedName=worker.Name;
        await ManpowerUserArchive.ArchiveAsync(db,worker,ct);
        await notifications.PublishToAdminsAsync("Worker account removed",
            $"{actor.Name} removed {archivedName}'s account from active access.","operations","important",
            actor.Id,actor.Name,ct:ct);
        return Ok(new{id=id.ToString(),archived=true,
            message="User access deleted. Historical payroll and attendance are retained."});
    }

    [HttpPost("users/{id:guid}/assign")]
    public async Task<IActionResult> AssignUser(Guid id,[FromBody] UserAssignInput input,CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(!ManpowerRoles.IsWorkerRole(input.Role))
            return BadRequest(new{error="Invalid group role."});
        if(!await db.People.AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null,ct)||
           !await db.Teams.AnyAsync(t=>t.Id==input.TeamId,ct)||
           !await db.Groups.AnyAsync(g=>g.Id==input.GroupId&&!g.IsArchived,ct))
            return BadRequest(new{error="Choose an active user, valid team and group."});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var team=await db.Teams.FindAsync([input.TeamId],ct);
        var group=await db.Groups.FindAsync([input.GroupId],ct);
        var workerName=await db.People.Where(p=>p.Id==id).Select(p=>p.Name).FirstOrDefaultAsync(ct)??"A worker";
        var teamMemberExists=await db.TeamMembers.AnyAsync(t=>t.TeamId==input.TeamId&&t.PersonId==id,ct);
        if(!teamMemberExists)
            db.TeamMembers.Add(new MmTeamMember{PersonId=id,TeamId=input.TeamId});
        var existing=await db.Assignments.SingleOrDefaultAsync(a=>a.PersonId==id&&a.GroupId==input.GroupId,ct);
        var accessChanged=!teamMemberExists||existing==null||existing.Role!=input.Role;
        if(existing==null)db.Assignments.Add(new MmAssignment{
            PersonId=id,GroupId=input.GroupId,Role=input.Role,AssignedOn=DateTime.UtcNow.Date});
        else {existing.Role=input.Role;existing.AssignedOn=DateTime.UtcNow.Date;}
        if(accessChanged)
            await notifications.EnqueueSystemEventAsync("Your account is approved",
                $"An administrator assigned you to {team?.Name??"a team"} and {group?.Name??"a group"} as {ManpowerRoles.Label(input.Role)}. Your group access is now active.",
                "operations","important",actor.Id,actor.Name,[id],input.GroupId,ct);
        if(accessChanged)
            await notifications.EnqueueForAdminsAsync("Worker access approved",
                $"{actor.Name} assigned {workerName} to {team?.Name??"a team"} and {group?.Name??"a group"} as {ManpowerRoles.Label(input.Role)}.",
                "operations","normal",actor.Id,actor.Name,input.GroupId,ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new{userId=id.ToString(),groupId=input.GroupId.ToString(),role=input.Role});
    }
    [HttpPost("settings/overtime")]
    public async Task<IActionResult> UpdateOvertime([FromBody] RateInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(input.Multiplier is not (1m or 1.5m or 2m))
            return BadRequest(new{error="Overtime multiplier must be 1, 1.5 or 2."});
        var policy=await db.Settings.FindAsync([1],ct);
        if(policy==null){policy=new MmSettings();db.Settings.Add(policy);}
        var previousMultiplier=policy.OvertimeMultiplier;
        policy.OvertimeMultiplier=input.Multiplier;
        await db.SaveChangesAsync(ct);
        if(previousMultiplier!=policy.OvertimeMultiplier) {
            var actorId=actor.Id;
            var recipients=await db.People.AsNoTracking().Where(person=>person.IsActive&&
                person.DeletedAtUtc==null&&person.Id!=actorId).Select(person=>person.Id).ToArrayAsync(ct);
            await notifications.PublishSystemEventAsync("Overtime policy updated",
                $"{actor.Name} changed the overtime multiplier to {policy.OvertimeMultiplier.ToString("0.##",CultureInfo.InvariantCulture)}×. The new rate applies to future attendance and payroll calculations.",
                "operations","important",actor.Id,actor.Name,recipients,ct:ct);
        }
        return Ok(new{multiplier=policy.OvertimeMultiplier});
    }

    public sealed record AttendanceMemberInput(Guid PersonId,bool Present,decimal Hours);
    [HttpPost("attendance/scan")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> ScanPermit([FromForm] Guid groupId,
        [FromForm] IFormFile? permit,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Supervisor(actor,groupId))return Forbid();
        if(permit==null)return BadRequest(new{error="A Work Permit image is required."});
        ManpowerPermitReader.Scan? scan=null;
        try{
            scan=await reader.ReadAndStoreAsync(permit,ct);
            return Ok(new{code=scan.Code,valid=true,
                instructions="Verify the five printed digits before publishing."});
        }catch(InvalidOperationException e){return BadRequest(new{error=e.Message});}
        finally{if(scan!=null)reader.Remove(scan.PrivateFileName);}
    }
    [HttpPost("attendance/publish")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> PublishAttendance(
        [FromForm] Guid groupId,[FromForm] DateTime workDate,
        [FromForm] string? confirmedCode,[FromForm] string? linesJson,
        [FromForm] IFormFile? permit,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Supervisor(actor,groupId))return Forbid();
        if(workDate==default||workDate.Date>DateTime.Today.AddDays(14))
            return BadRequest(new{error="Invalid work date."});
        if(permit==null||string.IsNullOrWhiteSpace(linesJson))
            return BadRequest(new{error="A Work Permit and attendance rows are required."});
        List<AttendanceMemberInput>? lines;
        try{lines=JsonSerializer.Deserialize<List<AttendanceMemberInput>>(linesJson,InputJson);}
        catch(JsonException){return BadRequest(new{error="Invalid attendance JSON."});}
        if(lines==null||lines.Count==0||lines.Select(x=>x.PersonId).Distinct().Count()!=lines.Count)
            return BadRequest(new{error="Each assigned worker must have one attendance row."});
        if(lines.Any(x=>x.Hours<0||x.Hours>24 || x.Hours*2!=decimal.Truncate(x.Hours*2) ||
            (!x.Present && x.Hours!=0)))
            return BadRequest(new{error="Hours must be 0–24 in half-hour increments. Absent workers have 0 hours."});
        var group=await db.Groups.AsNoTracking().SingleOrDefaultAsync(g=>g.Id==groupId&&!g.IsArchived,ct);
        if(group==null)return NotFound();
        var assignments=await db.Assignments.AsNoTracking().Where(a=>a.GroupId==groupId).ToListAsync(ct);
        if(assignments.Count==0||assignments.Count!=lines.Count ||
            assignments.Any(a=>!lines.Any(l=>l.PersonId==a.PersonId)))
            return BadRequest(new{error="Attendance must include all currently assigned group members."});
        var people=await db.People.AsNoTracking().Where(p=>assignments.Select(a=>a.PersonId).Contains(p.Id)&&p.IsActive)
            .ToDictionaryAsync(p=>p.Id,ct);
        if(people.Count!=assignments.Count)return BadRequest(new{error="Group contains inactive workers."});
        ManpowerPermitReader.Scan? scan=null;
        try{
            scan=await reader.ReadAndStoreAsync(permit,ct);
            if(scan.Code!=confirmedCode?.Trim()){
                reader.Remove(scan.PrivateFileName);
                return BadRequest(new{error="The confirmed five-digit code does not match OCR."});
            }
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            var previous=await db.Attendance.Where(a=>a.GroupId==groupId&&a.WorkDate==workDate.Date&&!a.IsSuperseded)
                .ToListAsync(ct);
            foreach(var old in previous)old.IsSuperseded=true;
            var setting=await db.Settings.FindAsync([1],ct);
            var record=new MmAttendance{GroupId=groupId,GroupName=group.Name,PublishedById=actor.Id,
                PublisherName=actor.Name,WorkDate=workDate.Date,PermitCode=scan.Code,
                PermitPhotoPath=scan.PrivateFileName,ScannedAtUtc=scan.ScannedAtUtc,
                OvertimeMultiplier=setting?.OvertimeMultiplier??1m};
            db.Attendance.Add(record);
            foreach(var line in lines){
                var worker=people[line.PersonId];
                db.AttendanceLines.Add(new MmAttendanceLine{AttendanceId=record.Id,
                    PersonId=worker.Id,PersonName=worker.Name,Present=line.Present,
                    Hours=line.Present?line.Hours:0,RateSnapshot=worker.HourlyRate});
            }
            db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=actor.Id,Kind="attendance",
                ReferenceId=record.Id,Text="Official attendance published - PTW "+scan.Code});
            var adminIds=await notifications.GetActiveAdminIdsAsync(actor.Id,ct);
            var adminSet=adminIds.ToHashSet();
            var otherMembers=assignments.Where(a=>a.Role!="engineer"&&a.PersonId!=actor.Id&&!adminSet.Contains(a.PersonId))
                .Select(a=>a.PersonId).Distinct().ToArray();
            var engineers=assignments.Where(a=>a.Role=="engineer"&&a.PersonId!=actor.Id&&!adminSet.Contains(a.PersonId))
                .Select(a=>a.PersonId).Distinct().ToArray();
            await notifications.EnqueueSystemEventAsync("Attendance published",
                $"{actor.Name} published attendance for {group.Name} on {workDate:dd MMM yyyy}. Open the group workspace to review it.",
                "operations","normal",actor.Id,actor.Name,otherMembers,groupId,ct);
            await notifications.EnqueueSystemEventAsync("Attendance review required",
                $"Attendance for {group.Name} on {workDate:dd MMM yyyy} is waiting for your engineer review.",
                "operations","important",actor.Id,actor.Name,engineers,groupId,ct);
            await notifications.EnqueueForAdminsAsync("Attendance published for review",
                $"{actor.Name} published attendance for {group.Name} on {workDate:dd MMM yyyy}; assigned engineers can now review it.",
                "operations","important",actor.Id,actor.Name,groupId,ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new{id=record.Id.ToString(),permitCode=record.PermitCode,
                approvalStatus="pending",message="Attendance published to SQL Server."});
        }catch(Exception ex) when(ex is InvalidOperationException or DbUpdateException or IOException){
            if(scan!=null)reader.Remove(scan.PrivateFileName);
            logger.LogWarning(ex,"Manpower API attendance publish failed");
            return BadRequest(new{error="Attendance publication failed. Check the permit and assigned workers."});
        }
    }
    [HttpPost("attendance/{id:guid}/approve")]
    public async Task<IActionResult> ApproveAttendance(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        var report=await db.Attendance.FindAsync([id],ct);
        if(report==null)return NotFound();
        if(report.PublishedById==actor.Id || report.IsSuperseded || !Engineer(actor,report.GroupId))
            return Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Entry(report).ReloadAsync(ct);
        if(report.IsSuperseded)return Conflict(new{error="A newer attendance report requires fresh approval."});
        if(await db.Approvals.AnyAsync(a=>a.AttendanceId==id&&a.EngineerId==actor.Id,ct))
            return Conflict(new{error="You already approved this attendance."});
        var approval=new MmApproval{AttendanceId=id,EngineerId=actor.Id,EngineerName=actor.Name};
        db.Approvals.Add(approval);
        var groupName=await db.Groups.Where(g=>g.Id==report.GroupId).Select(g=>g.Name).FirstOrDefaultAsync(ct)??report.GroupName;
        var approvalRecipients=new List<Guid>();
        if(report.PublishedById is Guid publisherId)approvalRecipients.Add(publisherId);
        approvalRecipients.AddRange(await notifications.GetActiveGroupRecipientIdsAsync(
            report.GroupId,["supervisor"],actor.Id,ct));
        approvalRecipients.AddRange(await notifications.GetActiveAdminIdsAsync(actor.Id,ct));
        await notifications.EnqueueSystemEventAsync("Attendance approved",
            $"{actor.Name} approved attendance for {groupName} on {report.WorkDate:dd MMM yyyy}.",
            "operations","normal",actor.Id,actor.Name,approvalRecipients,report.GroupId,ct);
        try{await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);}
        catch(DbUpdateException){return Conflict(new{error="Approval already exists."});}
        return Ok(new{engineerId=actor.Id.ToString(),engineerName=actor.Name,
            approvedAt=Iso(approval.ApprovedAtUtc)});
    }
    [HttpGet("attendance/{id:guid}/permit")]
    public async Task<IActionResult> PermitImage(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        var report=await db.Attendance.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==id,ct);
        if(report==null)return NotFound();
        if(!Member(actor,report.GroupId))return Forbid();
        if(string.IsNullOrWhiteSpace(report.PermitPhotoPath))return NotFound();
        var path=reader.Resolve(report.PermitPhotoPath);
        if(!System.IO.File.Exists(path))return NotFound();
        Response.Headers.CacheControl="private, no-store";
        return PhysicalFile(path,Path.GetExtension(path).ToLowerInvariant() switch{
            ".png"=>"image/png",".webp"=>"image/webp",_=>"image/jpeg"});
    }
    [HttpGet("groups/{id:guid}/image")]
    public async Task<IActionResult> GroupImage(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Member(actor,id))return Forbid();
        var g=await db.Groups.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(g?.ImagePath==null||!Regex.IsMatch(g.ImagePath,@"^[a-f0-9]{32}\.(png|jpg|webp)$"))
            return NotFound();
        var path=Path.Combine(reader.EvidenceRoot,"groups",g.ImagePath);
        if(!System.IO.File.Exists(path))return NotFound();
        Response.Headers.CacheControl="private, no-store";
        return PhysicalFile(path,Path.GetExtension(path).ToLowerInvariant() switch{
            ".png"=>"image/png",".webp"=>"image/webp",_=>"image/jpeg"});
    }
    [HttpPost("groups/{id:guid}/image")]
    [RequestSizeLimit(8*1024*1024)]
    public async Task<IActionResult> UploadGroupImage(Guid id,[FromForm] IFormFile? image,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var group=await db.Groups.FindAsync([id],ct);
        if(group==null||group.IsArchived)return NotFound();
        if(image==null || image.Length<=0 || image.Length>5*1024*1024)
            return BadRequest(new{error="Image required, up to 5 MB."});
        var reason=Techninxa.Services.ManagedUploads.ImageError(image);
        if(reason!=null)return BadRequest(new{error="Upload a valid JPG, PNG or WEBP image."});
        var ext=image.ContentType switch{
            "image/jpeg"=>".jpg","image/png"=>".png","image/webp"=>".webp",_=>""};
        if(ext=="")return BadRequest(new{error="Unsupported image type."});
        var dir=Path.Combine(reader.EvidenceRoot,"groups");Directory.CreateDirectory(dir);
        var fileName=Guid.NewGuid().ToString("N")+ext;
        var path=Path.Combine(dir,fileName);
        try{
            await using(var output=System.IO.File.Create(path)) await image.CopyToAsync(output,ct);
            group.ImagePath=fileName;await db.SaveChangesAsync(ct);
            return Ok(new{imageUrl=$"/api/v1/manpower/groups/{id}/image"});
        }catch{
            if(System.IO.File.Exists(path))System.IO.File.Delete(path);
            throw;
        }
    }
    [HttpGet("payroll")]
    public async Task<IActionResult> Payroll([FromQuery] string month,[FromQuery] Guid? groupId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(!DateTime.TryParseExact(month,"yyyy-MM",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var selected))
            return BadRequest(new{error="Month must be yyyy-MM."});
        var reports=await db.Attendance.AsNoTracking().Where(a=>!a.IsSuperseded &&
            a.WorkDate.Year==selected.Year&&a.WorkDate.Month==selected.Month&&
            (groupId==null||a.GroupId==groupId)).ToListAsync(ct);
        var ids=reports.Select(r=>r.Id).ToHashSet();
        var lines=await db.AttendanceLines.AsNoTracking()
            .Where(l=>ids.Contains(l.AttendanceId)).ToListAsync(ct);
        var workers=await db.People.AsNoTracking().ToDictionaryAsync(p=>p.Id,ct);
        var reportLookup=reports.ToDictionary(r=>r.Id);
        var details=lines.Select(line=>{
            reportLookup.TryGetValue(line.AttendanceId,out var report);
            workers.TryGetValue(line.PersonId,out var worker);
            var hrs=line.Present?line.Hours:0m;
            var regular=Math.Min(hrs,8m);var overtime=Math.Max(hrs-8m,0m);
            var rate=line.RateSnapshot??worker?.HourlyRate;
            var regularPay=decimal.Round(regular*(rate??0m),2);
            var overtimePay=decimal.Round(overtime*(rate??0m)*(report?.OvertimeMultiplier??1m),2);
            return new {workerId=line.PersonId.ToString(),line.PersonName,
                groupId=report?.GroupId.ToString(),date=report==null?"":Day(report.WorkDate),
                attendanceId=line.AttendanceId.ToString(),present=line.Present,
                regularHours=regular,overtimeHours=overtime,rate,
                missingRate=rate==null&&hrs>0,
                regularPay,overtimePay,gross=regularPay+overtimePay};
        }).ToList();
        var workersSummary=details.GroupBy(x=>new{x.workerId,x.PersonName})
            .Select(g=>new{g.Key.workerId,g.Key.PersonName,
                regularHours=g.Sum(x=>x.regularHours),overtimeHours=g.Sum(x=>x.overtimeHours),
                regularPay=g.Sum(x=>x.regularPay),overtimePay=g.Sum(x=>x.overtimePay),
                gross=g.Sum(x=>x.gross),missingRate=g.Any(x=>x.missingRate)}).ToList();
        return Ok(new{month,groupId=groupId?.ToString(),
            totalGross=details.Sum(d=>d.gross),workers=workersSummary,lines=details,
            note="Estimated gross wages. Not a payslip or proof of payment."});
    }

}
