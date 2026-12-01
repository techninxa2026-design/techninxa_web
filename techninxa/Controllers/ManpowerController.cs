using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

[Route("manpower")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ManpowerController(ManpowerDbContext db,ManpowerPermitReader reader,ILogger<ManpowerController> logger):Controller
{
    private static readonly PasswordHasher<MmPerson> Hasher=new();
    private bool Admin => HttpContext.Session.GetString("AdminLoggedIn")=="true";
    private Guid? UserId => Guid.TryParse(User.Identities.FirstOrDefault(i=>i.AuthenticationType=="Manpower"&&i.IsAuthenticated)?
        .FindFirst(ClaimTypes.NameIdentifier)?.Value,out var id)?id:null;
    private bool SignedIn => Admin||UserId!=null;
    private string ActorName => Admin?"Cytech Administrator":User.Identity?.Name??"Member";
    public override void OnActionExecuting(ActionExecutingContext context) {
        if(!Admin&&!User.Identities.Any(i=>i.AuthenticationType=="Manpower"&&i.IsAuthenticated) &&
           context.ActionDescriptor.RouteValues.GetValueOrDefault("action") is not ("Login" or "Register"))
            context.Result=RedirectToAction("Login");
        base.OnActionExecuting(context);
    }
    private IActionResult Denied()=>StatusCode(403,"You do not have permission for this action.");
    private IActionResult Back(string tab="home",Guid? groupId=null)=>
        RedirectToAction("Index",new{tab,groupId});
    private bool Member(Guid group)=>Admin||UserId!=null&&db.Assignments.Any(a=>a.GroupId==group&&a.PersonId==UserId);
    private string Role(Guid group)=>Admin?"admin":db.Assignments.Where(a=>a.GroupId==group&&a.PersonId==UserId)
        .Select(a=>a.Role).FirstOrDefault()??"";
    private bool Supervisor(Guid group)=>Admin||Role(group)=="supervisor";
    private bool Engineer(Guid group)=>!Admin&&Role(group)=="engineer";
    private bool NoticePublisher()=>Admin||UserId!=null&&db.Assignments.Any(a=>a.PersonId==UserId&&a.Role=="supervisor");

    [HttpGet("login")]
    public IActionResult Login()=>SignedIn?RedirectToAction("Index"):View("Login");
    [HttpGet("register")]
    public IActionResult Register()=>SignedIn?RedirectToAction("Index"):View("Register");

    [HttpPost("register")]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Register(string name,string username,string password) {
        name=(name??"").Trim();username=(username??"").Trim().ToLowerInvariant();
        if(name.Length is <2 or >120 || !System.Text.RegularExpressions.Regex.IsMatch(username,@"^[a-z0-9_.-]{3,60}$") ||
           password is null || password.Length is <8 or >128)
        { ModelState.AddModelError("","Enter a name, a valid username and a password of 8–128 characters.");return View("Register"); }
        if(await db.People.AnyAsync(p=>p.Username==username)){
            ModelState.AddModelError("","That username is already registered.");return View("Register");
        }
        var worker=new MmPerson{Name=name,Username=username};
        worker.PasswordHash=Hasher.HashPassword(worker,password);
        db.People.Add(worker);
        try{await db.SaveChangesAsync();}
        catch(DbUpdateException){ModelState.AddModelError("","Username already exists.");return View("Register");}
        await LoginWorker(worker);
        return RedirectToAction("Index");
    }
    [HttpPost("login")]
    public async Task<IActionResult> Login(string username,string password) {
        var candidate=(username??"").Trim().ToLowerInvariant();
        var worker=await db.People.SingleOrDefaultAsync(p=>p.Username==candidate&&p.IsActive);
        if(worker==null||string.IsNullOrEmpty(password)||
           Hasher.VerifyHashedPassword(worker,worker.PasswordHash,password)==PasswordVerificationResult.Failed) {
            ModelState.AddModelError("","Invalid username or password.");return View("Login");
        }
        await LoginWorker(worker);
        return RedirectToAction("Index");
    }
    private Task LoginWorker(MmPerson person)=>HttpContext.SignInAsync("Manpower",
        new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,person.Id.ToString()),
            new Claim(ClaimTypes.Name,person.Name)
        ],"Manpower")));
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(){await HttpContext.SignOutAsync("Manpower");return RedirectToAction("Login");}

    [HttpGet("")]
    public async Task<IActionResult> Index(string tab="home",Guid? groupId=null,DateTime? date=null,string? q=null,string? month=null) {
        if(!SignedIn)return RedirectToAction("Login");
        var page=await LoadPage(tab,groupId,date,q,month);
        return View("Index",page);
    }
    private async Task<ManpowerPage> LoadPage(string tab,Guid? groupId,DateTime? date,string? query,string? month) {
        var p=new ManpowerPage{Admin=Admin,UserId=UserId,Tab=tab.ToLowerInvariant(),SelectedGroupId=groupId,
            Date=(date??DateTime.Today).Date,Search=query??""};
        p.People=Admin?await db.People.OrderBy(x=>x.Name).ToListAsync():
            await db.People.Where(x=>x.IsActive).OrderBy(x=>x.Name).ToListAsync();
        p.TeamMembers=await db.TeamMembers.ToListAsync();
        p.Teams=Admin?await db.Teams.OrderBy(x=>x.Name).ToListAsync():
            await db.Teams.Where(t=>db.TeamMembers.Any(m=>m.TeamId==t.Id&&m.PersonId==UserId)).ToListAsync();
        p.Assignments=Admin?await db.Assignments.ToListAsync():
            await db.Assignments.Where(a=>a.PersonId==UserId||
                db.Assignments.Any(m=>m.GroupId==a.GroupId&&m.PersonId==UserId)).ToListAsync();
        p.Groups=Admin?await db.Groups.Where(g=>!g.IsArchived).OrderBy(g=>g.Name).ToListAsync():
            await db.Groups.Where(g=>!g.IsArchived&&db.Assignments.Any(a=>a.GroupId==g.Id&&a.PersonId==UserId))
                .OrderBy(g=>g.Name).ToListAsync();
        var gids=p.Groups.Select(g=>g.Id).ToList();
        p.Events=await db.Events.Where(e=>gids.Contains(e.GroupId)).OrderByDescending(e=>e.CreatedAtUtc).Take(500).ToListAsync();
        p.Complaints=await db.Complaints.Where(e=>gids.Contains(e.GroupId))
            .OrderByDescending(e=>e.CreatedAtUtc).Take(500).ToListAsync();
        p.Attendance=Admin?await db.Attendance.OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc).ToListAsync():
            await db.Attendance.Where(a=>gids.Contains(a.GroupId))
                .OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc).ToListAsync();
        var reportIds=p.Attendance.Select(a=>a.Id).ToList();
        p.Lines=await db.AttendanceLines.Where(l=>reportIds.Contains(l.AttendanceId)).ToListAsync();
        p.Approvals=await db.Approvals.Where(a=>reportIds.Contains(a.AttendanceId)).ToListAsync();
        p.Notices=Admin?await db.WorkNotices.OrderByDescending(n=>n.WorkDate).ToListAsync():
            await db.WorkNotices.Where(n=>n.AuthorId==UserId||
                db.WorkNoticeMembers.Any(m=>m.NoticeId==n.Id&&m.PersonId==UserId))
                .OrderByDescending(n=>n.WorkDate).ToListAsync();
        var notices=p.Notices.Select(n=>n.Id).ToList();
        p.NoticeMembers=await db.WorkNoticeMembers.Where(m=>notices.Contains(m.NoticeId)).ToListAsync();
        p.Policy=await db.Settings.FindAsync(1)??new MmSettings();
        p.Month=DateTime.TryParseExact(month??"", "yyyy-MM",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var parsed)?parsed:DateTime.Today;
        if(groupId!=null&&!p.Groups.Any(g=>g.Id==groupId))p.SelectedGroupId=null;
        return p;
    }
    [HttpPost("workers/save")]
    public async Task<IActionResult> SaveWorker(Guid? id,string name,string username,decimal? hourlyRate,string? password) {
        if(!Admin)return Denied();
        name=(name??"").Trim();username=(username??"").Trim().ToLowerInvariant();
        if(name.Length is <2 or >120 || !System.Text.RegularExpressions.Regex.IsMatch(username,@"^[a-z0-9_.-]{3,60}$") ||
           hourlyRate is <0 or >1000000) {TempData["Error"]="Invalid worker details or rate.";return Back("accounts");}
        if(await db.People.AnyAsync(p=>p.Username==username&&p.Id!=id)){TempData["Error"]="Username already exists.";return Back("accounts");}
        var worker=id!=null?await db.People.FindAsync(id.Value):null;
        if(id!=null&&worker==null)return NotFound();
        if(worker==null){worker=new MmPerson();db.People.Add(worker);}
        if(worker.PasswordHash.Length==0 && (password is null||password.Length<8)){TempData["Error"]="Set an initial password of at least 8 characters.";return Back("accounts");}
        if(password is {Length:>0}) {
            if(password.Length is <8 or >128){TempData["Error"]="Password must be 8–128 characters.";return Back("accounts");}
            worker.PasswordHash=Hasher.HashPassword(worker,password);
        }
        worker.Name=name;worker.Username=username;worker.HourlyRate=hourlyRate;
        await db.SaveChangesAsync();
        TempData["Success"]="Worker details saved.";
        return Back("accounts");
    }
    [HttpPost("teams/save")]
    public async Task<IActionResult> SaveTeam(Guid? id,string name,string? description,Guid[]? members){
        if(!Admin)return Denied();
        if(string.IsNullOrWhiteSpace(name)||name.Length>140)return BadRequest("Enter a team name.");
        var team=id!=null?await db.Teams.FindAsync(id.Value):null;
        if(id!=null&&team==null)return NotFound();
        if(team==null){team=new MmTeam();db.Teams.Add(team);}
        team.Name=name.Trim();team.Description=(description??"").Trim()[..Math.Min((description??"").Trim().Length,1000)];
        var users=(members??[]).Distinct().ToArray();
        if(users.Length>0&&await db.People.CountAsync(p=>users.Contains(p.Id)&&p.IsActive)!=users.Length)
            return BadRequest("Team contains unknown or inactive members.");
        if(id!=null)db.TeamMembers.RemoveRange(db.TeamMembers.Where(x=>x.TeamId==id.Value));
        foreach(var member in users)db.TeamMembers.Add(new MmTeamMember{TeamId=team.Id,PersonId=member});
        await db.SaveChangesAsync();TempData["Success"]="Team saved.";return Back("teams");
    }
    [HttpPost("teams/delete")]
    public async Task<IActionResult> DeleteTeam(Guid id) {
        if(!Admin)return Denied();
        var t=await db.Teams.FindAsync(id);if(t==null)return NotFound();
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(x=>x.TeamId==id));
        db.Teams.Remove(t);await db.SaveChangesAsync();return Back("teams");
    }
    [HttpPost("groups/save")]
    [RequestSizeLimit(8*1024*1024)]
    public async Task<IActionResult> SaveGroup(Guid? id,string name,string? description,IFormFile? image) {
        if(!Admin)return Denied();
        if(string.IsNullOrWhiteSpace(name)||name.Length>140)return BadRequest("Group name is required.");
        var g=id!=null?await db.Groups.FindAsync(id.Value):null;
        if(id!=null&&g==null)return NotFound();
        if(g==null){g=new MmGroup();db.Groups.Add(g);}
        g.Name=name.Trim();g.Description=(description??"").Trim()[..Math.Min((description??"").Trim().Length,1000)];
        if(image is {Length:>0}) {
            if(image.Length>5*1024*1024 || image.ContentType is not ("image/jpeg" or "image/png" or "image/webp"))
                return BadRequest("Group image must be JPG, PNG or WEBP, maximum 5MB.");
            var ext=image.ContentType switch {"image/jpeg"=>".jpg","image/png"=>".png",_=>".webp"};
            var baseDir=Path.Combine(reader.EvidenceRoot,"groups");Directory.CreateDirectory(baseDir);
            var fileName=Guid.NewGuid().ToString("N")+ext;
            await using var file=System.IO.File.Create(Path.Combine(baseDir,fileName));
            await image.CopyToAsync(file);
            g.ImagePath=fileName;
        }
        await db.SaveChangesAsync();return Back("groups",g.Id);
    }
    [HttpPost("groups/archive")]
    public async Task<IActionResult> ArchiveGroup(Guid id) {
        if(!Admin)return Denied();
        var group=await db.Groups.FindAsync(id);if(group==null)return NotFound();
        group.IsArchived=true;
        await db.SaveChangesAsync();return Back("groups");
    }
    [HttpPost("groups/assign")]
    public async Task<IActionResult> Assign(Guid groupId,Guid personId,string role,DateTime assignedOn) {
        if(!Admin)return Denied();
        if(!new[]{"supervisor","engineer","member"}.Contains(role))return BadRequest("Invalid group role.");
        if(!await db.Groups.AnyAsync(g=>g.Id==groupId&&!g.IsArchived))return NotFound();
        if(!await db.TeamMembers.AnyAsync(t=>t.PersonId==personId))return BadRequest("Worker must first belong to a team.");
        var existing=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==personId);
        if(existing==null)db.Assignments.Add(new MmAssignment{GroupId=groupId,PersonId=personId,
            Role=role,AssignedOn=assignedOn.Date});
        else {existing.Role=role;existing.AssignedOn=assignedOn.Date;}
        await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("groups/unassign")]
    public async Task<IActionResult> Unassign(Guid groupId,Guid personId) {
        if(!Admin)return Denied();
        var row=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==personId);
        if(row!=null){db.Assignments.Remove(row);await db.SaveChangesAsync();}
        return Back("groups",groupId);
    }
    [HttpPost("groups/message")]
    public async Task<IActionResult> Message(Guid groupId,string text) {
        if(!Member(groupId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Message must be 1–3000 characters.");
        db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=UserId,Kind="chat",Text=text.Trim()});
        await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("groups/complaint")]
    public async Task<IActionResult> Complaint(Guid groupId,string text) {
        if(!Engineer(groupId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Complaint must be 1–3000 characters.");
        var c=new MmComplaint{GroupId=groupId,AuthorId=UserId!.Value,Text=text.Trim()};
        db.Complaints.Add(c);
        db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=UserId,Kind="complaint",Text=c.Text,ReferenceId=c.Id});
        await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("groups/complaint-status")]
    public async Task<IActionResult> ComplaintStatus(Guid groupId,Guid complaintId,string status) {
        if(!Supervisor(groupId))return Denied();
        if(!new[]{"Open","Under Review","Resolved"}.Contains(status))return BadRequest();
        var c=await db.Complaints.SingleOrDefaultAsync(x=>x.Id==complaintId&&x.GroupId==groupId);
        if(c==null)return NotFound();c.Status=status;await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("notices/save")]
    public async Task<IActionResult> Notice(string company,string location,DateTime workDate,
        string reportingTime,string? instructions,Guid[]? members) {
        if(!NoticePublisher())return Denied();
        var workers=(members??[]).Distinct().ToArray();
        if(string.IsNullOrWhiteSpace(company)||company.Length>160||string.IsNullOrWhiteSpace(location)||
           location.Length>250||string.IsNullOrWhiteSpace(reportingTime)||reportingTime.Length>20||
           instructions?.Length>1500||workers.Length==0||workDate==default)
            return BadRequest("Company, location, date, time and assigned team members are required.");
        if(await db.TeamMembers.Where(t=>workers.Contains(t.PersonId)).Select(t=>t.PersonId)
           .Distinct().CountAsync()!=workers.Length)return BadRequest("Only workers already in a team can be selected.");
        var n=new MmWorkNotice{AuthorId=UserId,AuthorName=ActorName,Company=company.Trim(),
            Location=location.Trim(),WorkDate=workDate.Date,ReportingTime=reportingTime,
            Instructions=(instructions??"").Trim()};
        db.WorkNotices.Add(n);
        foreach(var id in workers)db.WorkNoticeMembers.Add(new MmWorkNoticeMember{NoticeId=n.Id,PersonId=id});
        await db.SaveChangesAsync();return Back("notices");
    }
    [HttpPost("accounts/policy")]
    public async Task<IActionResult> Policy(decimal multiplier) {
        if(!Admin)return Denied();
        if(multiplier is not (1m or 1.5m or 2m))return BadRequest("Invalid overtime multiplier.");
        var setting=await db.Settings.FindAsync(1);
        if(setting==null){setting=new MmSettings();db.Settings.Add(setting);}
        setting.OvertimeMultiplier=multiplier;
        await db.SaveChangesAsync();return Back("accounts");
    }
}
