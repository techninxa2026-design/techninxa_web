Warning: truncated output (original token count: 13696)
Total output lines: 815

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Techninxa.Services;
using Techninxa.Manpower;

namespace techninxa.Controllers;

[Route("manpower")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed partial class ManpowerController : Controller
{
    private readonly ManpowerDbContext db;
    private readonly ManpowerPermitReader reader;
    private readonly ManpowerInventoryService inventory;
    private readonly ManpowerInventoryFiles inventoryFiles;
    private readonly ManpowerNotificationService notifications;
    private readonly ILogger<ManpowerController> logger;

    public ManpowerController(ManpowerDbContext db, ManpowerPermitReader reader,
        ManpowerInventoryService inventory, ManpowerInventoryFiles inventoryFiles,
        ManpowerNotificationService notifications,
        ILogger<ManpowerController> logger)
    {
        this.db = db;
        this.reader = reader;
        this.inventory = inventory;
        this.inventoryFiles = inventoryFiles;
        this.notifications = notifications;
        this.logger = logger;
    }

    private static readonly PasswordHasher<MmPerson> Hasher=new();
    private bool SiteAdmin => HttpContext.Session.GetString("AdminLoggedIn")=="true";
    private bool Admin => SiteAdmin || (UserId is Guid id && db.People.Any(p=>p.Id==id && p.IsManpowerAdmin && p.IsActive && p.DeletedAtUtc==null));
    private Guid? UserId => Guid.TryParse(User.Identities.FirstOrDefault(i=>i.AuthenticationType=="Manpower"&&i.IsAuthenticated)?
        .FindFirst(ClaimTypes.NameIdentifier)?.Value,out var id) &&
        db.People.Any(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null) ? id : null;
    private bool SignedIn => Admin||UserId!=null;
    private string ActorName => SiteAdmin?"Cytech Administrator":User.Identities.FirstOrDefault(i=>i.AuthenticationType=="Manpower"&&i.IsAuthenticated)?.Name??"Member";
    public override void OnActionExecuting(ActionExecutingContext context) {
        var action=context.RouteData.Values["action"]?.ToString();
        if(!Admin&&UserId==null &&
           action!="Login" && action!="Register")
            context.Result=RedirectToAction("Login");
        base.OnActionExecuting(context);
    }
    private IActionResult Denied()=>StatusCode(403,"You do not have permission for this action.");
    private IActionResult Back(string tab="home",Guid? groupId=null)=>
        RedirectToAction("Index",new{tab,groupId});
    private bool Member(Guid group)=>Admin||UserId!=null&&db.Groups.Any(g=>g.Id==group&&!g.IsArchived)&&
        db.Assignments.Any(a=>a.GroupId==group&&a.PersonId==UserId);
    private string Role(Guid group)=>Admin?"admin":db.Assignments.Where(a=>a.GroupId==group&&a.PersonId==UserId)
        .Select(a=>a.Role).FirstOrDefault()??"";
    private bool Supervisor(Guid group)=>Admin||Member(group)&&Role(group)=="supervisor";
    private bool Engineer(Guid group)=>!Admin&&Member(group)&&Role(group)=="engineer";
    private bool NoticePublisher()=>Admin||UserId!=null&&db.Assignments.Any(a=>a.PersonId==UserId&&a.Role=="supervisor"&&
        db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived));

    [HttpGet("login")]
    public IActionResult Login()=>SignedIn?RedirectToAction("Index"):View("Login");
    [HttpGet("register")]
    public IActionResult Register()=>SignedIn?RedirectToAction("Index"):View("Register");

    [HttpPost("register")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Register(string name,string username,string password,string? role) {
        name=(name??"").Trim();username=(username??"").Trim().ToLowerInvariant();
        if(name.Length is <2 or >120 || !ManpowerUsername.IsValid(username) ||
           password is null || password.Length is <8 or >128 ||
           !ManpowerRoles.IsWorkerRole(role))
        { ModelState.AddModelError("","Enter valid details and choose Member, Supervisor or Engineer.");return View("Register"); }
        if(await db.People.AnyAsync(p=>p.Username==username)){
            ModelState.AddModelError("","That username is already registered.");return View("Register");
        }
        var worker=new MmPerson{Name=name,Username=username,RequestedRole=role!};
        worker.PasswordHash=Hasher.HashPassword(worker,password);
        db.People.Add(worker);
        await notifications.EnqueueForAdminsAsync("New account awaiting approval",
            $"{worker.Name} registered as a {ManpowerRoles.Label(worker.RequestedRole)}. Review the account and assign a team and group role.",
            "operations","important",worker.Id,worker.Name,ct:HttpContext.RequestAborted);
        try{await db.SaveChangesAsync();}
        catch(DbUpdateException ex){
            if(ManpowerUsername.IsDuplicateUsernameViolation(ex)){
                ModelState.AddModelError("","That username is already registered.");
                return View("Register");
            }
            logger.LogError(ex,"Manpower registration failed while saving the account.");
            ModelState.AddModelError("","We couldn't create your account right now. Please try again.");
            return View("Register");
        }
        TempData["Success"]="Your account request was sent. An administrator must assign you to a team and group before you can access workspaces.";
        await LoginWorker(worker);
        return RedirectToAction("Index");
    }
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(string username,string password) {
        var candidate=(username??"").Trim().ToLowerInvariant();
        var worker=await db.People.SingleOrDefaultAsync(p=>p.Username==candidate&&p.IsActive&&p.DeletedAtUtc==null);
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
    public async Task<IActionResult> Index(string tab="home",Guid? groupId=null,DateTime? date=null,
        string? q=null,string? month=null,bool archived=false,Guid? editItem=null,string? inventorySearch=null,
        Guid? supplierId=null,string? supplierSearch=null,string? supplierStockFilter=null,
        string? supplierProductSearch=null,string? supplierProductFilter=null) {
        if(!SignedIn)return RedirectToAction("Login");
        if(((tab??"").StartsWith("inventory",StringComparison.OrdinalIgnoreCase)||
            string.Equals(tab,"suppliers",StringComparison.OrdinalIgnoreCase))&&!Admin)return Denied();
        var page=await LoadPage(tab,groupId,date,q,month,archived,editItem,inventorySearch,
            supplierId,supplierSearch,supplierStockFilter,supplierProductSearch,supplierProductFilter);
        return View("Index",page);
    }
    private async Task<ManpowerPage> LoadPage(string tab,Guid? groupId,DateTime? date,string? query,string? month,
        bool archived=false,Guid? editItem=null,string? inventorySearch=null,Guid? supplierId=null,
        string? supplierSearch=null,string? supplierStockFilter=null,string? supplierProductSearch=null,
        string? supplierProductFilter=null) {
        var p=new ManpowerPage{Admin=Admin,SiteAdmin=SiteAdmin,UserId=UserId,Tab=(tab??"home").ToLowerInvariant(),SelectedGroupId=groupId,
            Date=(date??DateTime.Today).Date,Search=query??"",InventoryArchivedView=archived,
            EditInventoryItemId=editItem,InventorySearch=inventorySearch??"",
            SupplierSearch=supplierSearch??"",SupplierStockFilter=NormalizeSupplierFilter(supplierStockFilter),
            SupplierProductSearch=supplierProductSearch??"",SupplierProductFilter=NormalizeSupplierProductFilter(supplierProductFilter)};
        p.People=Admin?await db.People.OrderBy(x=>x.Name).ToListAsync():
            await db.People.Where(x=>x.IsActive&&x.DeletedAtUtc==null).OrderBy(x=>x.Name).ToListAsync();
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
        if(UserId is Guid notificationPersonId) {
            p.UnreadNotificationCount=await notifications.CountUnreadAsync(notificationPersonId,HttpContext.RequestAborted);
            if(p.Tab=="notifications")
                p.NotificationInbox=await notifications.GetInboxAsync(notificationPersonId,
                    unreadOnly:false,take:100,ct:HttpContext.RequestAborted);
        } else if(SiteAdmin) {
            p.UnreadNotificationCount=await notifications.CountAdminActivityUnreadAsync(HttpContext.RequestAborted);
            if(p.Tab=="notifications")
                p.NotificationInbox=await notifications.GetAdminActivityInboxAsync(100,HttpContext.RequestAborted);
        }
        if(p.Tab=="notifications"&&p.Admin)
            p.SentNotifications=await notifications.GetSentAsync(UserId,take:100,ct:HttpContext.RequestAborted);
        p.Policy=await db.Settings.FindAsync(1)??new MmSettings();
        p.Month=DateTime.TryParseExact(month??"", "yyyy-MM",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var parsed)?parsed:DateTime.Today;
        if(p.Admin && (p.Tab is "inventory" or "inventory-items")) {
            if(p.Tab=="inventory-items")
                p.InventorySuppliers=await inventory.GetSuppliersAsync(null,"all",500,HttpContext.RequestAborted);
            p.InventoryItems=await inventory.GetItemsAsync(archived || editItem.HasValue || p.Tab=="inventory",
                p.InventorySearch,HttpContext.RequestAborted);
            p.InventoryMovements=await inventory.GetRecentMovementsAsync(take:100,ct:HttpContext.RequestAborted);
            p.OpenInventoryIssues=await inventory.GetOpenIssuesAsync(take:100,ct:HttpContext.RequestAborted);
        }
        if(p.Admin && p.Tab=="suppliers") {
            p.InventorySuppliers=await inventory.GetSuppliersAsync(p.SupplierSearch,
                p.SupplierStockFilter,300,HttpContext.RequestAborted);
            if(supplierId is Guid selectedId) {
                p.SelectedInventorySupplierSummary=await inventory.GetSupplierSummaryAsync(selectedId,HttpContext.RequestAborted);
                p.SelectedInventorySupplier=p.SelectedInventorySupplierSummary?.Supplier;
                if(p.SelectedInventorySupplier is not null)
                    p.SupplierInventoryItems=await inventory.GetSupplierItemsAsync(selectedId,
                        p.SupplierProductSearch,p.SupplierProductFilter,500,HttpContext.RequestAborted);
            }
        }
        if(groupId!=null&&!p.Groups.Any(g=>g.Id==groupId))p.SelectedGroupId=null;
        return p;
    }
    private static string NormalizeSupplierFilter(string? value) => value?.Trim().ToLowerInvariant() switch {
        "in-stock"=>"in-stock","out-of-stock"=>"out-of-stock","archived"=>"archived",
        "no-active-products"=>"no-active-products",_=>"all"
    };
    private static string NormalizeSupplierProductFilter(string? value) => value?.Trim().ToLowerInvariant() switch {
        "all"=>"all","archived"=>"archived","in-stock"=>"in-stock",
        "out-of-stock"=>"out-of-stock",_=>"active"
    };
    [HttpPost("workers/save")]
    public async Task<IActionResult> SaveWorker(Guid? id,string name,string username,decimal? hourlyRate,string? password,string? requestedRole,string? returnTab) {
        if(!Admin)return Denied();
        var returnTo=returnTab=="users"?"users":"accounts";
        name=(name??"").Trim();username=(username??"").Trim().ToLowerInvariant();
        if(name.Length is <2 or >120 || !ManpowerUsername.IsValid(username) ||
           hourlyRate is <0 or >1000000) {TempData["Error"]="Invalid worker details or rate.";return Back(returnTo);}
        if(await db.People.AnyAsync(p=>p.Username==username&&p.Id!=id)){TempData["Error"]="Username already exists.";return Back(returnTo);}
        var worker=id!=null?await db.People.FindAsync(id.Value):null;
        if(id!=null&&(worker==null||worker.DeletedAtUtc!=null))return NotFound();
        var created=worker==null;
        var previousName=worker?.Name;
        var previousUsername=worker?.Username;
        var previousRole=worker?.RequestedRole;
        var previousRate=worker?.HourlyRate;
        var passwordChanged=password is {Length:>0};
        if(worker==null){worker=new MmPerson();db.People.Add(worker);}
        if(worker.PasswordHash.Length==0 && (password is null||password.Length<8)){TempData["Error"]="Set an initial password of at least 8 characters.";return Back(returnTo);}
        if(password is {Length:>0}) {
            if(password.Length is <8 or >128){TempData["Error"]="Password must be 8–128 characters.";return Back(returnTo);}
            worker.PasswordHash=Hasher.HashPassword(worker,password);
            var sessions=await db.ApiSessions.Where(x=>x.PersonId==worker.Id&&x.RevokedAtUtc==null).ToListAsync();
            foreach(var session in sessions)session.RevokedAtUtc=DateTime.UtcNow;
        }
        if(requestedRole!=null && !ManpowerRoles.IsWorkerRole(requestedRole)){
            TempData["Error"]="Choose a valid worker role.";return Back(returnTo);
        }
        worker.Name=name;worker.Username=username;worker.HourlyRate=hourlyRate;
        if(requestedRole!=null)worker.RequestedRole=requestedRole;
        await db.SaveChangesAsync();
        var profileChanged=previousName!=worker.Name||previousUsername!=worker.Username;
        var accountChanged=created||profileChanged||previousRole!=worker.RequestedRole||previousRate!=worker.HourlyRate||passwordChanged;
        if(worker.Id!=UserId && accountChanged) {
            var details=new List<string>();
            if(profileChanged)details.Add("your profile details");
            if(previousRole!=worker.RequestedRole)details.Add("your requested role");
            if(previousRate!=worker.HourlyRate)details.Add("your hourly rate");
            if(passwordChanged)details.Add("your sign-in credentials");
            var changes=created
                ? "Your Manpower account was created. An administrator must assign your team and group permissions before you can access workspaces."
                : $"An administrator updated {string.Join(" and ",details)}. Review your profile and contact an administrator if you need help signing in.";
            await notifications.PublishSystemEventAsync(created?"Manpower account created":"Account details updated",
                changes,"operations",created?"important":"normal",UserId,ActorName,[worker.Id],ct:HttpContext.RequestAborted);
        }
        if(created)
            await notifications.PublishToAdminsAsync("Worker account created",
                $"{ActorName} created a Manpower account for {worker.Name}. Team and group access can be assigned from Users & roles.",
                "operations","normal",UserId,ActorName,ct:HttpContext.RequestAborted);
        else if(accountChanged)
            await notifications.PublishToAdminsAsync("Worker account updated",
                $"{ActorName} updated account access or payroll details for {worker.Name}.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
        TempData["Success"]="Worker details saved.";
        return Back(returnTo);
    }
    // Admin user changes are shared by the web and Flutter clients.
    // RequestedRole is NOT an effective group permission. An admin must separately
    // assign the worker to an active group with the approved role.
    [HttpPost("users/manage")]
    public async Task<IActionResult> ManageUser(Guid id,string name,string username,
        string requestedRole,bool active,decimal? hourlyRate,string? password) {
        if(!Admin)return Denied();
        var worker=await db.People.FindAsync(id);
        if(worker==null||worker.DeletedAtUtc!=null)return NotFound();
        if(worker.IsManpowerAdmin && !SiteAdmin && UserId!=id)return Denied();
        name=(name??"").Trim();
        username=ManpowerUsername.Normalize(username);
        if(name.Length is <2 or >120||!ManpowerUsername.IsValid(username)||
            !ManpowerRoles.IsWorkerRole(requestedRole)||
            hourlyRate is <0 or >1000000||
            (password is {Length:>0} && password.Length is <8 or >128)) {
            TempData["Error"]="Invalid user details. Select a valid worker role.";
            return Back("users");
        }
        if(!active&&(UserId==id||worker.IsManpowerAdmin&&!SiteAdmin)) {
            TempData["Error"]="You cannot deactivate your current admin account.";
            return Back("users");
        }
        if(await db.People.AnyAsync(x=>x.Username==username&&x.Id!=id)){
            TempData["Error"]="Username already exists.";return Back("users");
        }
        var previousRequestedRole=worker.RequestedRole;
        var previousName=worker.Name;
        var previousUsername=worker.Username;
        var previousHourlyRate=worker.HourlyRate;
        var wasActive=worker.IsActive;
        var passwordChanged=password is {Length:>0};
        worker.Name=name;
        worker.Username=username;
        worker.HourlyRate=hourlyRate;
        worker.RequestedRole=requestedRole;
        if(worker.…3696 tokens truncated…ignedOn=assignedOn.Date});
            else if(existing.Role!=role||existing.AssignedOn.Date!=assignedOn.Date){
                existing.Role=role;existing.AssignedOn=assignedOn.Date;
            } else continue;
            changedIds.Add(id);
        }
        if(changedIds.Count>0)
            await notifications.EnqueueSystemEventAsync("Group access updated",
                $"Your access to {group.Name} is now {ManpowerRoles.Label(role)}. Open the workspace to see your available tasks.",
                "operations","important",UserId,ActorName,changedIds,groupId,HttpContext.RequestAborted);
        if(changedIds.Count>0)
            await notifications.EnqueueForAdminsAsync("Group roles updated",
                $"{ActorName} assigned or updated {changedIds.Count} worker(s) in {group.Name} as {ManpowerRoles.Label(role)}.",
                "operations","normal",UserId,ActorName,groupId,HttpContext.RequestAborted);
        await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("groups/unassign")]
    public async Task<IActionResult> Unassign(Guid groupId,Guid personId) {
        if(!Admin)return Denied();
        var row=await db.Assignments.SingleOrDefaultAsync(a=>a.GroupId==groupId&&a.PersonId==personId);
        if(row!=null){
            var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync()??"the group";
            db.Assignments.Remove(row);
            await notifications.EnqueueSystemEventAsync("Group access removed",
                $"Your assignment to {groupName} has ended. Contact an administrator if you think this is incorrect.",
                "operations","important",UserId,ActorName,[personId],groupId,HttpContext.RequestAborted);
            await notifications.EnqueueForAdminsAsync("Group access removed",
                $"{ActorName} removed a worker from {groupName}.","operations","normal",
                UserId,ActorName,groupId,HttpContext.RequestAborted);
            await db.SaveChangesAsync();
        }
        return Back("groups",groupId);
    }
    [HttpPost("groups/message")]
    public async Task<IActionResult> Message(Guid groupId,string text) {
        if(!Member(groupId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Message must be 1–3000 characters.");
        var entry=new MmEvent{GroupId=groupId,AuthorId=UserId,Kind="chat",Text=text.Trim()};
        db.Events.Add(entry);
        await db.SaveChangesAsync();
        // JavaScript-enhanced CRM chat needs a confirmation from the database.
        // Ordinary form submissions retain the existing redirect behavior.
        if(Request.Headers.Accept.ToString().Contains("application/json",StringComparison.OrdinalIgnoreCase))
            return Json(new{entry.Id,entry.Kind,entry.Text,entry.CreatedAtUtc,Author=ActorName});
        return Back("groups",groupId);
    }
    [HttpPost("groups/complaint")]
    public async Task<IActionResult> Complaint(Guid groupId,string text) {
        if(!Engineer(groupId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Complaint must be 1–3000 characters.");
        var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync()??"a group";
        var c=new MmComplaint{GroupId=groupId,AuthorId=UserId!.Value,Text=text.Trim()};
        db.Complaints.Add(c);
        db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=UserId,Kind="complaint",Text=c.Text,ReferenceId=c.Id});
        var supervisors=await notifications.GetActiveGroupRecipientIdsAsync(groupId,["supervisor"],UserId,HttpContext.RequestAborted);
        var admins=await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted);
        var summary=c.Text.Length>220?c.Text[..220]+"…":c.Text;
        await notifications.EnqueueSystemEventAsync("New issue reported",
            $"{ActorName} reported an issue in {groupName}: {summary}","safety","important",
            UserId,ActorName,supervisors.Concat(admins),groupId,HttpContext.RequestAborted);
        await db.SaveChangesAsync();return Back("groups",groupId);
    }
    [HttpPost("groups/complaint-status")]
    public async Task<IActionResult> ComplaintStatus(Guid groupId,Guid complaintId,string status) {
        if(!Supervisor(groupId))return Denied();
        if(!new[]{"Open","Under Review","Resolved"}.Contains(status))return BadRequest();
        var c=await db.Complaints.SingleOrDefaultAsync(x=>x.Id==complaintId&&x.GroupId==groupId);
        if(c==null)return NotFound();
        var priorStatus=c.Status;
        c.Status=status;
        if(!string.Equals(priorStatus,status,StringComparison.OrdinalIgnoreCase)&&c.AuthorId!=UserId){
            var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync()??"your group";
            await notifications.EnqueueSystemEventAsync("Issue status updated",
                $"Your issue in {groupName} is now {status}.","operations",
                status=="Resolved"?"important":"normal",UserId,ActorName,[c.AuthorId],groupId,HttpContext.RequestAborted);
        }
        await db.SaveChangesAsync();return Back("groups",groupId);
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
           .Distinct().CountAsync()!=workers.Length||
           await db.People.CountAsync(p=>workers.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null)!=workers.Length)
            return BadRequest("Choose active workers who already belong to a team.");
        var n=new MmWorkNotice{AuthorId=UserId,AuthorName=ActorName,Company=company.Trim(),
            Location=location.Trim(),WorkDate=workDate.Date,ReportingTime=reportingTime,
            Instructions=(instructions??"").Trim()};
        db.WorkNotices.Add(n);
        foreach(var id in workers)db.WorkNoticeMembers.Add(new MmWorkNoticeMember{NoticeId=n.Id,PersonId=id});
        var recipients=workers.Where(id=>id!=UserId)
            .Concat(await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted))
            .Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("New work notice",
            $"{n.Company} assigned you to {n.Location} on {n.WorkDate:dd MMM yyyy} at {n.ReportingTime}. Open Public notices for the instructions.",
            "operations","important",UserId,ActorName,recipients,ct:HttpContext.RequestAborted);
        await db.SaveChangesAsync();return Back("notices");
    }
    [HttpPost("accounts/policy")]
    public async Task<IActionResult> Policy(decimal multiplier) {
        if(!Admin)return Denied();
        if(multiplier is not (1m or 1.5m or 2m))return BadRequest("Invalid overtime multiplier.");
        var setting=await db.Settings.FindAsync(1);
        if(setting==null){setting=new MmSettings();db.Settings.Add(setting);}
        var previousMultiplier=setting.OvertimeMultiplier;
        setting.OvertimeMultiplier=multiplier;
        await db.SaveChangesAsync();
        if(previousMultiplier!=multiplier) {
            var actorId=UserId;
            var recipients=await db.People.AsNoTracking().Where(person=>person.IsActive&&
                person.DeletedAtUtc==null&&(actorId==null||person.Id!=actorId)).Select(person=>person.Id).ToArrayAsync();
            await notifications.PublishSystemEventAsync("Overtime policy updated",
                $"{ActorName} changed the overtime multiplier to {multiplier.ToString("0.##",CultureInfo.InvariantCulture)}×. The new rate applies to future attendance and payroll calculations.",
                "operations","important",UserId,ActorName,recipients,ct:HttpContext.RequestAborted);
        }
        return Back("accounts");
    }

    [HttpPost("attendance/scan")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> ScanPreview(Guid groupId,IFormFile? permit,CancellationToken ct){
        if(!Supervisor(groupId))return Denied();
        if(permit==null)return BadRequest(new{error="Choose a Work Permit photo first."});
        ManpowerPermitReader.Scan? scan=null;
        try{
            scan=await reader.ReadAndStoreAsync(permit,ct);
            return Json(new{code=scan.Code,valid=true,
                instructions="Check the five-digit code against the printed document before publishing."});
        }catch(InvalidOperationException e){return BadRequest(new{error=e.Message});}
        finally{if(scan!=null)reader.Remove(scan.PrivateFileName);}
    }

    [HttpPost("attendance/publish")]
    [RequestSizeLimit(22*1024*1024)]
    public async Task<IActionResult> Publish(Guid groupId,DateTime workDate,IFormFile? permit,
        string? confirmedCode,CancellationToken cancellationToken) {
        if(!Supervisor(groupId))return Denied();
        if(workDate==default||workDate.Date>DateTime.Today.AddDays(14))
            return BadRequest("Invalid work date.");
        var group=await db.Groups.SingleOrDefaultAsync(g=>g.Id==groupId&&!g.IsArchived,cancellationToken);
        if(group==null)return NotFound();
        var assignments=await db.Assignments.Where(a=>a.GroupId==groupId).ToListAsync(cancellationToken);
        if(assignments.Count==0)return BadRequest("Assign group members before publishing attendance.");
        if(permit==null)return BadRequest("A clear Work Permit scan is mandatory.");
        ManpowerPermitReader.Scan? scan=null;
        try {
            scan=await reader.ReadAndStoreAsync(permit,cancellationToken);
            if(scan.Code!=confirmedCode?.Trim()) {
                reader.Remove(scan.PrivateFileName);
                return BadRequest("Confirm the exact printed permit number detected from the photo.");
            }
            // A Serializable transaction protects report replacement and approval resets.
            await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,cancellationToken);
            var previous=await db.Attendance.Where(a=>a.GroupId==groupId&&a.WorkDate==workDate.Date&&!a.IsSuperseded)
                .ToListAsync(cancellationToken);
            foreach(var old in previous)old.IsSuperseded=true;
            var policy=await db.Settings.FindAsync([1],cancellationToken);
            var report=new MmAttendance{GroupId=groupId,GroupName=group.Name,PublishedById=UserId,
                PublisherName=ActorName,WorkDate=workDate.Date,PermitCode=scan.Code,
                PermitPhotoPath=scan.PrivateFileName,ScannedAtUtc=scan.ScannedAtUtc,
                OvertimeMultiplier=policy?.OvertimeMultiplier??1m};
            db.Attendance.Add(report);
            var people=await db.People.Where(p=>assignments.Select(a=>a.PersonId).Contains(p.Id)).ToDictionaryAsync(p=>p.Id,cancellationToken);
            foreach(var a in assignments) {
                if(!people.TryGetValue(a.PersonId,out var person))
                    throw new InvalidOperationException("Group member is missing.");
                var isPresent=Request.Form.ContainsKey("present_"+person.Id.ToString("N"));
                var hoursText=Request.Form["hours_"+person.Id.ToString("N")].ToString();
                if(!decimal.TryParse(hoursText,NumberStyles.Number,CultureInfo.InvariantCulture,out var hours) ||
                    hours<0||hours>24)throw new InvalidOperationException("Every member needs hours between 0 and 24.");
                if(!isPresent)hours=0;
                db.AttendanceLines.Add(new MmAttendanceLine{AttendanceId=report.Id,PersonId=person.Id,
                    PersonName=person.Name,Present=isPresent,Hours=hours,RateSnapshot=person.HourlyRate});
            }
            db.Events.Add(new MmEvent{GroupId=groupId,AuthorId=UserId,Kind="attendance",ReferenceId=report.Id,
                Text="Official attendance published - PTW "+scan.Code});
            var adminIds=await notifications.GetActiveAdminIdsAsync(UserId,cancellationToken);
            var adminSet=adminIds.ToHashSet();
            var otherMembers=assignments.Where(a=>a.Role!="engineer"&&a.PersonId!=UserId&&!adminSet.Contains(a.PersonId))
                .Select(a=>a.PersonId).Distinct().ToArray();
            var engineers=assignments.Where(a=>a.Role=="engineer"&&a.PersonId!=UserId&&!adminSet.Contains(a.PersonId))
                .Select(a=>a.PersonId).Distinct().ToArray();
            await notifications.EnqueueSystemEventAsync("Attendance published",
                $"{ActorName} published attendance for {group.Name} on {workDate:dd MMM yyyy}. Open the group workspace to review it.",
                "operations","normal",UserId,ActorName,otherMembers,groupId,cancellationToken);
            await notifications.EnqueueSystemEventAsync("Attendance review required",
                $"Attendance for {group.Name} on {workDate:dd MMM yyyy} is waiting for your engineer review.",
                "operations","important",UserId,ActorName,engineers,groupId,cancellationToken);
            await notifications.EnqueueForAdminsAsync("Attendance published for review",
                $"{ActorName} published attendance for {group.Name} on {workDate:dd MMM yyyy}; assigned engineers can now review it.",
                "operations","important",UserId,ActorName,groupId,cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            TempData["Success"]="Attendance published with verified Work Permit "+scan.Code+".";
            return Back("groups",groupId);
        }catch(Exception ex) when(ex is InvalidOperationException or DbUpdateException or IOException) {
            if(scan!=null)reader.Remove(scan.PrivateFileName);
            logger.LogWarning(ex,"Manpower attendance publication failed");
            TempData["Error"]=ex.Message;
            return Back("groups",groupId);
        }
    }
    [HttpPost("attendance/approve")]
    public async Task<IActionResult> Approve(Guid reportId) {
        var report=await db.Attendance.FindAsync(reportId);
        if(report==null)return NotFound();
        if(Admin||UserId==null||report.IsSuperseded||report.PublishedById==UserId||
           !await db.Groups.AnyAsync(g=>g.Id==report.GroupId&&!g.IsArchived)||
           !await db.Assignments.AnyAsync(a=>a.GroupId==report.GroupId&&a.PersonId==UserId&&a.Role=="engineer"))
            return Denied();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await db.Entry(report).ReloadAsync();
        if(report.IsSuperseded)return Conflict("A newer attendance report requires a new approval.");
        if(await db.Approvals.AnyAsync(a=>a.AttendanceId==reportId&&a.EngineerId==UserId))
            return Conflict("You have already approved this attendance.");
        db.Approvals.Add(new MmApproval{AttendanceId=reportId,EngineerId=UserId.Value,EngineerName=ActorName});
        var groupName=await db.Groups.Where(g=>g.Id==report.GroupId).Select(g=>g.Name).FirstOrDefaultAsync()??report.GroupName;
        var approvalRecipients=new List<Guid>();
        if(report.PublishedById is Guid publisherId)approvalRecipients.Add(publisherId);
        approvalRecipients.AddRange(await notifications.GetActiveGroupRecipientIdsAsync(
            report.GroupId,["supervisor"],UserId,HttpContext.RequestAborted));
        approvalRecipients.AddRange(await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted));
        await notifications.EnqueueSystemEventAsync("Attendance approved",
            $"{ActorName} approved attendance for {groupName} on {report.WorkDate:dd MMM yyyy}.",
            "operations","normal",UserId,ActorName,approvalRecipients,report.GroupId,HttpContext.RequestAborted);
        try{await db.SaveChangesAsync();await tx.CommitAsync();}
        catch(DbUpdateException){return Conflict("This approval has already been recorded.");}
        TempData["Success"]="Attendance approved. Your name now appears on the official notice.";
        return Back("approvals");
    }
    [HttpGet("attendance/{id:guid}/permit")]
    public async Task<IActionResult> Permit(Guid id){
        var report=await db.Attendance.FindAsync(id);
        if(report==null)return NotFound();
        if(!Member(report.GroupId))return Denied();
        if(string.IsNullOrWhiteSpace(report.PermitPhotoPath))return NotFound();
        var file=reader.Resolve(report.PermitPhotoPath);
        if(!System.IO.File.Exists(file))return NotFound("Permit attachment unavailable.");
        Response.Headers.CacheControl="private, no-store";
        return PhysicalFile(file,report.PermitPhotoPath.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?"image/png":
            report.PermitPhotoPath.EndsWith(".webp",StringComparison.OrdinalIgnoreCase)?"image/webp":"image/jpeg");
    }
    [HttpGet("groups/{id:guid}/image")]
    public async Task<IActionResult> GroupImage(Guid id) {
        var group=await db.Groups.FindAsync(id);
        if(group==null||!Member(id)||string.IsNullOrWhiteSpace(group.ImagePath))return NotFound();
        if(!System.Text.RegularExpressions.Regex.IsMatch(group.ImagePath,@"^[a-f0-9]{32}\.(jpg|png|webp)$"))return NotFound();
        var file=Path.Combine(reader.EvidenceRoot,"groups",group.ImagePath);
        if(!System.IO.File.Exists(file))return NotFound();
        return PhysicalFile(file,group.ImagePath.EndsWith(".png")?"image/png":
            group.ImagePath.EndsWith(".webp")?"image/webp":"image/jpeg");
    }
    [HttpGet("groups/{id:guid}/events")]
    public async Task<IActionResult> Events(Guid id,DateTime? since){
        if(!Member(id))return Denied();
        var result=await db.Events.Where(e=>e.GroupId==id&&(since==null||e.CreatedAtUtc>=since))
            .OrderBy(e=>e.CreatedAtUtc).ThenBy(e=>e.Id).Take(300).ToListAsync();
        var authorIds=result.Where(e=>e.AuthorId.HasValue).Select(e=>e.AuthorId!.Value).Distinct().ToArray();
        var names=await db.People.Where(p=>authorIds.Contains(p.Id)).ToDictionaryAsync(p=>p.Id,p=>p.Name);
        return Json(result.Select(e=>new{e.Id,e.Kind,e.Text,e.ReferenceId,e.CreatedAtUtc,AuthorId=e.AuthorId?.ToString(),
            Author=e.AuthorId!=null&&names.TryGetValue(e.AuthorId.Value,out var name)?name:"Cytech Admin"}));
    }

    [HttpGet("print/daily")]
    public async Task<IActionResult> PrintDaily(DateTime date,Guid? groupId){
        if(!Admin)return Denied();
        var page=await LoadPage("records",groupId,date,null,null);
        page.Attendance=page.Attendance.Where(a=>a.WorkDate==date.Date&&!a.IsSuperseded&&
            (groupId==null||a.GroupId==groupId)).ToList();
        page.Lines=page.Lines.Where(l=>page.Attendance.Any(a=>a.Id==l.AttendanceId)).ToList();
        page.Approvals=page.Approvals.Where(a=>page.Attendance.Any(b=>b.Id==a.AttendanceId)).ToList();
        return View("DailyPrint",page);
    }
    [HttpGet("print/monthly")]
    public async Task<IActionResult> PrintMonthly(string month,Guid? groupId){
        if(!Admin)return Denied();
        if(!DateTime.TryParseExact(month,"yyyy-MM",CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed))
            return BadRequest("Month must be yyyy-MM.");
        var page=await LoadPage("accounts",groupId,null,null,month);
        return View("MonthlyPrint",page);
    }

}
