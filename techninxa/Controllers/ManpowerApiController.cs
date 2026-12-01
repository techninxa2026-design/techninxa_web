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
    public sealed record TeamInput(Guid? Id,string Name,string? Description,List<Guid>? MemberIds);
    public sealed record GroupInput(Guid? Id,string Name,string? Description);
    public sealed record AssignmentInput(Guid GroupId,List<Guid> PersonIds,string Role,DateTime AssignedOn);
    public sealed record MessageInput(string Text);
    public sealed record ComplaintStatusInput(string Status);
    public sealed record NoticeInput(string Company,string Location,DateTime Date,
        string ReportingTime,string? Instructions,List<Guid> MemberIds);
    public sealed record WorkerInput(Guid? Id,string Name,string Username,string? Password,decimal? HourlyRate);
    public sealed record RateInput(decimal Multiplier);

    [HttpPost("teams")]
    public async Task<IActionResult> SaveTeam([FromBody] TeamInput input, CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>140||
           (input.Description??"").Length>1000)return BadRequest(new{error="Invalid team details."});
        var members=(input.MemberIds??[]).Distinct().ToList();
        if(await db.People.CountAsync(p=>members.Contains(p.Id)&&p.IsActive,ct)!=members.Count)
            return BadRequest(new{error="All team members must be active workers."});
        var team=input.Id.HasValue?await db.Teams.FindAsync([input.Id.Value],ct):null;
        if(input.Id.HasValue&&team==null)return NotFound();
        if(team==null){team=new MmTeam();db.Teams.Add(team);}
        team.Name=input.Name.Trim();team.Description=(input.Description??"").Trim();
        var previous=await db.TeamMembers.Where(m=>m.TeamId==team.Id).ToListAsync(ct);
        db.TeamMembers.RemoveRange(previous.Where(m=>!members.Contains(m.PersonId)));
        foreach(var member in members.Where(id=>previous.All(m=>m.PersonId!=id)))
            db.TeamMembers.Add(new MmTeamMember{TeamId=team.Id,PersonId=member});
        await db.SaveChangesAsync(ct);
        return Ok(new{id=team.Id.ToString(),message="Team saved."});
    }
    [HttpDelete("teams/{id:guid}")]
    public async Task<IActionResult> DeleteTeam(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var team=await db.Teams.FindAsync([id],ct);if(team==null)return NotFound();
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(m=>m.TeamId==id));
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
        if(input.Id.HasValue&&group==null)return NotFound();
        if(group==null){group=new MmGroup();db.Groups.Add(group);}
        if(group.IsArchived)return Conflict(new{error="Archived groups cannot be changed."});
        group.Name=input.Name.Trim();group.Description=(input.Description??"").Trim();
        await db.SaveChangesAsync(ct);return Ok(new{id=group.Id.ToString(),message="Group saved."});
    }
    [HttpPost("groups/{groupId:guid}/archive")]
    public async Task<IActionResult> ArchiveGroup(Guid groupId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var g=await db.Groups.FindAsync([groupId],ct);if(g==null)return NotFound();
        g.IsArchived=true;await db.SaveChangesAsync(ct);
        return Ok(new{message="Group archived; attendance evidence and payroll retained."});
    }
    [HttpPost("groups/assign")]
    public async Task<IActionResult> Assign([FromBody] AssignmentInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(input.Role is not ("supervisor" or "engineer" or "member")||
           input.AssignedOn==default)return BadRequest(new{error="Invalid role or date."});
        if(!await db.Groups.AnyAsync(g=>g.Id==input.GroupId&&!g.IsArchived,ct))return NotFound();
        var ids=(input.PersonIds??[]).Distinct().ToList();
        if(ids.Count==0)return BadRequest(new{error="Select assigned team members."});
        if(await db.People.CountAsync(p=>ids.Contains(p.Id)&&p.IsActive,ct)!=ids.Count ||
           await db.TeamMembers.Where(m=>ids.Contains(m.PersonId)).Select(m=>m.PersonId)
               .Distinct().CountAsync(ct)!=ids.Count)
            return BadRequest(new{error="Every assigned worker must belong to a team."});
        var existing=await db.Assignments.Where(a=>a.GroupId==input.GroupId&&ids.Contains(a.PersonId)).ToListAsync(ct);
        foreach(var id in ids){
            var row=existing.FirstOrDefault(a=>a.PersonId==id);
            if(row==null)db.Assignments.Add(new MmAssignment{GroupId=input.GroupId,
                PersonId=id,Role=input.Role,AssignedOn=input.AssignedOn.Date});
            else{row.Role=input.Role;row.AssignedOn=input.AssignedOn.Date;}
        }
        await db.SaveChangesAsync(ct);return Ok(new{message="Group roles saved."});
    }
    [HttpDelete("groups/{groupId:guid}/members/{personId:guid}")]
    public async Task<IActionResult> Unassign(Guid groupId,Guid personId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var row=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==personId,ct);
        if(row==null)return NotFound();
        db.Assignments.Remove(row);await db.SaveChangesAsync(ct);return NoContent();
    }
    [HttpPost("groups/{groupId:guid}/messages")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Message(Guid groupId,[FromBody] MessageInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Member(actor,groupId))return Forbid();
        if(string.IsNullOrWhiteSpace(input.Text)||input.Text.Length>3000)
            return BadRequest(new{error="Message must be 1–3000 characters."});
        var e=new MmEvent{GroupId=groupId,AuthorId=actor.Id,Kind="chat",Text=input.Text.Trim()};
        db.Events.Add(e);await db.SaveChangesAsync(ct);
        return Ok(new{id=e.Id.ToString(),createdAt=Iso(e.CreatedAtUtc)});
    }
    [HttpGet("groups/{groupId:guid}/events")]
    public async Task<IActionResult> GroupEvents(Guid groupId,DateTime? since,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Member(actor,groupId))return Forbid();
        var events=await db.Events.AsNoTracking().Where(e=>e.GroupId==groupId&&
            (since==null||e.CreatedAtUtc>since)).OrderBy(e=>e.CreatedAtUtc).Take(300)
            .ToListAsync(ct);
        return Ok(events.Select(e=>new{id=e.Id.ToString(),e.Kind,e.Text,
            groupId=e.GroupId.ToString(),authorId=e.AuthorId?.ToString()??"",
            timestamp=Iso(e.CreatedAtUtc),referenceId=e.ReferenceId?.ToString()}));
    }
    [HttpPost("groups/{groupId:guid}/complaints")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Complaint(Guid groupId,[FromBody] MessageInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Engineer(actor,groupId))return Forbid();
        if(string.IsNullOrWhiteSpace(input.Text)||input.Text.Length>3000)
            return BadRequest(new{error="Complaint must be 1–3000 characters."});
        var c=new MmComplaint{GroupId=groupId,AuthorId=actor.Id,Text=input.Text.Trim()};
        db.Complaints.Add(c);
        db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=actor.Id,Kind="complaint",
            ReferenceId=c.Id,Text=c.Text});
        await db.SaveChangesAsync(ct);return Ok(new{id=c.Id.ToString()});
    }
    [HttpPost("groups/{groupId:guid}/complaints/{id:guid}/status")]
    public async Task<IActionResult> UpdateComplaint(Guid groupId,Guid id,
        [FromBody] ComplaintStatusInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!Supervisor(actor,groupId))return Forbid();
        if(input.Status is not ("Open" or "Under Review" or "Resolved"))
            return BadRequest(new{error="Invalid complaint status."});
        var c=await db.Complaints.SingleOrDefaultAsync(x=>x.Id==id&&x.GroupId==groupId,ct);
        if(c==null)return NotFound();
        c.Status=input.Status;await db.SaveChangesAsync(ct);return Ok(new{message="Status updated."});
    }
    [HttpPost("notices")]
    public async Task<IActionResult> CreateNotice([FromBody] NoticeInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!NoticePublisher(actor))return Forbid();
        var ids=(input.MemberIds??[]).Distinct().ToList();
        if(string.IsNullOrWhiteSpace(input.Company)||input.Company.Length>160||
           string.IsNullOrWhiteSpace(input.Location)||input.Location.Length>250||
           string.IsNullOrWhiteSpace(input.ReportingTime)||input.ReportingTime.Length>20||
           (input.Instructions??"").Length>1500||input.Date==default||ids.Count==0)
            return BadRequest(new{error="Company, location, date, time and members are required."});
        if(await db.TeamMembers.Where(t=>ids.Contains(t.PersonId)).Select(t=>t.PersonId)
              .Distinct().CountAsync(ct)!=ids.Count)
            return BadRequest(new{error="Choose registered team members."});
        var n=new MmWorkNotice{AuthorId=actor.Id,AuthorName=actor.Name,
            Company=input.Company.Trim(),Location=input.Location.Trim(),WorkDate=input.Date.Date,
            ReportingTime=input.ReportingTime.Trim(),Instructions=(input.Instructions??"").Trim()};
        db.WorkNotices.Add(n);
        foreach(var id in ids)db.WorkNoticeMembers.Add(new MmWorkNoticeMember{NoticeId=n.Id,PersonId=id});
        await db.SaveChangesAsync(ct);return Ok(new{id=n.Id.ToString()});
    }
    [HttpPost("workers")]
    public async Task<IActionResult> SaveWorker([FromBody] WorkerInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var username=(input.Username??"").Trim().ToLowerInvariant();
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Trim().Length is <2 or >120||
           !UsernameRule.IsMatch(username)||input.HourlyRate is <0 or >1000000 ||
           (input.Password!=null&&input.Password.Length>0&&input.Password.Length is <8 or >128))
            return BadRequest(new{error="Invalid worker details, wage or password."});
        if(await db.People.AnyAsync(p=>p.Username==username&&p.Id!=input.Id,ct))
            return Conflict(new{error="Username already exists."});
        var person=input.Id.HasValue?await db.People.FindAsync([input.Id.Value],ct):null;
        if(input.Id.HasValue&&person==null)return NotFound();
        if(person==null){person=new MmPerson();db.People.Add(person);}
        if(string.IsNullOrEmpty(person.PasswordHash)&&string.IsNullOrEmpty(input.Password))
            return BadRequest(new{error="An initial password is required."});
        if(!string.IsNullOrEmpty(input.Password))
            person.PasswordHash=Hasher.HashPassword(person,input.Password);
        person.Name=input.Name.Trim();person.Username=username;person.HourlyRate=input.HourlyRate;
        try{await db.SaveChangesAsync(ct);}catch(DbUpdateException){return Conflict(new{error="Worker could not be saved."});}
        return Ok(new{id=person.Id.ToString()});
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
        policy.OvertimeMultiplier=input.Multiplier;
        await db.SaveChangesAsync(ct);return Ok(new{multiplier=policy.OvertimeMultiplier});
    }

}
