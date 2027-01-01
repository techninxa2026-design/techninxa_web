using System.Data;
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
    private readonly ManpowerLateAttendanceService lateAttendance;
    private readonly ManpowerSchedulingService scheduling;
    private readonly ManpowerPermanentWorkService permanentWork;
    private readonly ManpowerTeamPermanenceService teamPermanence;
    private readonly ManpowerGroupTeamService groupTeamService;
    private readonly ManpowerWorkEventService workEventService;
    private readonly ManpowerHardDeleteService hardDelete;
    private readonly ILogger<ManpowerApiController> logger;

    public ManpowerApiController(ManpowerDbContext db, ManpowerPermitReader reader,
        ManpowerInventoryService inventory, ManpowerInventoryFiles inventoryFiles,
        ManpowerNotificationService notifications,
        ManpowerLateAttendanceService lateAttendance,
        ManpowerSchedulingService scheduling,
        ManpowerPermanentWorkService permanentWork,
        ManpowerTeamPermanenceService teamPermanence,
        ManpowerGroupTeamService groupTeamService,
        ManpowerWorkEventService workEventService,
        ManpowerHardDeleteService hardDelete,
        ILogger<ManpowerApiController> logger)
    {
        this.db = db;
        this.reader = reader;
        this.inventory = inventory;
        this.inventoryFiles = inventoryFiles;
        this.notifications = notifications;
        this.lateAttendance = lateAttendance;
        this.scheduling = scheduling;
        this.permanentWork = permanentWork;
        this.teamPermanence = teamPermanence;
        this.groupTeamService = groupTeamService;
        this.workEventService = workEventService;
        this.hardDelete = hardDelete;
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
    private bool NoticePublisher(MmPerson p) => scheduling.CanPublishNotice(p.Id,p.IsManpowerAdmin);
    private bool TeamAccess(MmPerson p,Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanEnter(db,groupId,teamId,p.Id,p.IsManpowerAdmin);
    private bool TeamSupervisor(MmPerson p,Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanPublish(db,groupId,teamId,p.Id,p.IsManpowerAdmin);
    private bool TeamEngineer(MmPerson p,Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanRaiseIssue(db,groupId,teamId,p.Id,p.IsManpowerAdmin);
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
            ManpowerRoles.Normalize(request.Role);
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
        var groupTeamsAll=await db.GroupTeams.AsNoTracking().ToListAsync(ct);
        var teamMembersAll=await db.TeamMembers.AsNoTracking().ToListAsync(ct);
        var actorTeamIds=teamMembersAll.Where(t=>t.PersonId==actor.Id).Select(t=>t.TeamId).ToHashSet();
        var groupTeams=admin?groupTeamsAll:groupTeamsAll
            .Where(link=>permittedIds.Contains(link.GroupId)&&actorTeamIds.Contains(link.TeamId)).ToList();
        if(!admin)permittedIds.RemoveWhere(id=>groupTeamsAll.Any(link=>link.GroupId==id)&&
            !groupTeams.Any(link=>link.GroupId==id));
        var groupAssignments=assignments.Where(a=>permittedIds.Contains(a.GroupId)&&
            (admin||!groupTeamsAll.Any(link=>link.GroupId==a.GroupId)||
            groupTeams.Any(link=>link.GroupId==a.GroupId&&teamMembersAll.Any(member=>
                member.TeamId==link.TeamId&&member.PersonId==a.PersonId)))).ToList();
        var groups=groupsAll.Where(g=>permittedIds.Contains(g.Id)).ToList();
        var engineerGroups=assignments.Where(a=>a.PersonId==actor.Id&&a.Role=="engineer"&&permittedIds.Contains(a.GroupId))
            .Select(a=>a.GroupId).ToHashSet();
        bool VisibleTeamRecord(Guid groupId,Guid? teamId) =>
            admin || groupTeamsAll.Any(link=>link.GroupId==groupId)
                ? admin || teamId.HasValue&&groupTeams.Any(link=>
                    link.GroupId==groupId&&link.TeamId==teamId)
                : teamId is null;
        bool VisibleReport(Guid groupId,Guid? teamId) => engineerGroups.Contains(groupId)||VisibleTeamRecord(groupId,teamId);
        var teamIds=admin?(await db.Teams.AsNoTracking().Select(t=>t.Id).ToListAsync(ct)).ToHashSet():
            teamMembersAll.Where(t=>t.PersonId==actor.Id).Select(t=>t.TeamId).ToHashSet();
        var teams=await db.Teams.AsNoTracking().Where(t=>teamIds.Contains(t.Id)).ToListAsync(ct);
        var tm=teamMembersAll.Where(t=>teamIds.Contains(t.TeamId)).ToList();
        var visiblePeopleIds=admin ? null :
            tm.Select(t=>t.PersonId).Concat(groupAssignments.Select(a=>a.PersonId))
              .Append(actor.Id).ToHashSet();
        var people=await db.People.AsNoTracking().Where(p=>admin ||
            (p.DeletedAtUtc==null&&visiblePeopleIds!.Contains(p.Id))).ToListAsync(ct);
        var visibleLinks=groupTeams.Select(t=>t.Id).ToArray();
        var roster=(await ManpowerTeamWorkspaceAccess.RoomRoles(db).Where(r=>visibleLinks.Contains(r.LinkId))
            .ToListAsync(ct)).ToLookup(r=>r.LinkId);
        Dictionary<string,string> RolesFor(MmGroupTeam link) =>
            roster[link.Id].ToDictionary(r=>r.PersonId.ToString(),r=>r.Role);
        var events=(await db.Events.AsNoTracking().Where(e=>permittedIds.Contains(e.GroupId))
            .OrderByDescending(e=>e.CreatedAtUtc).Take(2500).ToListAsync(ct))
            .Where(e=>VisibleTeamRecord(e.GroupId,e.TeamId)).Take(2000).ToList();
        var complaints=(await db.Complaints.AsNoTracking().Where(c=>permittedIds.Contains(c.GroupId))
            .OrderByDescending(c=>c.CreatedAtUtc).Take(1500).ToListAsync(ct))
            .Where(c=>VisibleReport(c.GroupId,c.TeamId)).Take(1000).ToList();
        var attendance=(await db.Attendance.AsNoTracking().Where(a=>admin||permittedIds.Contains(a.GroupId))
            .OrderByDescending(a=>a.WorkDate).Take(2500).ToListAsync(ct))
            .Where(a=>ManpowerAttendanceRouting.CanRead(a,admin,actor.Id,engineerGroups.Contains(a.GroupId),VisibleTeamRecord(a.GroupId,a.TeamId))).Take(2000).ToList();
        var readableAttendance=attendance.Select(a=>a.Id).ToHashSet();
        events=events.Where(ev=>ev.Kind!="attendance"||ev.ReferenceId is Guid refId&&readableAttendance.Contains(refId)).ToList();
        var teamNotices=(await db.TeamNotices.AsNoTracking().Where(n=>permittedIds.Contains(n.GroupId))
            .OrderByDescending(n=>n.CreatedAtUtc).Take(1000).ToListAsync(ct))
            .Where(n=>VisibleTeamRecord(n.GroupId,n.TeamId)).ToList();
        var workEvents=(await db.WorkEvents.AsNoTracking()
            .Where(e=>permittedIds.Contains(e.GroupId))
            .OrderByDescending(e=>e.StartDate).Take(1300)
            .Select(e=>new MmWorkEvent {
                Id=e.Id,GroupId=e.GroupId,TeamId=e.TeamId,Title=e.Title,RowVersion=e.RowVersion,
                Description="",RequiredWorkerCount=e.RequiredWorkerCount,CompletedWorkerCount=e.CompletedWorkerCount,StartDate=e.StartDate,
                PlannedEndDate=e.PlannedEndDate,EndedAtUtc=e.EndedAtUtc,
                CreatedAtUtc=e.CreatedAtUtc,CreatedByName=e.CreatedByName,
                DocumentName=e.DocumentName
            }).ToListAsync(ct))
            .Where(e=>VisibleTeamRecord(e.GroupId,e.TeamId)||engineerGroups.Contains(e.GroupId)).Take(1000).ToList();
        await workEventService.LoadProgressAsync(workEvents.Where(e=>admin||engineerGroups.Contains(e.GroupId)),ct);
        var workEventIds=workEvents.Select(e=>e.Id).ToArray();
        var workEventMembers=await db.WorkEventMembers.AsNoTracking()
            .Where(m=>workEventIds.Contains(m.WorkEventId)).ToListAsync(ct);
        var visiblePoIds=workEvents.Where(e=>admin||engineerGroups.Contains(e.GroupId)).Select(e=>e.Id).ToHashSet();
        var poWorkerIds=workEventMembers.Where(m=>visiblePoIds.Contains(m.WorkEventId)).Select(m=>m.PersonId).Distinct().ToArray();
        var poNames=await db.People.AsNoTracking().Where(p=>poWorkerIds.Contains(p.Id)).ToDictionaryAsync(p=>p.Id,p=>p.Name,ct);
        var attIds=attendance.Select(a=>a.Id).ToHashSet();
        var lines=await db.AttendanceLines.AsNoTracking().Where(a=>attIds.Contains(a.AttendanceId)).ToListAsync(ct);
        var approvals=await db.Approvals.AsNoTracking().Where(a=>attIds.Contains(a.AttendanceId)).ToListAsync(ct);
        var reportTeams=attendance.Select(a=>a.TeamId).Concat(complaints.Select(c=>c.TeamId)).Concat(workEvents.Select(e=>(Guid?)e.TeamId)).OfType<Guid>().Distinct().ToArray();
        var reportTeamNames=await db.Teams.AsNoTracking().Where(t=>reportTeams.Contains(t.Id))
            .ToDictionaryAsync(t=>t.Id,t=>t.Name,ct);
        var complaintAuthors=complaints.Select(c=>c.AuthorId).Distinct().ToArray();
        var issueAuthorNames=await db.People.AsNoTracking().Where(p=>complaintAuthors.Contains(p.Id))
            .ToDictionaryAsync(p=>p.Id,p=>p.Name,ct);
        var notices=await db.WorkNotices.AsNoTracking()
            .Where(n=>admin||n.AuthorId==actor.Id||
                db.WorkNoticeMembers.Any(m=>m.NoticeId==n.Id&&m.PersonId==actor.Id))
            .OrderByDescending(n=>n.CreatedAtUtc).Take(1000).ToListAsync(ct);
        var noticeIds=notices.Select(n=>n.Id).ToHashSet();
        var noticeMembers=await db.WorkNoticeMembers.AsNoTracking()
            .Where(m=>noticeIds.Contains(m.NoticeId)).ToListAsync(ct);
        // Only Admin can edit team permanent flags; do not disclose another
        // Engineer's private roster through a non-admin bootstrap.
        var teamPermanent=admin
            ? await db.PermanentWorkers.AsNoTracking().Where(p=>p.ReleasedAtUtc==null&&p.TeamId!=null).ToListAsync(ct)
            : new List<MmPermanentWorker>();
        var wagePolicy=await db.Settings.AsNoTracking().Where(s=>s.Id==1)
            .Select(s=>s.OvertimeMultiplier).FirstOrDefaultAsync(ct);
        var mappedReports=attendance.Select(a=>{
            var entries=lines.Where(l=>l.AttendanceId==a.Id).ToList();
            var approvalsFor=approvals.Where(x=>x.AttendanceId==a.Id).ToList();
            return new {
                id=a.Id.ToString(),groupId=a.GroupId.ToString(),teamId=a.TeamId?.ToString(),groupName=a.GroupName,
                workplace=a.Workplace,workEventId=a.WorkEventId?.ToString(),workedUnderCompany=a.WorkedUnderCompany,reviewEngineerId=a.ReviewEngineerId?.ToString(),reviewEngineerName=a.ReviewEngineerName,date=Day(a.WorkDate),authorId=a.PublishedById?.ToString()??"",publisherName=a.PublisherName,
                teamName=a.TeamId.HasValue?reportTeamNames.GetValueOrDefault(a.TeamId.Value,"Former Team"):"Group",
                memberNames=entries.ToDictionary(l=>l.PersonId.ToString(),l=>l.PersonName),
                assignedEngineerIds=assignments.Where(x=>!ManpowerAttendanceRouting.IsCytech(a)&&x.GroupId==a.GroupId&&x.Role=="engineer"&&(a.ReviewEngineerId==null||x.PersonId==a.ReviewEngineerId))
                    .Select(x=>x.PersonId.ToString()).Distinct().ToArray(),
                createdAt=Iso(a.PublishedAtUtc),isSuperseded=a.IsSuperseded,
                present=entries.ToDictionary(l=>l.PersonId.ToString(),l=>l.Present),
                hours=entries.ToDictionary(l=>l.PersonId.ToString(),l=>(double)l.Hours),
                rateSnapshot=entries.ToDictionary(l=>l.PersonId.ToString(),l=>admin?l.RateSnapshot:null),
                otMultiplier=(double)a.OvertimeMultiplier,
                permit=new {code=a.PermitCode,imagePath=string.IsNullOrEmpty(a.PermitPhotoPath)?"":$"/api/v1/manpower/attendance/{a.Id}/permit",
                    scannedAt=Iso(a.ScannedAtUtc)},
                approvals=approvalsFor.ToDictionary(x=>x.EngineerId.ToString(),
                    x=>new{engineerId=x.EngineerId.ToString(),engineerName=x.EngineerName,
                        approvedAt=Iso(x.ApprovedAtUtc)})
            };
        }).ToList();
        return Ok(new {
            schemaVersion=1, currentUserId=actor.Id.ToString(),user=PublicPerson(actor,admin),
            lateAttendanceRequests=admin ? await lateAttendance.PendingAsync(ct) : new List<LateAttendanceItem>(),
            overtimeMultiplier=(double)(wagePolicy==0?1:wagePolicy),
            people=people.Select(p=>PublicPerson(p,admin)).ToList(),
            teams=teams.Select(t=>new{id=t.Id.ToString(),t.Name,t.Description,
                responsibleEngineerId=t.ResponsibleEngineerId?.ToString(),
                leaderId=tm.Where(x=>x.TeamId==t.Id&&x.IsTeamLeader).Select(x=>x.PersonId.ToString()).SingleOrDefault(),
                memberIds=tm.Where(x=>x.TeamId==t.Id).Select(x=>x.PersonId.ToString()).ToList(),
                permanentMemberIds=teamPermanent.Where(p=>p.TeamId==t.Id).Select(p=>p.WorkerId.ToString()).ToList(),
                permanentEngineerId=teamPermanent.Where(p=>p.TeamId==t.Id)
                    .Select(p=>p.EngineerId?.ToString()).FirstOrDefault()}),
            groups=groups.Select(g=>new{id=g.Id.ToString(),g.Name,g.Description,
                imageUrl=g.ImagePath==null?null:$"/api/v1/manpower/groups/{g.Id}/image",
                teamAssignments=groupTeams.Where(t=>t.GroupId==g.Id).Select(t=>new{
                    teamId=t.TeamId.ToString(),role=t.Role,assignedOn=Day(t.AssignedOn),memberRoles=RolesFor(t)}).ToList(),
                members=groupAssignments.Where(a=>a.GroupId==g.Id).Select(a=>
                    new{personId=a.PersonId.ToString(),a.Role,assignedOn=Day(a.AssignedOn)})}),
            events=events.Select(e=>new{id=e.Id.ToString(),groupId=e.GroupId.ToString(),
                teamId=e.TeamId?.ToString(),e.Kind,authorId=e.AuthorId?.ToString()??"",e.Text,
                timestamp=Iso(e.CreatedAtUtc),referenceId=e.ReferenceId?.ToString()}),
            attendance=mappedReports,
            complaints=complaints.Select(c=>new{id=c.Id.ToString(),groupId=c.GroupId.ToString(),
                teamId=c.TeamId?.ToString(),authorId=c.AuthorId.ToString(),
                teamName=c.TeamId.HasValue?reportTeamNames.GetValueOrDefault(c.TeamId.Value,"Former Team"):"Group",
                authorName=issueAuthorNames.GetValueOrDefault(c.AuthorId,"Former member"),c.Text,c.Status,createdAt=Iso(c.CreatedAtUtc)}),
            teamNotices=teamNotices.Select(n=>new{id=n.Id.ToString(),
                groupId=n.GroupId.ToString(),teamId=n.TeamId.ToString(),
                authorId=n.AuthorId?.ToString()??"",n.AuthorName,n.Title,n.Text,
                createdAt=Iso(n.CreatedAtUtc)}),
            workEvents=workEvents.Select(e=>ManpowerWorkEventService.Summary(e,
                workEventMembers.Where(m=>m.WorkEventId==e.Id).Select(m=>m.PersonId),admin||engineerGroups.Contains(e.GroupId),reportTeamNames.GetValueOrDefault(e.TeamId,"Team"),poNames)),
            workNotices=notices.Select(n=>new{id=n.Id.ToString(),authorId=n.AuthorId?.ToString()??"",
                groupId=n.GroupId?.ToString(),teamId=n.TeamId?.ToString(),n.Company,n.Location,date=Day(n.WorkDate),n.ReportingTime,n.Instructions,
                createdAt=Iso(n.CreatedAtUtc),
                memberIds=noticeMembers.Where(m=>m.NoticeId==n.Id).Select(m=>m.PersonId.ToString())})
        });
    }
    public sealed record TeamInput(Guid? Id,string Name,string? Description,List<Guid>? MemberIds,
        List<Guid>? PermanentMemberIds=null,Guid? PermanentEngineerId=null);
    public sealed record GroupInput(Guid? Id,string Name,string? Description);
    public sealed record AssignmentInput(Guid GroupId,List<Guid> PersonIds,string Role,DateTime AssignedOn);
    public sealed record MessageInput(string Text,Guid? TeamId=null);
    public sealed record ComplaintStatusInput(string Status,Guid? TeamId=null);
    public sealed record NoticeInput(string Company,string Location,DateTime Date,
        string ReportingTime,string? Instructions,List<Guid> MemberIds,Guid? TeamId=null,
        List<Guid>? PermanentMemberIds=null,Guid? GroupId=null);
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
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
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
        try {
            await teamPermanence.SyncAsync(team,members,input.PermanentMemberIds,
                input.PermanentEngineerId,actor.Id,ct);
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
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
        await groupTeamService.RefreshTeamAsync(team.Id,actor.Id,actor.Name,ct);
        await tx.CommitAsync(ct);
        return Ok(new{id=team.Id.ToString(),message="Team saved with permanent members."});
    }
    [HttpDelete("teams/{id:guid}")]
    public async Task<IActionResult> DeleteTeam(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var team=await db.Teams.FindAsync([id],ct);if(team==null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await teamPermanence.ReleaseForDeletedTeamAsync(id,actor.Id,ct);
        await hardDelete.DeleteTeamWorkspacesAsync(id,ct);
        await groupTeamService.RemoveDeletedTeamAsync(id,actor.Id,actor.Name,ct);
        var members=await db.TeamMembers.Where(m=>m.TeamId==id).Select(m=>m.PersonId).Distinct().ToListAsync(ct);
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(m=>m.TeamId==id));
        var recipients=members.Where(personId=>personId!=actor.Id)
            .Concat(await notifications.GetActiveAdminIdsAsync(actor.Id,ct)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("Team removed",
            $"The {team.Name} team was removed by {actor.Name}. Contact an administrator if this changes your work access.",
            "operations","important",actor.Id,actor.Name,recipients,ct:ct);
        db.Teams.Remove(team);await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);return NoContent();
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
        var created=group==null;
        if(group==null){group=new MmGroup();db.Groups.Add(group);}
        if(group.IsArchived)return Conflict(new{error="Archived groups cannot be changed."});
        group.Name=input.Name.Trim();group.Description=(input.Description??"").Trim();
        if(created)
            await notifications.EnqueueForAdminsAsync("New group workspace",
                $"{actor.Name} created the {group.Name} group workspace.","operations","normal",
                actor.Id,actor.Name,ct:ct);
        await db.SaveChangesAsync(ct);return Ok(new{id=group.Id.ToString(),message="Group saved."});
    }
    [HttpPost("groups/{groupId:guid}/archive")]
    public async Task<IActionResult> ArchiveGroup(Guid groupId,CancellationToken ct) {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        return StatusCode(410,new{error="Archiving is disabled. Use the confirmed permanent Group deletion endpoint."});
    }

    [HttpPost("groups/assign")]
    public async Task<IActionResult> Assign([FromBody] AssignmentInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(input.Role is not ("supervisor" or "engineer" or "member")||
           input.AssignedOn==default)return BadRequest(new{error="Invalid role or date."});
        var group=await db.Groups.SingleOrDefaultAsync(g=>g.Id==input.GroupId&&!g.IsArchived,ct);
        if(group is null)return NotFound();
        if(await db.GroupTeams.AnyAsync(t=>t.GroupId==input.GroupId,ct))
            return Conflict(new{error="Use Group Teams to update this group's membership."});
        var ids=(input.PersonIds??[]).Distinct().ToList();
        if(ids.Count==0)return BadRequest(new{error="Select assigned team members."});
        if(await db.People.CountAsync(p=>ids.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null,ct)!=ids.Count ||
           await db.TeamMembers.Where(m=>ids.Contains(m.PersonId)).Select(m=>m.PersonId)
               .Distinct().CountAsync(ct)!=ids.Count)
            return BadRequest(new{error="Every assigned worker must belong to a team."});
        var existing=await db.Assignments.Where(a=>a.GroupId==input.GroupId&&ids.Contains(a.PersonId)).ToListAsync(ct);
        var changedIds=new List<Guid>();
        foreach(var id in ids){
            var row=existing.FirstOrDefault(a=>a.PersonId==id);
            if(row==null)db.Assignments.Add(new MmAssignment{GroupId=input.GroupId,
                PersonId=id,Role=input.Role,AssignedOn=input.AssignedOn.Date});
            else if(row.Role!=input.Role||row.AssignedOn.Date!=input.AssignedOn.Date){
                row.Role=input.Role;row.AssignedOn=input.AssignedOn.Date;
            } else continue;
            if(id!=actor.Id)changedIds.Add(id);
        }
        if(changedIds.Count>0)
            await notifications.EnqueueSystemEventAsync("Group access updated",
                $"Your access to {group.Name} is now {ManpowerRoles.Label(input.Role)}. Open the workspace to see your available tasks.",
                "operations","important",actor.Id,actor.Name,changedIds,input.GroupId,ct);
        if(changedIds.Count>0)
            await notifications.EnqueueForAdminsAsync("Group roles updated",
                $"{actor.Name} assigned or updated {changedIds.Count} worker(s) in {group.Name} as {ManpowerRoles.Label(input.Role)}.",
                "operations","normal",actor.Id,actor.Name,input.GroupId,ct);
        await db.SaveChangesAsync(ct);return Ok(new{message="Group roles saved."});
    }
    public sealed record GroupAssignmentRow(Guid PersonId,string Role,DateTime AssignedOn);
    public sealed record GroupAssignmentsInput(List<GroupAssignmentRow> Members);

    // Atomic group-role replacement: Android's multi-role editor must not persist a
    // half-updated group if mobile network connectivity drops during submission.
    [HttpPut("groups/{groupId:guid}/assignments")]
    public async Task<IActionResult> ReplaceAssignments(Guid groupId,
        [FromBody] GroupAssignmentsInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var group=await db.Groups.SingleOrDefaultAsync(g=>g.Id==groupId&&!g.IsArchived,ct);
        if(group is null)return NotFound();
        if(await db.GroupTeams.AnyAsync(t=>t.GroupId==groupId,ct))
            return Conflict(new{error="Use Group Teams to update this group's membership."});
        var rows=input.Members??[];
        if(rows.Count>500||rows.Select(m=>m.PersonId).Distinct().Count()!=rows.Count ||
           rows.Any(m=>m.Role is not ("supervisor" or "engineer" or "member")||
               m.PersonId==Guid.Empty||m.AssignedOn==default))
            return BadRequest(new{error="Invalid or duplicate role assignment."});
        var ids=rows.Select(m=>m.PersonId).ToHashSet();
        if(await db.People.CountAsync(p=>ids.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null,ct)!=ids.Count||
           await db.TeamMembers.Where(t=>ids.Contains(t.PersonId)).Select(t=>t.PersonId)
               .Distinct().CountAsync(ct)!=ids.Count)
            return BadRequest(new{error="Every assigned member must belong to a team and remain active."});
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var current=await db.Assignments.Where(a=>a.GroupId==groupId).ToListAsync(ct);
        var removedIds=current.Where(a=>!ids.Contains(a.PersonId)).Select(a=>a.PersonId).Distinct().ToArray();
        var changedRows=rows.Where(row=>{
            var old=current.FirstOrDefault(a=>a.PersonId==row.PersonId);
            return old==null||old.Role!=row.Role||old.AssignedOn.Date!=row.AssignedOn.Date;
        }).ToList();
        foreach(var obsolete in current.Where(a=>!ids.Contains(a.PersonId)))
            db.Assignments.Remove(obsolete);
        foreach(var row in rows){
            var existing=current.FirstOrDefault(a=>a.PersonId==row.PersonId);
            if(existing==null)db.Assignments.Add(new MmAssignment{
                GroupId=groupId,PersonId=row.PersonId,Role=row.Role,AssignedOn=row.AssignedOn.Date});
            else{existing.Role=row.Role;existing.AssignedOn=row.AssignedOn.Date;}
        }
        foreach(var roleGroup in changedRows.Where(row=>row.PersonId!=actor.Id).GroupBy(row=>row.Role))
            await notifications.EnqueueSystemEventAsync("Group access updated",
                $"Your access to {group.Name} is now {ManpowerRoles.Label(roleGroup.Key)}. Open the workspace to see your available tasks.",
                "operations","important",actor.Id,actor.Name,roleGroup.Select(row=>row.PersonId),groupId,ct);
        var removedRecipients=removedIds.Where(id=>id!=actor.Id).ToArray();
        if(removedRecipients.Length>0)
            await notifications.EnqueueSystemEventAsync("Group access removed",
                $"Your assignment to {group.Name} has ended. Contact an administrator if you think this is incorrect.",
                "operations","important",actor.Id,actor.Name,removedRecipients,groupId,ct);
        if(removedRecipients.Length>0||changedRows.Count>0)
            await notifications.EnqueueForAdminsAsync("Group assignments updated",
                $"{actor.Name} updated roles for {changedRows.Count} worker(s) and removed {removedRecipients.Length} assignment(s) in {group.Name}.",
                "operations","normal",actor.Id,actor.Name,groupId,ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new{message="Assignments saved.",memberCount=rows.Count});
    }

    [HttpDelete("groups/{groupId:guid}/members/{personId:guid}")]
    public async Task<IActionResult> Unassign(Guid groupId,Guid personId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(await db.GroupTeams.AnyAsync(t=>t.GroupId==groupId,ct))
            return Conflict(new{error="Remove the linked team instead of an individual worker."});
        var row=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==personId,ct);
        if(row==null)return NotFound();
        var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync(ct)??"the group";
        db.Assignments.Remove(row);
        if(personId!=actor.Id)
            await notifications.EnqueueSystemEventAsync("Group access removed",
                $"Your assignment to {groupName} has ended. Contact an administrator if you think this is incorrect.",
                "operations","important",actor.Id,actor.Name,[personId],groupId,ct);
        await notifications.EnqueueForAdminsAsync("Group access removed",
            $"{actor.Name} removed a worker from {groupName}.","operations","normal",
            actor.Id,actor.Name,groupId,ct);
        await db.SaveChangesAsync(ct);return NoContent();
    }
    [HttpPost("groups/{groupId:guid}/messages")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Message(Guid groupId,[FromBody] MessageInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamAccess(actor,groupId,input.TeamId))return Forbid();
        if(string.IsNullOrWhiteSpace(input.Text)||input.Text.Length>3000)
            return BadRequest(new{error="Message must be 1–3000 characters."});
        var e=new MmEvent{GroupId=groupId,TeamId=input.TeamId,AuthorId=actor.Id,Kind="chat",Text=input.Text.Trim()};
        db.Events.Add(e);await db.SaveChangesAsync(ct);
        return Ok(new{id=e.Id.ToString(),createdAt=Iso(e.CreatedAtUtc)});
    }
    [HttpGet("groups/{groupId:guid}/events")]
    public async Task<IActionResult> GroupEvents(Guid groupId,DateTime? since,Guid? teamId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamAccess(actor,groupId,teamId))return Forbid();
        var events=await db.Events.AsNoTracking().Where(e=>e.GroupId==groupId&&e.TeamId==teamId&&
            (since==null||e.CreatedAtUtc>since)).OrderBy(e=>e.CreatedAtUtc).Take(300)
            .ToListAsync(ct);
        var reportIds=events.Where(e=>e.Kind=="attendance"&&e.ReferenceId.HasValue).Select(e=>e.ReferenceId!.Value).ToArray();
        var permittedReports=(await db.Attendance.AsNoTracking().Where(a=>reportIds.Contains(a.Id)).ToListAsync(ct))
            .Where(a=>ManpowerAttendanceRouting.CanRead(a,actor.IsManpowerAdmin,actor.Id,Engineer(actor,groupId),TeamAccess(actor,groupId,teamId))).Select(a=>a.Id).ToHashSet();
        events=events.Where(e=>e.Kind!="attendance"||e.ReferenceId is Guid reportId&&permittedReports.Contains(reportId)).ToList();
        return Ok(events.Select(e=>new{id=e.Id.ToString(),e.Kind,e.Text,
            groupId=e.GroupId.ToString(),teamId=e.TeamId?.ToString(),authorId=e.AuthorId?.ToString()??"",
            timestamp=Iso(e.CreatedAtUtc),referenceId=e.ReferenceId?.ToString()}));
    }
    [HttpPost("groups/{groupId:guid}/complaints")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Complaint(Guid groupId,[FromBody] MessageInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamEngineer(actor,groupId,input.TeamId))return Forbid();
        if(string.IsNullOrWhiteSpace(input.Text)||input.Text.Length>3000)
            return BadRequest(new{error="Complaint must be 1–3000 characters."});
        var c=new MmComplaint{GroupId=groupId,TeamId=input.TeamId,AuthorId=actor.Id,Text=input.Text.Trim()};
        db.Complaints.Add(c);
        db.Events.Add(new MmEvent{GroupId=groupId,TeamId=input.TeamId,AuthorId=actor.Id,Kind="complaint",
            ReferenceId=c.Id,Text=c.Text});
        var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync(ct)??"a group";
        var supervisors=ManpowerTeamWorkspaceAccess.MemberIdsForRole(db,groupId,input.TeamId,"supervisor",actor.Id);
        var admins=await notifications.GetActiveAdminIdsAsync(actor.Id,ct);
        var summary=c.Text.Length>220?c.Text[..220]+"…":c.Text;
        await notifications.EnqueueSystemEventAsync("New issue reported",
            $"{actor.Name} reported an issue in {groupName}: {summary}","safety","important",
            actor.Id,actor.Name,supervisors.Concat(admins),groupId,ct,input.TeamId);
        var groupEngineers=await db.Assignments.AsNoTracking().Where(a=>a.GroupId==groupId&&a.Role=="engineer"&&a.PersonId!=actor.Id)
            .Select(a=>a.PersonId).Distinct().ToArrayAsync(ct);
        await notifications.EnqueueSystemEventAsync("Group issue report","An issue report is available in your assigned group.",
            "safety","important",actor.Id,actor.Name,groupEngineers,groupId,ct);
        await db.SaveChangesAsync(ct);return Ok(new{id=c.Id.ToString()});
    }
    [HttpPost("groups/{groupId:guid}/complaints/{id:guid}/status")]
    public async Task<IActionResult> UpdateComplaint(Guid groupId,Guid id,
        [FromBody] ComplaintStatusInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamSupervisor(actor,groupId,input.TeamId))return Forbid();
        if(input.Status is not ("Open" or "Under Review" or "Resolved"))
            return BadRequest(new{error="Invalid complaint status."});
        var c=await db.Complaints.SingleOrDefaultAsync(x=>x.Id==id&&x.GroupId==groupId&&x.TeamId==input.TeamId,ct);
        if(c==null)return NotFound();
        var priorStatus=c.Status;
        c.Status=input.Status;
        if(!string.Equals(priorStatus,input.Status,StringComparison.OrdinalIgnoreCase)&&c.AuthorId!=actor.Id){
            var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync(ct)??"your group";
            await notifications.EnqueueSystemEventAsync("Issue status updated",
                $"Your issue in {groupName} is now {input.Status}.","operations",
                input.Status=="Resolved"?"important":"normal",actor.Id,actor.Name,[c.AuthorId],groupId,ct,input.TeamId);
        }
        await db.SaveChangesAsync(ct);return Ok(new{message="Status updated."});
    }
    [HttpPost("notices")]
    public async Task<IActionResult> CreateNotice([FromBody] NoticeInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!NoticePublisher(actor))return Forbid();
        if(input.GroupId is Guid noticeGroup &&
            (input.TeamId is not Guid team || !TeamSupervisor(actor,noticeGroup,team)))
            return Forbid();
        var ids=(input.MemberIds??[]).Distinct().ToList();
        if(input.GroupId is Guid g && input.TeamId is Guid t &&
           ids.Except(ManpowerTeamWorkspaceAccess.MemberIds(db,g,t)).Any())
            return BadRequest(new{error="A group notice can only assign members of its selected Team."});
        if(string.IsNullOrWhiteSpace(input.Company)||input.Company.Length>160||
           string.IsNullOrWhiteSpace(input.Location)||input.Location.Length>250||
           string.IsNullOrWhiteSpace(input.ReportingTime)||input.ReportingTime.Length>20||
           (input.Instructions??"").Length>1500||input.Date==default||ids.Count==0)
            return BadRequest(new{error="Company, location, date, time and members are required."});
        if(await db.TeamMembers.Where(t=>ids.Contains(t.PersonId)).Select(t=>t.PersonId)
              .Distinct().CountAsync(ct)!=ids.Count||
           await db.People.CountAsync(p=>ids.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null,ct)!=ids.Count)
            return BadRequest(new{error="Choose active workers who already belong to a team."});
        try {
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await scheduling.CheckNoticeAsync(actor.Id,actor.IsManpowerAdmin,input.TeamId,input.Date,ids,
            input.Company,input.Location,ct);
        await permanentWork.ApplyNoticePermissionsAsync(actor.Id,actor.IsManpowerAdmin,input.TeamId,
            input.Date,ids,(input.PermanentMemberIds??[]).Distinct().ToList(),
            input.Company,input.Location,ct);
        var n=new MmWorkNotice{AuthorId=actor.Id,AuthorName=actor.Name,TeamId=input.TeamId,
            GroupId=input.GroupId,Company=input.Company.Trim(),Location=input.Location.Trim(),WorkDate=input.Date.Date,
            ReportingTime=input.ReportingTime.Trim(),Instructions=(input.Instructions??"").Trim()};
        db.WorkNotices.Add(n);
        foreach(var id in ids)db.WorkNoticeMembers.Add(new MmWorkNoticeMember{NoticeId=n.Id,PersonId=id});
        var recipients=ids.Where(id=>id!=actor.Id)
            .Concat(await notifications.GetActiveAdminIdsAsync(actor.Id,ct)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("New work notice",
            $"{n.Company} assigned you to {n.Location} on {n.WorkDate:dd MMM yyyy} at {n.ReportingTime}. Open Public notices for the instructions.",
            "operations","important",actor.Id,actor.Name,recipients,groupId:input.GroupId,ct:ct,teamId:input.TeamId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Ok(new{id=n.Id.ToString()});
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }
    [HttpPost("workers")]
    public async Task<IActionResult> SaveWorker([FromBody] WorkerInput input,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var username=(input.Username??"").Trim().ToLowerInvariant();
        var requestedRole=input.RequestedRole==null?null:ManpowerRoles.Normalize(input.RequestedRole);
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Trim().Length is <2 or >120||
           !ManpowerUsername.IsValid(username)||input.HourlyRate is <0 or >1000000 ||
           requestedRole!=null&&!ManpowerRoles.IsWorkerRole(requestedRole)||
           (input.Password!=null&&input.Password.Length>0&&input.Password.Length is <8 or >128))
            return BadRequest(new{error="Invalid worker details, wage or password."});
        if(await db.People.AnyAsync(p=>p.Username==username&&p.Id!=input.Id,ct))
            return Conflict(new{error="Username already exists."});
        var person=input.Id.HasValue?await db.People.FindAsync([input.Id.Value],ct):null;
        if(input.Id.HasValue&&(person==null||person.DeletedAtUtc!=null))return NotFound();
        var created=person==null;
        var previousName=person?.Name;
        var previousUsername=person?.Username;
        var previousRole=person?.RequestedRole;
        var previousRate=person?.HourlyRate;
        var passwordChanged=!string.IsNullOrEmpty(input.Password);
        if(person==null){person=new MmPerson();db.People.Add(person);}
        if(string.IsNullOrEmpty(person.PasswordHash)&&string.IsNullOrEmpty(input.Password))
            return BadRequest(new{error="An initial password is required."});
        if(!string.IsNullOrEmpty(input.Password)){
            person.PasswordHash=Hasher.HashPassword(person,input.Password);
            var activeSessions=await db.ApiSessions.Where(x=>x.PersonId==person.Id&&x.RevokedAtUtc==null)
                .ToListAsync(ct);
            foreach(var session in activeSessions)session.RevokedAtUtc=DateTime.UtcNow;
        }
        person.Name=input.Name.Trim();person.Username=username;person.HourlyRate=input.HourlyRate;
        if(requestedRole!=null)person.RequestedRole=requestedRole;
        try{await db.SaveChangesAsync(ct);}catch(DbUpdateException){return Conflict(new{error="Worker could not be saved."});}
        if(!created&&previousRole!=person.RequestedRole)
            await groupTeamService.RefreshProfileAsync(person.Id,actor.Id,actor.Name,ct);
        var profileChanged=previousName!=person.Name||previousUsername!=person.Username;
        var accountChanged=created||profileChanged||previousRole!=person.RequestedRole||previousRate!=person.HourlyRate||passwordChanged;
        if(person.Id!=actor.Id && accountChanged) {
            var details=new List<string>();
            if(profileChanged)details.Add("your profile details");
            if(previousRole!=person.RequestedRole)details.Add("your requested role");
            if(previousRate!=person.HourlyRate)details.Add("your hourly rate");
            if(passwordChanged)details.Add("your sign-in credentials");
            var message=created
                ? "Your Manpower account was created. An administrator must assign your team and group permissions before you can access workspaces."
                : $"An administrator updated {string.Join(" and ",details)}. Review your profile and contact an administrator if you need help signing in.";
            await notifications.PublishSystemEventAsync(created?"Manpower account created":"Account details updated",
                message,"operations",created?"important":"normal",actor.Id,actor.Name,[person.Id],ct:ct);
        }
        if(created)
            await notifications.PublishToAdminsAsync("Worker account created",
                $"{actor.Name} created a Manpower account for {person.Name}. Team and group access can be assigned from Users & roles.",
                "operations","normal",actor.Id,actor.Name,ct:ct);
        else if(accountChanged)
            await notifications.PublishToAdminsAsync("Worker account updated",
                $"{actor.Name} updated account access or payroll details for {person.Name}.","operations","normal",
                actor.Id,actor.Name,ct:ct);
        return Ok(new{id=person.Id.ToString()});
    }
    public sealed record UserManageInput(string Name,string Username,string RequestedRole,
        bool Active,decimal? HourlyRate,string? Password);
    public sealed record UserAssignInput(Guid TeamId,Guid GroupId,string Role);

    [HttpGet("users")]
    public async Task<IActionResult> Users(CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        // Admins can see legacy removed rows so they can permanently delete
        // them and release the unique username.
        var people=await db.People.AsNoTracking().OrderBy(p=>p.Name).ToListAsync(ct);
        var groups=await db.Groups.AsNoTracking().Where(g=>!g.IsArchived).ToListAsync(ct);
        var assignments=await db.Assignments.AsNoTracking().ToListAsync(ct);
        return Ok(new {
            users=people.Select(p=>new {
                id=p.Id.ToString(),p.Name,p.Username,p.RequestedRole,p.IsActive,
                p.IsManpowerAdmin,p.HourlyRate,isDeleted=p.DeletedAtUtc!=null,
                assignments=assignments.Where(a=>a.PersonId==p.Id&&
                    groups.Any(g=>g.Id==a.GroupId)).Select(a=>
                    new{groupId=a.GroupId.ToString(),group=groups.First(g=>g.Id==a.GroupId).Name,a.Role})
            }),
            note="Requested roles do not grant permissions until an administrator assigns a group role."
        });
    }

    public sealed record WorkerRateUpdateInput(decimal? HourlyRate);

    /// <summary>Admin-only rate directory for the mobile client.</summary>
    [HttpGet("admin/worker-rates")]
    public async Task<IActionResult> WorkerRates(CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();

        var people=await db.People.AsNoTracking()
            .Where(person=>!person.IsManpowerAdmin&&person.DeletedAtUtc==null&&
                !db.Assignments.Any(a=>a.PersonId==person.Id&&a.Role=="engineer"&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived))&&
                (person.RequestedRole==ManpowerRoles.Member||person.RequestedRole==ManpowerRoles.Supervisor))
            .OrderBy(person=>person.Name).ToListAsync(ct);
        var ids=people.Select(person=>person.Id).ToArray();

        var noticeRows=await (from member in db.WorkNoticeMembers.AsNoTracking()
            join notice in db.WorkNotices.AsNoTracking() on member.NoticeId equals notice.Id
            where ids.Contains(member.PersonId)&&notice.Company!=""
            orderby notice.CreatedAtUtc descending,notice.WorkDate descending
            select new {member.PersonId,notice.Company,notice.Location,notice.CreatedAtUtc,notice.WorkDate})
            .ToListAsync(ct);
        var workplaceByPerson=new Dictionary<Guid,string>();
        foreach(var notice in noticeRows)
            if(!workplaceByPerson.ContainsKey(notice.PersonId))
                workplaceByPerson[notice.PersonId]=string.IsNullOrWhiteSpace(notice.Location)
                    ?notice.Company:$"{notice.Company} · {notice.Location}";
        var peopleWithNoticeCompany=workplaceByPerson.Keys.ToHashSet();

        var groupRows=await (from assignment in db.Assignments.AsNoTracking()
            join groupRow in db.Groups.AsNoTracking() on assignment.GroupId equals groupRow.Id
            where ids.Contains(assignment.PersonId)&&!groupRow.IsArchived
            orderby groupRow.Name
            select new {assignment.PersonId,groupRow.Name}).ToListAsync(ct);
        foreach(var row in groupRows.Where(row=>!peopleWithNoticeCompany.Contains(row.PersonId))) {
            if(!workplaceByPerson.TryGetValue(row.PersonId,out var current))
                workplaceByPerson[row.PersonId]=row.Name;
            else if(!current.Split(", ",StringSplitOptions.RemoveEmptyEntries).Contains(row.Name,StringComparer.OrdinalIgnoreCase))
                workplaceByPerson[row.PersonId]=$"{current}, {row.Name}";
        }

        var teamRows=await (from member in db.TeamMembers.AsNoTracking()
            join team in db.Teams.AsNoTracking() on member.TeamId equals team.Id
            where ids.Contains(member.PersonId)
            orderby team.Name
            select new {member.PersonId,team.Name}).ToListAsync(ct);
        var peopleWithGroups=groupRows.Select(row=>row.PersonId).ToHashSet();
        foreach(var row in teamRows.Where(row=>!peopleWithNoticeCompany.Contains(row.PersonId)&&
            !peopleWithGroups.Contains(row.PersonId))) {
            if(!workplaceByPerson.TryGetValue(row.PersonId,out var current))
                workplaceByPerson[row.PersonId]=row.Name;
            else if(!current.Split(", ",StringSplitOptions.RemoveEmptyEntries).Contains(row.Name,StringComparer.OrdinalIgnoreCase))
                workplaceByPerson[row.PersonId]=$"{current}, {row.Name}";
        }

        return Ok(new {
            workers=people.Select(person=>new {
                id=person.Id.ToString(),person.Name,person.Username,
                role=person.RequestedRole,hourlyRate=person.HourlyRate,
                person.IsActive,company=workplaceByPerson.GetValueOrDefault(person.Id,"Not assigned yet")
            }),
            rateUnit="BDT/hour",
            effectivePolicy="Rate changes apply to future attendance. Existing attendance keeps its saved rate snapshot."
        });
    }

    /// <summary>Updates only a paid worker's hourly rate; all profile and access fields are untouched.</summary>
    [HttpPut("admin/worker-rates/{id:guid}")]
    public async Task<IActionResult> UpdateWorkerRate(Guid id,[FromBody] WorkerRateUpdateInput input,
        CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(input.HourlyRate is null or <0 or >1000000||
            decimal.Round(input.HourlyRate.Value,2)!=input.HourlyRate.Value)
            return BadRequest(new {error="Hourly rate must be between 0 and 1,000,000 BDT, using up to two decimal places."});

        var person=await db.People.SingleOrDefaultAsync(candidate=>candidate.Id==id&&
            !candidate.IsManpowerAdmin&&candidate.DeletedAtUtc==null&&
            !db.Assignments.Any(a=>a.PersonId==candidate.Id&&a.Role=="engineer"&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived))&&
                (candidate.RequestedRole==ManpowerRoles.Member||candidate.RequestedRole==ManpowerRoles.Supervisor),ct);
        if(person==null)return NotFound(new {error="Paid worker not found."});
        var rate=input.HourlyRate.Value;
        if(person.HourlyRate==rate)
            return Ok(new {id=person.Id.ToString(),hourlyRate=person.HourlyRate,changed=false,
                message="The hourly rate is already up to date."});

        person.HourlyRate=rate;
        await db.SaveChangesAsync(ct);
        var rateText=rate.ToString("N2",CultureInfo.InvariantCulture);
        await notifications.PublishSystemEventAsync("Hourly rate updated",
            $"Your hourly rate was updated to BDT {rateText} per hour. The new rate applies to future attendance records.",
            "operations","normal",actor.Id,actor.Name,[person.Id],ct:ct);
        await notifications.PublishToAdminsAsync("Worker rate updated",
            $"{actor.Name} updated the hourly rate for {person.Name} to BDT {rateText}.",
            "operations","normal",actor.Id,actor.Name,ct:ct);
        return Ok(new {id=person.Id.ToString(),hourlyRate=person.HourlyRate,changed=true,
            message="Rate updated. Existing attendance rate snapshots remain unchanged."});
    }

    [HttpPost("users/{id:guid}/manage")]
    public async Task<IActionResult> ManageUser(Guid id,[FromBody] UserManageInput input,CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var person=await db.People.FindAsync([id],ct);
        if(person==null||person.DeletedAtUtc!=null)return NotFound();
        // Another global administrator cannot be disabled or have credentials reset via mobile API.
        if(person.IsManpowerAdmin&&person.Id!=actor.Id)
            return StatusCode(403,new{error="Another administrator's account is protected."});
        input=input with {RequestedRole=ManpowerRoles.Normalize(input.RequestedRole)};
        var username=ManpowerUsername.Normalize(input.Username);
        var name=(input.Name??"").Trim();
        if(name.Length is <2 or >120||!ManpowerUsername.IsValid(username)||
            !ManpowerRoles.IsWorkerRole(input.RequestedRole)||
            input.HourlyRate is <0 or >1000000||
            (input.Password is {Length:>0}&&input.Password.Length is <8 or >128))
            return BadRequest(new{error="Invalid user details, worker role, wage or password."});
        if(!input.Active&&person.Id==actor.Id)
            return BadRequest(new{error="You cannot deactivate your own admin account."});
        if(await db.People.AnyAsync(p=>p.Username==username&&p.Id!=id,ct))
            return Conflict(new{error="Username already exists."});
        var previousRequestedRole=person.RequestedRole;
        var previousName=person.Name;
        var previousUsername=person.Username;
        var previousHourlyRate=person.HourlyRate;
        var wasActive=person.IsActive;
        var passwordChanged=!string.IsNullOrEmpty(input.Password);
        if(!input.Active || !string.IsNullOrEmpty(input.Password)){
            var sessions=await db.ApiSessions.Where(s=>s.PersonId==id&&s.RevokedAtUtc==null).ToListAsync(ct);
            foreach(var session in sessions)session.RevokedAtUtc=DateTime.UtcNow;
        }
        person.Name=name;
        person.Username=username;
        person.RequestedRole=input.RequestedRole;
        person.HourlyRate=input.HourlyRate;
        person.IsActive=input.Active;
        if(!string.IsNullOrEmpty(input.Password))
            person.PasswordHash=Hasher.HashPassword(person,input.Password);
        await db.SaveChangesAsync(ct);
        if(wasActive!=person.IsActive||previousRequestedRole!=person.RequestedRole)
            await groupTeamService.RefreshProfileAsync(person.Id,actor.Id,actor.Name,ct);
        var accountChanges=new List<string>();
        if(!wasActive&&person.IsActive)accountChanges.Add("restored your account access");
        if(previousName!=person.Name||previousUsername!=person.Username)accountChanges.Add("updated your profile or login details");
        if(!string.Equals(previousRequestedRole,person.RequestedRole,StringComparison.OrdinalIgnoreCase))
            accountChanges.Add($"updated your requested {ManpowerRoles.Label(person.RequestedRole)} role");
        if(previousHourlyRate!=person.HourlyRate)accountChanges.Add("updated your hourly rate");
        if(passwordChanged)accountChanges.Add("reset your sign-in credentials");
        if(person.Id!=actor.Id&&person.IsActive&&accountChanges.Count>0)
            await notifications.PublishSystemEventAsync("Account details updated",
                $"An administrator {string.Join(" and ",accountChanges)}. Group permissions still depend on your team assignment.",
                "operations","normal",actor.Id,actor.Name,[person.Id],ct:ct);
        if(wasActive&&!person.IsActive)
            await notifications.PublishToAdminsAsync("Worker account deactivated",
                $"{person.Name}'s account was deactivated by {actor.Name}.","operations","important",
                actor.Id,actor.Name,ct:ct);
        else if(accountChanges.Count>0)
            await notifications.PublishToAdminsAsync("Worker account updated",
                $"{actor.Name} {string.Join(" and ",accountChanges)} for {person.Name}.","operations","normal",
                actor.Id,actor.Name,ct:ct);
        return Ok(new{user=PublicPerson(person,true)});
    }

    // Permanently delete the account and revoke all bearer sessions.
    [HttpDelete("users/{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id,CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var worker=await db.People.FindAsync([id],ct);
        if(worker==null)return NotFound();
        if(worker.IsManpowerAdmin||worker.Id==actor.Id)
            return StatusCode(403,new{error="Administrator accounts cannot be permanently deleted."});
        var deletedName=worker.Name;
        await ManpowerUserDeletion.DeleteAsync(db,worker,ct);
        await notifications.PublishToAdminsAsync("Worker account permanently deleted",
            $"{actor.Name} permanently deleted {deletedName}'s account and sign-in access.","operations","important",
            actor.Id,actor.Name,ct:ct);
        return Ok(new{id=id.ToString(),deleted=true,archived=false,
            message="User account permanently deleted. Historical payroll and attendance are retained."});
    }

    [HttpPost("users/{id:guid}/assign")]
    public async Task<IActionResult> AssignUser(Guid id,[FromBody] UserAssignInput input,CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        input=input with {Role=ManpowerRoles.Normalize(input.Role)};
        if(!ManpowerRoles.IsWorkerRole(input.Role))
            return BadRequest(new{error="Invalid group role."});
        if(!await db.People.AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null,ct)||
           !await db.Teams.AnyAsync(t=>t.Id==input.TeamId,ct)||
           !await db.Groups.AnyAsync(g=>g.Id==input.GroupId&&!g.IsArchived,ct))
            return BadRequest(new{error="Choose an active user, valid team and group."});
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var team=await db.Teams.FindAsync([input.TeamId],ct);
        var group=await db.Groups.FindAsync([input.GroupId],ct);
        var workerName=await db.People.Where(p=>p.Id==id).Select(p=>p.Name).FirstOrDefaultAsync(ct)??"A worker";
        bool accessChanged;
        try {
            accessChanged=await groupTeamService.AssignUserAsync(id,input.TeamId,input.GroupId,input.Role,actor.Id,actor.Name,ct);
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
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

    public sealed record AttendanceMemberInput(Guid PersonId,bool? Present,decimal? Hours,decimal? RegularHours=null,decimal? OvertimeHours=null);
    [HttpPost("attendance/scan")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> ScanPermit([FromForm] Guid groupId,
        [FromForm] Guid? teamId,[FromForm] IFormFile? permit,[FromForm] Guid? workEventId,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamSupervisor(actor,groupId,teamId))return Forbid();
        if(permit==null)return BadRequest(new{error="A Work Permit image is required."});
        ManpowerPermitReader.Scan? scan=null;
        try{
            scan=await reader.ReadAndStoreAsync(permit,ct);
            return Ok(new{code=scan.Code,valid=true,
                instructions="Verify the five printed digits before publishing."});
        }catch(InvalidOperationException e){return BadRequest(new{error=e.Message});}
        finally{if(scan!=null)reader.Remove(scan.PrivateFileName);}
    }
    [HttpGet("attendance/reports")]
    public async Task<IActionResult> AttendanceReports(DateTime? fromDate,DateTime? toDate,
        Guid? groupId,Guid? teamId,string? q,string? format,CancellationToken ct)
    {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!ModelState.IsValid||fromDate is not DateTime start||toDate?.Date<start.Date)
            return BadRequest(new{error="Choose a work date or a valid date range."});
        var page=await ManpowerAttendanceReports.LoadAsync(db,actor.IsManpowerAdmin,actor.Id,
            start,toDate,groupId,teamId,q,ct);
        if(format=="csv"){
            if(page.Attendance.Count==0)return NotFound(new{error="No current reports match these filters."});
            return File(ManpowerAttendanceReports.Csv(page),"text/csv; charset=utf-8",
                ManpowerAttendanceReports.Filename(start,toDate));
        }
        var lines=page.Lines.ToLookup(l=>l.AttendanceId);
        var reviews=page.Approvals.ToLookup(a=>a.AttendanceId);
        return Ok(new {attendance=page.Attendance.Select(a=>new {
            a.Id,a.GroupId,a.GroupName,a.TeamId,teamName=page.ReportTeam(a.TeamId),
            date=Day(a.WorkDate),authorId=a.PublishedById?.ToString()??"",a.PublisherName,createdAt=Iso(a.PublishedAtUtc),
            a.Workplace,a.WorkedUnderCompany,a.ReviewEngineerId,a.ReviewEngineerName,a.IsSuperseded,
            memberNames=lines[a.Id].ToDictionary(l=>l.PersonId,l=>l.PersonName),
            present=lines[a.Id].ToDictionary(l=>l.PersonId,l=>l.Present),
            hours=lines[a.Id].ToDictionary(l=>l.PersonId,l=>l.Present?l.Hours:0m),
            permit=string.IsNullOrEmpty(a.PermitCode)?null:new {code=a.PermitCode,
                imagePath=string.IsNullOrWhiteSpace(a.PermitPhotoPath)?"":$"/api/v1/manpower/attendance/{a.Id}/permit",
                scannedAt=Iso(a.ScannedAtUtc)},
            approvals=reviews[a.Id].ToDictionary(r=>r.EngineerId,r=>new {
                r.EngineerId,r.EngineerName,approvedAt=Iso(r.ApprovedAtUtc)})
        })});
    }

    [HttpGet("groups/{groupId:guid}/attendance-routing")]
    public async Task<IActionResult> AttendanceRouting(Guid groupId,[FromQuery] Guid? teamId,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamSupervisor(actor,groupId,teamId))return Forbid();
        return Ok(await ManpowerAttendanceRouting.OptionsAsync(db,groupId,teamId,actor.Id,ct));
    }
    public sealed record LateAttendanceInput(Guid GroupId, Guid? TeamId, DateTime WorkDate);
    public sealed record LateAttendanceDecision(string Decision);

    [HttpPost("attendance/late-requests")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> RequestLateAttendance([FromBody] LateAttendanceInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor == null) return Unauthorized();
        if (actor.IsManpowerAdmin || !TeamSupervisor(actor,input.GroupId,input.TeamId)) return Forbid();
        if (!ManpowerAttendanceDeadline.Valid(input.WorkDate)) return BadRequest(new { error="Invalid work date." });
        var gate = await lateAttendance.RequestAsync(input.GroupId,input.TeamId,input.WorkDate,actor.Id,actor.Name,ct);
        if (gate.Status == "forbidden") return Forbid();
        return Ok(gate);
    }

    [HttpPost("attendance/late-requests/{id:guid}/decide")]
    public async Task<IActionResult> DecideLateAttendance([FromRoute] Guid id,
        [FromBody] LateAttendanceDecision input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor == null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.Decision is not ("approve" or "decline"))
            return BadRequest(new { error="Choose Approve or Decline." });
        if (!await lateAttendance.DecideAsync(id,input.Decision=="approve",actor.Id,actor.Name,ct))
            return Conflict(new { error="This request is no longer pending or the supervisor no longer has access." });
        return Ok(new { success=true });
    }

    [HttpGet("attendance/published")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> AttendancePublished(Guid groupId, Guid? teamId, DateTime workDate, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor == null) return Unauthorized();
        if (!TeamSupervisor(actor, groupId, teamId)) return Forbid();
        if (!ManpowerAttendanceDeadline.Valid(workDate)) return BadRequest(new { error = "Invalid work date." });
        return Ok(await lateAttendance.CheckAsync(groupId, teamId, workDate, actor.Id, actor.IsManpowerAdmin, ct));
    }

    [HttpPost("attendance/publish")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> PublishAttendance(
        [FromForm] Guid groupId,[FromForm] Guid? teamId,[FromForm] DateTime workDate,
        [FromForm] string? confirmedCode,[FromForm] string? linesJson,
        [FromForm] IFormFile? permit,[FromForm] Guid? workEventId,[FromForm] string? workedUnderCompany,[FromForm] Guid? reviewEngineerId,[FromForm] string? workplace,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamSupervisor(actor,groupId,teamId))return Forbid();
        if(!ManpowerAttendanceDeadline.Valid(workDate))
            return BadRequest(new{error="Invalid work date."});
        if(!actor.IsManpowerAdmin && !string.IsNullOrWhiteSpace(workplace))return Forbid();
        if(workplace?.Length>250)return BadRequest(new{error="Workplace must be at most 250 characters."});
        var gate=await lateAttendance.CheckAsync(groupId,teamId,workDate,actor.Id,actor.IsManpowerAdmin,ct);
        if (gate.Published) return Conflict(new { error = ManpowerAttendancePublication.DuplicateMessage(workDate) });
        if (!gate.CanPublish) return StatusCode(423,new { error=ManpowerLateAttendanceService.LockedMessage });

        if (string.IsNullOrWhiteSpace(linesJson))
        {
            return BadRequest(new
            {
                error = "Attendance rows are required."
            });
        }

        if ((permit == null || permit.Length == 0) &&
            string.IsNullOrWhiteSpace(confirmedCode))
        {
            return BadRequest(new
            {
                error = "Enter a permit number or upload a photo."
            });
        }
        List<AttendanceMemberInput>? lines;
        try{lines=JsonSerializer.Deserialize<List<AttendanceMemberInput>>(linesJson,InputJson);}
        catch(JsonException){return BadRequest(new{error="Invalid attendance JSON."});}
        if(lines==null||lines.Count==0||lines.Select(x=>x.PersonId).Distinct().Count()!=lines.Count)
            return BadRequest(new{error="Each assigned worker must have one attendance row."});
        var totals=new Dictionary<Guid,decimal>();
        foreach(var line in lines){
            if(line.Present is not bool present)return BadRequest(new{error="Select Present or Absent for every worker."});
            if(!present){totals.Add(line.PersonId,0m);continue;}
            decimal total;
            bool valid;
            if(line.RegularHours.HasValue||line.OvertimeHours.HasValue){
                valid=ManpowerAttendanceHours.TryTotal(true,line.RegularHours??8,line.OvertimeHours??0,out total);
                valid=valid&&(!line.Hours.HasValue||line.Hours.Value==total);
            }else valid=ManpowerAttendanceHours.TryLegacyTotal(true,line.Hours??8,out total);
            if(!valid || (present && total<8m))return BadRequest(new{error="Present means one working day plus 0–16 overtime hours. Absent workers have zero hours."});
            totals.Add(line.PersonId,total);
        }
        var group=await db.Groups.AsNoTracking().SingleOrDefaultAsync(g=>g.Id==groupId&&!g.IsArchived,ct);
        if(group==null)return NotFound();
        var personIds=await ManpowerAttendanceRouting.WorkerIdsAsync(db,groupId,teamId,ct);
        if(personIds.Length==0||!totals.Keys.ToHashSet().SetEquals(personIds))
            return BadRequest(new{error="Refresh attendance and mark each worker present or absent. Engineers are excluded."});
        var people=await db.People.AsNoTracking().Where(p=>personIds.Contains(p.Id)&&p.IsActive)
            .ToDictionaryAsync(p=>p.Id,ct);
        if(people.Count!=personIds.Length)return BadRequest(new{error="Team includes inactive workers."});
        var code=confirmedCode?.Trim();
        if(!string.IsNullOrEmpty(code) && !System.Text.RegularExpressions.Regex.IsMatch(code,@"^[0-9]{5}$"))
            return BadRequest(new{error="Enter a five-digit permit number."});
        ManpowerPermitReader.Scan? scan=null;
        var committed=false;
        try{
            if(permit is {Length: >0}){
                try { scan=await reader.ReadAndStoreAsync(permit,ct); }
                catch(InvalidOperationException error){return BadRequest(new{error=error.Message});}
                if(!string.IsNullOrEmpty(code)&&scan.Code!=code)
                    return BadRequest(new{error="The permit number does not match the photo."});
            }else{
                scan=new ManpowerPermitReader.Scan(code!,"",DateTime.UtcNow);
            }
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            if (await ManpowerAttendancePublication.ExistsAsync(db, groupId, teamId, workDate, ct, lockForPublish: true))
                return Conflict(new { error = ManpowerAttendancePublication.DuplicateMessage(workDate) });
            var options=await ManpowerAttendanceRouting.OptionsAsync(db,groupId,teamId,actor.Id,ct);
            if(!options.WorkerIds.ToHashSet().SetEquals(personIds))
                return BadRequest(new{error="The team changed. Refresh attendance and try again."});
            var route=ManpowerAttendanceRouting.Resolve(options,workedUnderCompany,reviewEngineerId);
            if(route==null){
                return BadRequest(new{error="The selected company or engineer is no longer available."});
            }
            if(workEventId is Guid eventId&&!await workEventService.IsValidAttendanceEventAsync(eventId,groupId,teamId,workDate,ct)){
                return BadRequest(new{error="Choose an active Work Event in this Team on the attendance date."});
            }
            var setting=await db.Settings.FindAsync([1],ct);
            var record=new MmAttendance{GroupId=groupId,TeamId=teamId,WorkEventId=workEventId,Workplace=workplace?.Trim(),AutoCreditWorkEvents=!workEventId.HasValue,WorkedUnderCompany=route.Value.Company,ReviewEngineerId=route.Value.Engineer?.Id,ReviewEngineerName=route.Value.Engineer?.Name??"Cytech",GroupName=group.Name,PublishedById=actor.Id,
                PublisherName=actor.Name,WorkDate=workDate.Date,PermitCode=scan.Code,
                PermitPhotoPath=scan.PrivateFileName,ScannedAtUtc=scan.ScannedAtUtc,
                OvertimeMultiplier=setting?.OvertimeMultiplier??1m};
            db.Attendance.Add(record);
            foreach(var line in lines){
                var worker=people[line.PersonId];
                db.AttendanceLines.Add(new MmAttendanceLine{AttendanceId=record.Id,
                    PersonId=worker.Id,PersonName=worker.Name,Present=line.Present==true,
                    Hours=totals[line.PersonId],RateSnapshot=worker.HourlyRate});
            }
            db.Events.Add(new MmEvent{GroupId=groupId,TeamId=teamId,AuthorId=actor.Id,Kind="attendance",
                ReferenceId=record.Id,Text="Official attendance published - PTW "+scan.Code});
            if(record.ReviewEngineerId is Guid reviewer)
                await notifications.EnqueueSystemEventAsync("Attendance review required",
                $"Attendance for {record.WorkedUnderCompany} on {workDate:dd MMM yyyy} is waiting for your engineer review.",
                "operations","important",actor.Id,actor.Name,[reviewer],groupId,ct,teamId);
            await notifications.EnqueueForAdminsAsync(record.ReviewEngineerId.HasValue?"Attendance published for review":"Attendance published under Cytech",
                $"{actor.Name} submitted attendance for {record.WorkedUnderCompany} to {record.ReviewEngineerName}.",
                "operations","important",actor.Id,actor.Name,groupId,ct,teamId);
            if(!await lateAttendance.AuthorizePublicationAsync(groupId,teamId,workDate,actor.Id,actor.IsManpowerAdmin,ct))
                return StatusCode(423,new { error=ManpowerLateAttendanceService.LockedMessage });
            await db.SaveChangesAsync(ct);
            if(!record.ReviewEngineerId.HasValue)
                await workEventService.TryAutoCompleteAsync(record,actor.Id,actor.Name,ct);
            await tx.CommitAsync(ct);
            committed=true;
            return Ok(new{id=record.Id.ToString(),permitCode=record.PermitCode,
                approvalStatus=record.ReviewEngineerId.HasValue?"pending":"published",message=$"Attendance published under {record.ReviewEngineerName}."});
        }catch(Exception ex) when(ex is InvalidOperationException or DbUpdateException or IOException){
            logger.LogWarning(ex,"Manpower API attendance publish failed");
            return BadRequest(new{error="Attendance publication failed. Check the permit and assigned workers."});
        }finally{
            if(!committed && scan!=null && !string.IsNullOrEmpty(scan.PrivateFileName))reader.Remove(scan.PrivateFileName);
        }
    }
    [HttpPost("attendance/{id:guid}/approve")]
    public async Task<IActionResult> ApproveAttendance(Guid id,CancellationToken ct)
    {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        var report=await db.Attendance.FindAsync([id],ct);
        if(report==null)return NotFound();
        if(report.PublishedById==actor.Id || report.IsSuperseded ||
           !ManpowerAttendanceRouting.CanReview(report,actor.Id,Engineer(actor,report.GroupId)))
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
        if(report.ReviewEngineerId==null)approvalRecipients.AddRange(ManpowerTeamWorkspaceAccess.MemberIdsForRole(
            db,report.GroupId,report.TeamId,"supervisor",actor.Id));
        approvalRecipients.AddRange(await notifications.GetActiveAdminIdsAsync(actor.Id,ct));
        await notifications.EnqueueSystemEventAsync("Attendance approved",
            $"{actor.Name} approved attendance for {groupName} on {report.WorkDate:dd MMM yyyy}.",
            "operations","normal",actor.Id,actor.Name,approvalRecipients,report.GroupId,ct,report.TeamId);
        try{await db.SaveChangesAsync(ct);await workEventService.TryAutoCompleteAsync(report,actor.Id,actor.Name,ct);await tx.CommitAsync(ct);}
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
        if(!ManpowerAttendanceRouting.CanRead(report,actor.IsManpowerAdmin,actor.Id,Engineer(actor,report.GroupId),TeamAccess(actor,report.GroupId,report.TeamId)))return Forbid();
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

