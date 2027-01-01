using System.Data;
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
    private readonly ManpowerLateAttendanceService lateAttendance;
    private readonly ManpowerSchedulingService scheduling;
    private readonly ManpowerPermanentWorkService permanentWork;
    private readonly ManpowerTeamPermanenceService teamPermanence;
    private readonly ManpowerGroupTeamService groupTeamService;
    private readonly ManpowerWorkEventService workEventService;
    private readonly ManpowerHardDeleteService hardDelete;
    private readonly ILogger<ManpowerController> logger;

    public ManpowerController(ManpowerDbContext db, ManpowerPermitReader reader,
        ManpowerInventoryService inventory, ManpowerInventoryFiles inventoryFiles,
        ManpowerNotificationService notifications,
        ManpowerLateAttendanceService lateAttendance,
        ManpowerSchedulingService scheduling,
        ManpowerPermanentWorkService permanentWork,
        ManpowerTeamPermanenceService teamPermanence,
        ManpowerGroupTeamService groupTeamService,
        ManpowerWorkEventService workEventService,
        ManpowerHardDeleteService hardDelete,
        ILogger<ManpowerController> logger)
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
    private IActionResult Back(string tab="home",Guid? groupId=null,Guid? teamId=null)=>
        RedirectToAction("Index",new{tab,groupId,teamId});
    private bool Member(Guid group)=>Admin||UserId!=null&&db.Groups.Any(g=>g.Id==group&&!g.IsArchived)&&
        db.Assignments.Any(a=>a.GroupId==group&&a.PersonId==UserId);
    private string Role(Guid group)=>Admin?"admin":db.Assignments.Where(a=>a.GroupId==group&&a.PersonId==UserId)
        .Select(a=>a.Role).FirstOrDefault()??"";
    private bool Supervisor(Guid group)=>Admin||Member(group)&&Role(group)=="supervisor";
    private bool Engineer(Guid group)=>!Admin&&Member(group)&&Role(group)=="engineer";
    private bool NoticePublisher()=>scheduling.CanPublishNotice(UserId,Admin);
    private bool TeamAccess(Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanEnter(db,groupId,teamId,UserId,Admin);
    private bool TeamSupervisor(Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanPublish(db,groupId,teamId,UserId,Admin);
    private bool TeamEngineer(Guid groupId,Guid? teamId) =>
        ManpowerTeamWorkspaceAccess.CanRaiseIssue(db,groupId,teamId,UserId,Admin);

    [HttpGet("login")]
    public IActionResult Login()=>SignedIn?RedirectToAction("Index"):View("Login");
    [HttpGet("register")]
    public IActionResult Register()=>SignedIn?RedirectToAction("Index"):View("Register");

    [HttpPost("register")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Register(string name,string username,string password,string? role) {
        role=ManpowerRoles.Normalize(role);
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
        string? supplierProductSearch=null,string? supplierProductFilter=null,Guid? teamId=null,
        DateTime? fromDate=null,DateTime? toDate=null,Guid? reportId=null,int recordsPage=1) {
        if(!SignedIn)return RedirectToAction("Login");
        if(string.Equals(tab,"approvals",StringComparison.OrdinalIgnoreCase)&&!Admin&&
            !db.Assignments.Any(a=>a.PersonId==UserId&&a.Role=="engineer"&&db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived)))return Denied();
        if(string.Equals(tab,"availability",StringComparison.OrdinalIgnoreCase) &&
            !scheduling.CanViewAvailability(UserId,Admin))return Denied();
        if(string.Equals(tab,"records",StringComparison.OrdinalIgnoreCase)&&!Admin)return Denied();
        if(((tab??"").StartsWith("inventory",StringComparison.OrdinalIgnoreCase)||
            string.Equals(tab,"suppliers",StringComparison.OrdinalIgnoreCase)||
            string.Equals(tab,"worker-rates",StringComparison.OrdinalIgnoreCase))&&!Admin)return Denied();
        if(!ModelState.IsValid&&(Request.Query.ContainsKey("fromDate")||Request.Query.ContainsKey("toDate")) ||
           toDate.HasValue&&(!fromDate.HasValue||toDate.Value.Date<fromDate.Value.Date))
            return BadRequest("Choose a start date and an end date on or after it.");
        var page=await LoadPage(tab??"home",groupId,date,q,month,archived,editItem,inventorySearch,
            supplierId,supplierSearch,supplierStockFilter,supplierProductSearch,supplierProductFilter,teamId,reportId);
        page.ReportFrom=fromDate?.Date;
        if(page.Tab=="home" && page.Admin)
            page.LateAttendanceRequests=await lateAttendance.PendingAsync(HttpContext.RequestAborted);
        page.ReportTo=toDate?.Date;
        if(page.Tab=="records"){
            page.RecordsPage=recordsPage;
            if(reportId.HasValue){
                page.SelectedAttendance=page.Attendance.SingleOrDefault();
                if(page.SelectedAttendance==null)return NotFound("Attendance report not found.");
            }
        }
        return View("Index",page);
    }
    private async Task<ManpowerPage> LoadPage(string tab,Guid? groupId,DateTime? date,string? query,string? month,
        bool archived=false,Guid? editItem=null,string? inventorySearch=null,Guid? supplierId=null,
        string? supplierSearch=null,string? supplierStockFilter=null,string? supplierProductSearch=null,
        string? supplierProductFilter=null,Guid? teamId=null,Guid? reportId=null) {
        var p=new ManpowerPage{Admin=Admin,SiteAdmin=SiteAdmin,UserId=UserId,Tab=(tab??"home").ToLowerInvariant(),SelectedGroupId=groupId,SelectedTeamId=teamId,
            Date=(date??DateTime.Today).Date,Search=query??"",InventoryArchivedView=archived,
            EditInventoryItemId=editItem,InventorySearch=inventorySearch??"",
            SupplierSearch=supplierSearch??"",SupplierStockFilter=NormalizeSupplierFilter(supplierStockFilter),
            SupplierProductSearch=supplierProductSearch??"",SupplierProductFilter=NormalizeSupplierProductFilter(supplierProductFilter)};
        p.People=Admin?await db.People.OrderBy(x=>x.Name).ToListAsync():
            await db.People.Where(x=>x.IsActive&&x.DeletedAtUtc==null).OrderBy(x=>x.Name).ToListAsync();
        p.TeamMembers=await db.TeamMembers.AsNoTracking().Where(m=>Admin||
            db.TeamMembers.Any(t=>t.TeamId==m.TeamId&&t.PersonId==UserId)).ToListAsync();
        p.Teams=Admin?await db.Teams.OrderBy(x=>x.Name).ToListAsync():
            await db.Teams.Where(t=>db.TeamMembers.Any(m=>m.TeamId==t.Id&&m.PersonId==UserId)).ToListAsync();
        p.Assignments=Admin?await db.Assignments.ToListAsync():
            await db.Assignments.Where(a=>a.PersonId==UserId||
                db.Assignments.Any(m=>m.GroupId==a.GroupId&&m.PersonId==UserId)).ToListAsync();
        p.GroupTeams=Admin?await db.GroupTeams.AsNoTracking().ToListAsync():
            await db.GroupTeams.AsNoTracking().Where(link=>
                db.TeamMembers.Any(member=>member.TeamId==link.TeamId&&member.PersonId==UserId))
                .ToListAsync();
        p.Groups=Admin?await db.Groups.Where(g=>!g.IsArchived).OrderBy(g=>g.Name).ToListAsync():
            await db.Groups.Where(g=>!g.IsArchived&&db.Assignments.Any(a=>a.GroupId==g.Id&&a.PersonId==UserId))
                .OrderBy(g=>g.Name).ToListAsync();
        var gids=p.Groups.Select(g=>g.Id).ToList();
        var linkIds=p.GroupTeams.Select(l=>l.Id).ToArray();
        p.TeamRoles=(await ManpowerTeamWorkspaceAccess.RoomRoles(db).Where(r=>linkIds.Contains(r.LinkId)).ToListAsync())
            .ToDictionary(r=>(r.LinkId,r.MemberId),r=>r.Role);
        p.EngineerIds=(await db.Assignments.AsNoTracking().Where(a=>a.Role=="engineer"&&
            db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived)).Select(a=>a.PersonId).Distinct().ToListAsync()).ToHashSet();
        if(p.Tab=="notices")p.SchedulingTeamIds=await scheduling.VisibleNoticeTeamIdsAsync(UserId,Admin,HttpContext.RequestAborted);
        var engineerGroups=p.Assignments.Where(a=>a.PersonId==UserId&&a.Role=="engineer")
            .Select(a=>a.GroupId).ToHashSet();
        var linkedGroups=(await db.GroupTeams.AsNoTracking().Where(l=>gids.Contains(l.GroupId))
            .Select(l=>l.GroupId).Distinct().ToListAsync()).ToHashSet();
        if(!Admin){
            var accessible=p.GroupTeams.Select(l=>l.GroupId).ToHashSet();
            p.Groups.RemoveAll(g=>linkedGroups.Contains(g.Id)&&!accessible.Contains(g.Id));
            gids=p.Groups.Select(g=>g.Id).ToList();
            var visibleMembers=(from l in p.GroupTeams join t in p.TeamMembers on l.TeamId equals t.TeamId
                                select (l.GroupId,t.PersonId)).ToHashSet();
            p.Assignments.RemoveAll(a=>!gids.Contains(a.GroupId)||
                linkedGroups.Contains(a.GroupId)&&!visibleMembers.Contains((a.GroupId,a.PersonId)));
            engineerGroups.IntersectWith(gids);
        }
        var roomTeams=p.GroupTeams.Select(l=>l.TeamId).Distinct().ToList();
        bool RoomVisible(Guid group,Guid? team) => Admin||
            (linkedGroups.Contains(group)?team.HasValue&&p.GroupTeams.Any(l=>l.GroupId==group&&l.TeamId==team):team is null);
        bool ReportVisible(Guid group,Guid? team) => engineerGroups.Contains(group)||RoomVisible(group,team);
        p.Events=await db.Events.Where(e=>gids.Contains(e.GroupId)&&(Admin||
                (e.TeamId.HasValue?roomTeams.Contains(e.TeamId.Value):!linkedGroups.Contains(e.GroupId)))).OrderByDescending(e=>e.CreatedAtUtc).Take(500).ToListAsync();
        p.Complaints=(await db.Complaints.Where(e=>gids.Contains(e.GroupId))
            .OrderByDescending(e=>e.CreatedAtUtc).ToListAsync())
            .Where(e=>ReportVisible(e.GroupId,e.TeamId)).Take(500).ToList();
        p.TeamNotices=await db.TeamNotices.AsNoTracking()
            .Where(n=>gids.Contains(n.GroupId)&&(Admin||roomTeams.Contains(n.TeamId)))
            .OrderByDescending(n=>n.CreatedAtUtc).Take(500).ToListAsync();
        if((groupId??p.Groups.FirstOrDefault()?.Id) is Guid routeGroup&&TeamSupervisor(routeGroup,teamId))
            p.AttendanceRouting=await ManpowerAttendanceRouting.OptionsAsync(db,routeGroup,teamId,UserId,HttpContext.RequestAborted);
        // Load only the selected Team's Work Events. SQL document bytes are
        // intentionally excluded; they are read only via authorized download.
        if(groupId is Guid selectedGroup && teamId is Guid selectedTeam &&
            p.GroupTeams.Any(link=>link.GroupId==selectedGroup&&link.TeamId==selectedTeam)){
            p.WorkEvents=await db.WorkEvents.AsNoTracking()
                .Where(e=>e.GroupId==selectedGroup&&e.TeamId==selectedTeam)
                .OrderByDescending(e=>e.StartDate).Take(300)
                .Select(e=>new MmWorkEvent {
                    Id=e.Id,GroupId=e.GroupId,TeamId=e.TeamId,Title=e.Title,RowVersion=e.RowVersion,
                    Description="",RequiredWorkerCount=e.RequiredWorkerCount,CompletedWorkerCount=e.CompletedWorkerCount,StartDate=e.StartDate,
                    PlannedEndDate=e.PlannedEndDate,EndedAtUtc=e.EndedAtUtc,
                    CreatedAtUtc=e.CreatedAtUtc,CreatedByName=e.CreatedByName,
                    DocumentName=e.DocumentName
                }).ToListAsync();
            if(Admin||Engineer(selectedGroup))await workEventService.LoadProgressAsync(p.WorkEvents);
            var workIds=p.WorkEvents.Select(e=>e.Id).ToArray();
            p.WorkEventMembers=await db.WorkEventMembers.AsNoTracking()
                .Where(m=>workIds.Contains(m.WorkEventId)).ToListAsync();
        }
        if(p.Tab=="approvals"&&!Admin&&engineerGroups.Count>0){
            p.WorkEvents=await db.WorkEvents.AsNoTracking().Where(e=>engineerGroups.Contains(e.GroupId)&&gids.Contains(e.GroupId))
                .OrderByDescending(e=>e.StartDate).Take(300).Select(e=>new MmWorkEvent{
                 Id=e.Id,GroupId=e.GroupId,TeamId=e.TeamId,Title=e.Title,StartDate=e.StartDate,
                 PlannedEndDate=e.PlannedEndDate,EndedAtUtc=e.EndedAtUtc,RequiredWorkerCount=e.RequiredWorkerCount,
                 CompletedWorkerCount=e.CompletedWorkerCount,DocumentName=e.DocumentName,CreatedByName=e.CreatedByName
                }).ToListAsync();
            await workEventService.LoadProgressAsync(p.WorkEvents);
            var eventIds=p.WorkEvents.Select(e=>e.Id).ToArray();
            p.WorkEventMembers=await db.WorkEventMembers.AsNoTracking().Where(m=>eventIds.Contains(m.WorkEventId)).ToListAsync();
        }
        var adminReports=p.Tab=="records"&&reportId is Guid selectedReportId
            ? db.Attendance.Where(a=>a.Id==selectedReportId) : db.Attendance.AsQueryable();
        p.Attendance=Admin?await adminReports.OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc).ToListAsync():
            (await db.Attendance.Where(a=>gids.Contains(a.GroupId))
                .OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc).ToListAsync())
                .Where(a=>ManpowerAttendanceRouting.CanRead(a,Admin,UserId,engineerGroups.Contains(a.GroupId),RoomVisible(a.GroupId,a.TeamId))).ToList();
        var readableReportIds=p.Attendance.Select(a=>a.Id).ToHashSet();
        p.Events=p.Events.Where(ev=>ev.Kind!="attendance"||ev.ReferenceId is Guid refId&&readableReportIds.Contains(refId)).ToList();
        var reportTeamIds=p.Attendance.Select(a=>a.TeamId).Concat(p.Complaints.Select(c=>c.TeamId)).Concat(p.WorkEvents.Select(w=>(Guid?)w.TeamId))
            .OfType<Guid>().Distinct().ToArray();
        p.ReportTeamNames=await db.Teams.AsNoTracking().Where(t=>reportTeamIds.Contains(t.Id))
            .ToDictionaryAsync(t=>t.Id,t=>t.Name);
        var reportIds=p.Attendance.Select(a=>a.Id).ToList();
        p.Lines=await db.AttendanceLines.Where(l=>reportIds.Contains(l.AttendanceId)).ToListAsync();
        p.Approvals=await db.Approvals.Where(a=>reportIds.Contains(a.AttendanceId)).ToListAsync();
        p.Notices=Admin?await db.WorkNotices.OrderByDescending(n=>n.WorkDate).ToListAsync():
            await db.WorkNotices.Where(n=>n.AuthorId==UserId||
                db.WorkNoticeMembers.Any(m=>m.NoticeId==n.Id&&m.PersonId==UserId))
                .OrderByDescending(n=>n.WorkDate).ToListAsync();
        var notices=p.Notices.Select(n=>n.Id).ToList();
        p.NoticeMembers=await db.WorkNoticeMembers.Where(m=>notices.Contains(m.NoticeId)).ToListAsync();
        if(p.Tab=="teams"&&Admin)
            p.PermanentWorkers=await db.PermanentWorkers.AsNoTracking()
                .Where(w=>w.ReleasedAtUtc==null).ToListAsync(HttpContext.RequestAborted);
        if(p.Tab=="notices"&&permanentWork.CanSchedule(UserId,Admin)) {
            p.PermanentWorkers=await permanentWork.VisiblePermanentAsync(UserId,Admin,HttpContext.RequestAborted);
            p.PermanentRequests=await permanentWork.VisibleRequestsAsync(UserId,Admin,HttpContext.RequestAborted);
        }
        if(p.Tab is "home" or "appeals")
            p.Appeals=await scheduling.AppealsAsync(UserId,Admin,HttpContext.RequestAborted);
        if(p.Tab=="availability")
            p.Availability=await scheduling.AvailabilityAsync(UserId,Admin,p.Date,HttpContext.RequestAborted);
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
        if(p.SelectedTeamId is Guid target &&
            (p.SelectedGroupId is not Guid g ||
                !p.GroupTeams.Any(link=>link.GroupId==g&&link.TeamId==target)))
            p.SelectedTeamId=null;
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
    [HttpPost("worker-rates/save")]
    public async Task<IActionResult> SaveWorkerRate(Guid id,decimal? hourlyRate) {
        if(!Admin)return Denied();
        var worker=await db.People.FindAsync(id);
        if(worker==null||worker.DeletedAtUtc!=null||worker.IsManpowerAdmin||
            !ManpowerRoles.IsPaidWorkerRole(worker.RequestedRole)||
            await db.Assignments.AnyAsync(a=>a.PersonId==id&&a.Role=="engineer"&&
                db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived)))return NotFound();
        if(hourlyRate is null or <0 or >1000000 ||
            decimal.Round(hourlyRate.Value,2)!=hourlyRate.Value) {
            TempData["Error"]="Enter a valid hourly rate between 0 and 1,000,000 BDT, using up to two decimal places.";
            return Back("worker-rates");
        }
        var rate=hourlyRate.Value;
        var previousRate=worker.HourlyRate;
        if(previousRate==rate) {
            TempData["Success"]="The hourly rate is already up to date.";
            return Back("worker-rates");
        }
        worker.HourlyRate=rate;
        await db.SaveChangesAsync();
        var rateText=rate.ToString("N2",CultureInfo.InvariantCulture);
        await notifications.PublishSystemEventAsync("Hourly rate updated",
            $"Your hourly rate was updated to BDT {rateText} per hour. The new rate applies to future attendance records.",
            "operations","normal",UserId,ActorName,[worker.Id],ct:HttpContext.RequestAborted);
        await notifications.PublishToAdminsAsync("Worker rate updated",
            $"{ActorName} updated the hourly rate for {worker.Name} to BDT {rateText}.",
            "operations","normal",UserId,ActorName,ct:HttpContext.RequestAborted);
        TempData["Success"]="Worker rate saved. It applies to future attendance; saved historical rates remain unchanged.";
        return Back("worker-rates");
    }
    [HttpPost("workers/save")]
    public async Task<IActionResult> SaveWorker(Guid? id,string name,string username,decimal? hourlyRate,string? password,string? requestedRole,string? returnTab) {
        if(!Admin)return Denied();
        if(requestedRole!=null)requestedRole=ManpowerRoles.Normalize(requestedRole);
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
        if(!created&&previousRole!=worker.RequestedRole)
            await groupTeamService.RefreshProfileAsync(worker.Id,UserId,ActorName,HttpContext.RequestAborted);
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
        requestedRole=ManpowerRoles.Normalize(requestedRole);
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
        if(worker.IsActive!=active || !string.IsNullOrEmpty(password)){
            var sessions=await db.ApiSessions.Where(x=>x.PersonId==id&&x.RevokedAtUtc==null).ToListAsync();
            foreach(var session in sessions)session.RevokedAtUtc=DateTime.UtcNow;
        }
        worker.IsActive=active;
        if(!string.IsNullOrEmpty(password))
            worker.PasswordHash=Hasher.HashPassword(worker,password);
        await db.SaveChangesAsync();
        if(wasActive!=worker.IsActive||previousRequestedRole!=worker.RequestedRole)
            await groupTeamService.RefreshProfileAsync(worker.Id,UserId,ActorName,HttpContext.RequestAborted);
        var accountChanges=new List<string>();
        if(!wasActive&&active)accountChanges.Add("restored your account access");
        if(previousName!=worker.Name||previousUsername!=worker.Username)accountChanges.Add("updated your profile or login details");
        if(!string.Equals(previousRequestedRole,requestedRole,StringComparison.OrdinalIgnoreCase))
            accountChanges.Add($"updated your requested {ManpowerRoles.Label(requestedRole)} role");
        if(previousHourlyRate!=hourlyRate)accountChanges.Add("updated your hourly rate");
        if(passwordChanged)accountChanges.Add("reset your sign-in credentials");
        if(UserId!=id&&active&&accountChanges.Count>0)
            await notifications.PublishSystemEventAsync("Account details updated",
                $"An administrator {string.Join(" and ",accountChanges)}. Group permissions still depend on your team assignment.",
                "operations","normal",UserId,ActorName,[id],ct:HttpContext.RequestAborted);
        if(wasActive&&!active)
            await notifications.PublishToAdminsAsync("Worker account deactivated",
                $"{worker.Name}'s account was deactivated by {ActorName}.","operations","important",
                UserId,ActorName,ct:HttpContext.RequestAborted);
        else if(accountChanges.Count>0)
            await notifications.PublishToAdminsAsync("Worker account updated",
                $"{ActorName} {string.Join(" and ",accountChanges)} for {worker.Name}.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
        TempData["Success"]="User details and access updated.";
        return Back("users");
    }
    // Permanently remove the account and access links; retain business history.
    [HttpPost("users/delete")]
    public async Task<IActionResult> DeleteUser(Guid id,string confirmation) {
        if(!Admin)return Denied();
        var worker=await db.People.FindAsync(id);
        if(worker==null)return NotFound();
        if(worker.IsManpowerAdmin || UserId==id) {
            TempData["Error"]="Administrator accounts cannot be permanently deleted.";
            return Back("users");
        }
        if(!string.Equals((confirmation??"").Trim(),worker.Username,StringComparison.OrdinalIgnoreCase)){
            TempData["Error"]="Confirm deletion by entering the exact username.";
            return Back("users");
        }
        var deletedName=worker.Name;
        await ManpowerUserDeletion.DeleteAsync(db,worker,HttpContext.RequestAborted);
        await notifications.PublishToAdminsAsync("Worker account permanently deleted",
            $"{ActorName} permanently deleted {deletedName}'s account and sign-in access.","operations","important",
            UserId,ActorName,ct:HttpContext.RequestAborted);
        TempData["Success"]="User account permanently deleted. Historical attendance and payroll records were preserved.";
        return Back("users");
    }
    [HttpPost("users/assign")]
    public async Task<IActionResult> AssignUser(Guid id,Guid teamId,Guid groupId,string role) {
        if(!Admin)return Denied();
        role=ManpowerRoles.Normalize(role);
        if(!ManpowerRoles.IsWorkerRole(role))return BadRequest("Invalid team role.");
        if(!await db.People.AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null) ||
           !await db.Teams.AnyAsync(t=>t.Id==teamId) ||
           !await db.Groups.AnyAsync(g=>g.Id==groupId&&!g.IsArchived)){
            TempData["Error"]="Select an active worker, a team and a group.";
            return Back("users");
        }
        var team=await db.Teams.FindAsync(teamId);
        var group=await db.Groups.FindAsync(groupId);
        var workerName=await db.People.Where(p=>p.Id==id).Select(p=>p.Name).FirstOrDefaultAsync()??"A worker";
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        bool accessChanged;
        try {
            accessChanged=await groupTeamService.AssignUserAsync(id,teamId,groupId,role,UserId,ActorName,HttpContext.RequestAborted);
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
            return Back("users");
        }
        if(accessChanged)
            await notifications.EnqueueSystemEventAsync("Your account is approved",
                $"An administrator assigned you to {team?.Name??"a team"} and {group?.Name??"a group"} as {ManpowerRoles.Label(role)}. Your group access is now active.",
                "operations","important",UserId,ActorName,[id],groupId,HttpContext.RequestAborted);
        if(accessChanged)
            await notifications.EnqueueForAdminsAsync("Worker access approved",
                $"{ActorName} assigned {workerName} to {team?.Name??"a team"} and {group?.Name??"a group"} as {ManpowerRoles.Label(role)}.",
                "operations","normal",UserId,ActorName,groupId,HttpContext.RequestAborted);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        TempData["Success"]="Saved the selected team’s "+ManpowerRoles.Label(role)+" permissions.";
        return Back("users");
    }
    // Only the original corporate administrator may grant or revoke the global
    // Manpower Admin role. A self-registered user can never promote themselves.
    [HttpPost("accounts/admin-role")]
    public async Task<IActionResult> SetAdminRole(Guid id, bool enabled) {
        if(!SiteAdmin)return Denied();
        var worker=await db.People.FindAsync(id);
        if(worker==null||worker.DeletedAtUtc!=null)return NotFound();
        if(enabled&&(!worker.IsActive||string.IsNullOrWhiteSpace(worker.PasswordHash)))
            return BadRequest("An active worker with a password is required.");
        var wasAdmin=worker.IsManpowerAdmin;
        worker.IsManpowerAdmin=enabled;
        if(!enabled){
            var sessions=await db.ApiSessions.Where(x=>x.PersonId==id&&x.RevokedAtUtc==null).ToListAsync();
            foreach(var session in sessions)session.RevokedAtUtc=DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        if(wasAdmin!=enabled){
            await groupTeamService.RefreshProfileAsync(worker.Id,UserId,ActorName,HttpContext.RequestAborted);
            var status=enabled?"granted":"revoked";
            await notifications.PublishSystemEventAsync("Manpower administrator access changed",
                $"Manpower administrator access was {status} for your account.","operations","important",
                UserId,ActorName,[worker.Id],ct:HttpContext.RequestAborted);
            var otherAdmins=await notifications.GetActiveAdminIdsAsync(worker.Id,HttpContext.RequestAborted);
            await notifications.PublishSystemEventAsync("Administrator access changed",
                $"{worker.Name}'s Manpower administrator access was {status} by {ActorName}.",
                "operations","important",UserId,ActorName,otherAdmins,ct:HttpContext.RequestAborted);
        }
        TempData["Success"]=enabled?"Manpower admin access granted.":"Manpower admin access revoked.";
        return Back("accounts");
    }
    [HttpPost("teams/save")]
    public async Task<IActionResult> SaveTeam(Guid? id,string name,string? description,
        Guid[]? members,Guid[]? permanentMembers,Guid? permanentEngineerId,
        bool permanentSelectionProvided=false,Guid? teamEngineerId=null){
        if(!Admin)return Denied();
        if(string.IsNullOrWhiteSpace(name)||name.Length>140)return BadRequest("Enter a team name.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,HttpContext.RequestAborted);
        var team=id!=null?await db.Teams.FindAsync(id.Value):null;
        if(id!=null&&team==null)return NotFound();
        var created=team==null;
        if(team==null){team=new MmTeam();db.Teams.Add(team);}
        team.Name=name.Trim();team.Description=(description??"").Trim()[..Math.Min((description??"").Trim().Length,1000)];
        if(Request.Form["teamEngineerId"].Count>1||ModelState.TryGetValue(nameof(teamEngineerId),out var field)&&field.Errors.Count>0){
            TempData["Error"]="Select one engineer or leave the team unassigned.";
            return Back("teams");
        }
        var users=(members??[]).Concat(teamEngineerId is Guid engineer?new[]{engineer}:Array.Empty<Guid>()).Distinct().ToArray();
        if(users.Length>0&&await db.People.CountAsync(p=>users.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null)!=users.Length)
            return BadRequest("Team contains unknown or inactive members.");
        var current=await db.TeamMembers.Where(x=>x.TeamId==team.Id).ToListAsync();
        var removedIds=current.Where(x=>!users.Contains(x.PersonId)).Select(x=>x.PersonId).Distinct().ToArray();
        var addedIds=users.Where(member=>current.All(x=>x.PersonId!=member)).ToArray();
        db.TeamMembers.RemoveRange(current.Where(x=>!users.Contains(x.PersonId)));
        foreach(var member in addedIds)
            db.TeamMembers.Add(new MmTeamMember{TeamId=team.Id,PersonId=member});
        try {
            await teamPermanence.SyncAsync(team,users,
                permanentSelectionProvided?(permanentMembers??[]):null,
                teamEngineerId??permanentEngineerId,UserId,HttpContext.RequestAborted);
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
            return Back("teams");
        }
        var actorRecipients=addedIds.Where(personId=>personId!=UserId).ToArray();
        if(actorRecipients.Length>0)
            await notifications.EnqueueSystemEventAsync("Added to a team",
                $"You were added to the {team.Name} team.","operations","normal",
                UserId,ActorName,actorRecipients,ct:HttpContext.RequestAborted);
        var removedRecipients=removedIds.Where(personId=>personId!=UserId).ToArray();
        if(removedRecipients.Length>0)
            await notifications.EnqueueSystemEventAsync("Removed from a team",
                $"You were removed from the {team.Name} team.","operations","important",
                UserId,ActorName,removedRecipients,ct:HttpContext.RequestAborted);
        if(created)
            await notifications.EnqueueForAdminsAsync("New team created",
                $"{ActorName} created the {team.Name} team.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
        await db.SaveChangesAsync();
        await groupTeamService.RefreshTeamAsync(team.Id,UserId,ActorName,HttpContext.RequestAborted);
        await tx.CommitAsync(HttpContext.RequestAborted);
        TempData["Success"]="Team saved with updated permanent-worker assignments.";
        return Back("teams");
    }
    [HttpPost("teams/delete")]
    public async Task<IActionResult> DeleteTeam(Guid id) {
        if(!Admin)return Denied();
        var t=await db.Teams.FindAsync(id);if(t==null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,HttpContext.RequestAborted);
        await teamPermanence.ReleaseForDeletedTeamAsync(id,UserId,HttpContext.RequestAborted);
        await hardDelete.DeleteTeamWorkspacesAsync(id,HttpContext.RequestAborted);
        await groupTeamService.RemoveDeletedTeamAsync(id,UserId,ActorName,HttpContext.RequestAborted);
        var members=await db.TeamMembers.Where(x=>x.TeamId==id).Select(x=>x.PersonId).Distinct().ToListAsync();
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(x=>x.TeamId==id));
        var recipients=members.Where(personId=>personId!=UserId)
            .Concat(await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("Team removed",
            $"The {t.Name} team was removed by {ActorName}. Contact an administrator if this changes your work access.",
            "operations","important",UserId,ActorName,recipients,ct:HttpContext.RequestAborted);
        db.Teams.Remove(t);await db.SaveChangesAsync();
        await tx.CommitAsync(HttpContext.RequestAborted);return Back("teams");
    }
    [HttpPost("groups/save")]
    [RequestSizeLimit(8*1024*1024)]
    public async Task<IActionResult> SaveGroup(Guid? id,string name,string? description,IFormFile? image) {
        if(!Admin)return Denied();
        if(string.IsNullOrWhiteSpace(name)||name.Length>140)return BadRequest("Group name is required.");
        var g=id!=null?await db.Groups.FindAsync(id.Value):null;
        if(id!=null&&g==null)return NotFound();
        var created=g==null;
        if(g==null){g=new MmGroup();db.Groups.Add(g);}
        g.Name=name.Trim();g.Description=(description??"").Trim()[..Math.Min((description??"").Trim().Length,1000)];
        if(image is {Length:>0}) {
            if(ManagedUploads.ImageError(image)!=null)
                return BadRequest("Group image must be JPG, PNG or WEBP, maximum 5MB.");
            var ext=image.ContentType switch {"image/jpeg"=>".jpg","image/png"=>".png",_=>".webp"};
            var baseDir=Path.Combine(reader.EvidenceRoot,"groups");Directory.CreateDirectory(baseDir);
            var fileName=Guid.NewGuid().ToString("N")+ext;
            await using var file=System.IO.File.Create(Path.Combine(baseDir,fileName));
            await image.CopyToAsync(file);
            g.ImagePath=fileName;
        }
        if(created)
            await notifications.EnqueueForAdminsAsync("New group workspace",
                $"{ActorName} created the {g.Name} group workspace.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
        await db.SaveChangesAsync();return Back("groups",g.Id);
    }
    [HttpPost("groups/archive")]
    public IActionResult ArchiveGroup(Guid id) =>
        StatusCode(410,"Archiving is disabled. Administrators must use confirmed permanent deletion.");

    [HttpPost("groups/assign")]
    public async Task<IActionResult> Assign(Guid groupId,Guid? personId,Guid[]? personIds,string role,DateTime assignedOn) {
        if(!Admin)return Denied();
        if(!new[]{"supervisor","engineer","member"}.Contains(role))return BadRequest("Invalid group role.");
        var group=await db.Groups.SingleOrDefaultAsync(g=>g.Id==groupId&&!g.IsArchived);
        if(group is null)return NotFound();
        if(await db.GroupTeams.AnyAsync(x=>x.GroupId==groupId))
            return Conflict("Manage linked teams instead of individual workers.");
        var ids=(personIds??[]).Concat(personId.HasValue?new[]{personId.Value}:Array.Empty<Guid>())
            .Distinct().ToArray();
        if(ids.Length==0)return BadRequest("Choose at least one team member.");
        if(await db.TeamMembers.Where(t=>ids.Contains(t.PersonId)).Select(t=>t.PersonId)
            .Distinct().CountAsync()!=ids.Length)return BadRequest("Every assigned member must first belong to a team.");
        var current=await db.Assignments.Where(a=>a.GroupId==groupId&&ids.Contains(a.PersonId)).ToListAsync();
        var changedIds=new List<Guid>();
        foreach(var id in ids){
            var existing=current.FirstOrDefault(a=>a.PersonId==id);
            if(existing==null)db.Assignments.Add(new MmAssignment{GroupId=groupId,PersonId=id,
                Role=role,AssignedOn=assignedOn.Date});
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
        if(await db.GroupTeams.AnyAsync(x=>x.GroupId==groupId))
            return Conflict("Remove the linked team, not an individual group member.");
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
    public async Task<IActionResult> Message(Guid groupId,Guid? teamId,string text) {
        if(!TeamAccess(groupId,teamId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Message must be 1–3000 characters.");
        var entry=new MmEvent{GroupId=groupId,TeamId=teamId,AuthorId=UserId,Kind="chat",Text=text.Trim()};
        db.Events.Add(entry);
        await db.SaveChangesAsync();
        // JavaScript-enhanced CRM chat needs a confirmation from the database.
        // Ordinary form submissions retain the existing redirect behavior.
        if(Request.Headers.Accept.ToString().Contains("application/json",StringComparison.OrdinalIgnoreCase))
            return Json(new{entry.Id,entry.Kind,entry.Text,entry.CreatedAtUtc,Author=ActorName});
        return Back("groups",groupId,teamId);
    }
    [HttpPost("groups/complaint")]
    public async Task<IActionResult> Complaint(Guid groupId,Guid? teamId,string text) {
        if(!TeamEngineer(groupId,teamId))return Denied();
        if(string.IsNullOrWhiteSpace(text)||text.Length>3000)return BadRequest("Complaint must be 1–3000 characters.");
        var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync()??"a group";
        var c=new MmComplaint{GroupId=groupId,TeamId=teamId,AuthorId=UserId!.Value,Text=text.Trim()};
        db.Complaints.Add(c);
        db.Events.Add(new MmEvent{GroupId=groupId,TeamId=teamId,AuthorId=UserId,Kind="complaint",Text=c.Text,ReferenceId=c.Id});
        var supervisors=ManpowerTeamWorkspaceAccess.MemberIdsForRole(db,groupId,teamId,"supervisor",UserId);
        var groupEngineers=await db.Assignments.AsNoTracking().Where(a=>a.GroupId==groupId&&a.Role=="engineer"&&a.PersonId!=UserId)
            .Select(a=>a.PersonId).ToArrayAsync();
        var admins=await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted);
        var summary=c.Text.Length>220?c.Text[..220]+"…":c.Text;
        await notifications.EnqueueSystemEventAsync("New issue reported",
            $"{ActorName} reported an issue in {groupName}: {summary}","safety","important",
            UserId,ActorName,supervisors.Concat(admins),groupId,HttpContext.RequestAborted,teamId);
        await notifications.EnqueueSystemEventAsync("Group issue report",
            $"{ActorName} reported an issue in {groupName}: {summary}","safety","important",
            UserId,ActorName,groupEngineers.Except(supervisors).Except(admins),groupId,HttpContext.RequestAborted);
        await db.SaveChangesAsync();return Back("groups",groupId,teamId);
    }
    [HttpPost("groups/complaint-status")]
    public async Task<IActionResult> ComplaintStatus(Guid groupId,Guid? teamId,Guid complaintId,string status) {
        if(!TeamSupervisor(groupId,teamId))return Denied();
        if(!new[]{"Open","Under Review","Resolved"}.Contains(status))return BadRequest();
        var c=await db.Complaints.SingleOrDefaultAsync(x=>x.Id==complaintId&&x.GroupId==groupId&&x.TeamId==teamId);
        if(c==null)return NotFound();
        var priorStatus=c.Status;
        c.Status=status;
        if(!string.Equals(priorStatus,status,StringComparison.OrdinalIgnoreCase)&&c.AuthorId!=UserId){
            var groupName=await db.Groups.Where(g=>g.Id==groupId).Select(g=>g.Name).FirstOrDefaultAsync()??"your group";
            await notifications.EnqueueSystemEventAsync("Issue status updated",
                $"Your issue in {groupName} is now {status}.","operations",
                status=="Resolved"?"important":"normal",UserId,ActorName,[c.AuthorId],groupId,HttpContext.RequestAborted,teamId);
        }
        await db.SaveChangesAsync();return Back("groups",groupId,teamId);
    }
    [HttpPost("notices/save")]
    public async Task<IActionResult> Notice(string company,string location,DateTime workDate,
        string reportingTime,string? instructions,Guid[]? members,Guid? teamId,
        Guid[]? permanentMembers) {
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
        try {
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await scheduling.CheckNoticeAsync(UserId,Admin,teamId,workDate,workers,
            company,location,HttpContext.RequestAborted);
        await permanentWork.ApplyNoticePermissionsAsync(UserId,Admin,teamId,workDate,
            workers,(permanentMembers??[]).Distinct().ToArray(),company,location,HttpContext.RequestAborted);
        var n=new MmWorkNotice{AuthorId=UserId,AuthorName=ActorName,TeamId=teamId,Company=company.Trim(),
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
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Success"]="Work notice published and the selected workers marked unavailable on "+workDate.ToString("dd MMM yyyy")+".";
        return Back("notices");
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
            return Back("notices");
        }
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
    public async Task<IActionResult> ScanPreview(Guid groupId,Guid? teamId,IFormFile? permit,CancellationToken ct){
        if(!TeamSupervisor(groupId,teamId))return Denied();
        if(permit==null)return BadRequest(new{error="Choose a Work Permit photo first."});
        ManpowerPermitReader.Scan? scan=null;
        try{
            scan=await reader.ReadAndStoreAsync(permit,ct);
            return Json(new{code=scan.Code,valid=true,
                instructions="Check the five-digit code against the printed document before publishing."});
        }catch(InvalidOperationException e){return BadRequest(new{error=e.Message});}
        finally{if(scan!=null)reader.Remove(scan.PrivateFileName);}
    }

    [HttpGet("attendance/late-requests")]
    public async Task<IActionResult> LateAttendanceQueue(CancellationToken ct)
    {
        if(!Admin)return Denied();
        return PartialView("_LateAttendanceRequests", await lateAttendance.PendingAsync(ct));
    }

    [HttpPost("attendance/late-requests")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> RequestLateAttendance([FromForm] Guid groupId,
        [FromForm] Guid? teamId, [FromForm] DateTime workDate, CancellationToken ct)
    {
        if (Admin || UserId is not Guid publisher || !TeamSupervisor(groupId,teamId)) return Denied();
        if (!ModelState.IsValid || !ManpowerAttendanceDeadline.Valid(workDate)) return BadRequest("Invalid work date.");
        var gate = await lateAttendance.RequestAsync(groupId,teamId,workDate,publisher,ActorName,ct);
        if (gate.Status == "forbidden") return Denied();
        return Json(gate);
    }

    [HttpPost("attendance/late-requests/{id:guid}/decide")]
    public async Task<IActionResult> DecideLateAttendance([FromRoute] Guid id,
        [FromForm] string? decision, CancellationToken ct)
    {
        if (!Admin) return Denied();
        if (decision is not ("approve" or "decline")) return BadRequest("Choose Approve or Decline.");
        var approve = decision == "approve";
        if (await lateAttendance.DecideAsync(id,approve,UserId,ActorName,ct))
            TempData["Success"] = approve ? "Approved. The requester can now publish once." : "Request declined. The requester has been notified.";
        else TempData["Error"] = "This request is no longer pending or the supervisor no longer has access.";
        return Back();
    }

    [HttpGet("attendance/published")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> AttendancePublished(Guid groupId, Guid? teamId, DateTime workDate, CancellationToken ct)
    {
        if (!TeamSupervisor(groupId, teamId)) return Denied();
        if (!ModelState.IsValid || !ManpowerAttendanceDeadline.Valid(workDate)) return BadRequest("Invalid work date.");
        return Json(await lateAttendance.CheckAsync(groupId, teamId, workDate, UserId, Admin, ct));
    }

    [HttpPost("attendance/publish")]
    [RequestSizeLimit(22 * 1024 * 1024)]
    public async Task<IActionResult> Publish(
    Guid groupId,
    Guid? teamId,
    DateTime workDate,
    IFormFile? permit,
    string? confirmedCode,
    Guid? workEventId,
    string? workedUnderCompany,
    Guid? reviewEngineerId,
    string? workplace,
    CancellationToken cancellationToken)
    {
        if (!TeamSupervisor(groupId, teamId))
            return Denied();

        if (!ManpowerAttendanceDeadline.Valid(workDate))
            return BadRequest("Invalid work date.");

        var group = await db.Groups.SingleOrDefaultAsync(
            g => g.Id == groupId && !g.IsArchived,
            cancellationToken);

        if (group == null)
            return NotFound();

        var personIds = await ManpowerAttendanceRouting.WorkerIdsAsync(db, groupId, teamId, cancellationToken);
        if (personIds.Length == 0)
            return BadRequest("Assign a worker or supervisor before publishing attendance.");

        if(!Admin && !string.IsNullOrWhiteSpace(workplace))return Denied();
        if(workplace?.Length>250)return BadRequest("Workplace must be at most 250 characters.");
        var gate = await lateAttendance.CheckAsync(groupId,teamId,workDate,UserId,Admin,cancellationToken);
        if (gate.Published) return Conflict(ManpowerAttendancePublication.DuplicateMessage(workDate));
        if (!gate.CanPublish) return StatusCode(423, ManpowerLateAttendanceService.LockedMessage);

        bool hasPhoto = permit != null && permit.Length > 0;
        bool hasCode = !string.IsNullOrWhiteSpace(confirmedCode);

        if (!hasPhoto && !hasCode)
            return BadRequest(
                "Enter a permit number or upload a permit photo.");

        if (hasCode &&
            !System.Text.RegularExpressions.Regex.IsMatch(
                confirmedCode!.Trim(), @"^[0-9]{5}$"))
        {
            return BadRequest(
                "Enter a valid five-digit permit number.");
        }

        var entries =
            new Dictionary<Guid, (bool Present, decimal Hours)>();

        foreach (var personId in personIds)
        {
            var key = personId.ToString("N");

            // A checkbox is followed by a hidden fallback so an unchecked
            // worker is explicitly absent. A missing row still fails validation.
            var values = Request.Form["attendance_" + key];
            var status = values.Count==2 && values[0]=="present" && values[1]=="absent"
                ? "present" : values.ToString();

            if (status == "absent")
            {
                entries.Add(personId, (false, 0m));
                continue;
            }
            if (status != "present")
                return BadRequest("Select Present or Absent for each worker.");
            var extra = Request.Form["overtime_" + key].ToString();
            if (!decimal.TryParse(string.IsNullOrWhiteSpace(extra) ? "0" : extra, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var overtime) ||
                !ManpowerAttendanceHours.TryTotal(true, 8m, overtime, out var total))
                return BadRequest("Enter 0–16 hours of overtime in half-hour increments.");
            entries.Add(personId, (true, total));
        }

        ManpowerPermitReader.Scan? scan = null;
        bool committed = false;

        try
        {
            if (hasPhoto)
            {
                scan = await reader.ReadAndStoreAsync(
                    permit!,
                    cancellationToken);

                if (hasCode &&
                    scan.Code != confirmedCode!.Trim())
                {
                    return BadRequest(
                        "The entered permit number does not " +
                        "match the uploaded permit photo.");
                }
            }
            else
            {
                scan = new ManpowerPermitReader.Scan(
                    confirmedCode!.Trim(),
                    "",
                    DateTime.UtcNow);
            }

            await using var transaction =
                await db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

            if (await ManpowerAttendancePublication.ExistsAsync(db, groupId, teamId, workDate, cancellationToken, lockForPublish: true))
                return Conflict(ManpowerAttendancePublication.DuplicateMessage(workDate));

            // Company and engineer are independently optional.

            var options =
                await ManpowerAttendanceRouting.OptionsAsync(
                    db,
                    groupId,
                    teamId,
                    UserId,
                    cancellationToken);

            if (!options.WorkerIds.ToHashSet().SetEquals(personIds))
                return BadRequest("The team changed. Refresh the attendance list and try again.");
            var route = ManpowerAttendanceRouting.Resolve(options, workedUnderCompany, reviewEngineerId);
            if (route == null)
                return BadRequest("The selected company or engineer is no longer available.");
            var (companyName, selectedEngineer) = route.Value;
            bool requiresEngineerApproval = selectedEngineer != null;
            string reportOwner = selectedEngineer?.Name ?? "Cytech";

            // Work Event remains optional.

            if (workEventId is Guid eventId &&
                !await workEventService.IsValidAttendanceEventAsync(
                    eventId,
                    groupId,
                    teamId,
                    workDate,
                    cancellationToken))
            {
                return BadRequest(
                    "Choose an active Work Event in this Team " +
                    "on the attendance date.");
            }

            var policy = await db.Settings.FindAsync(
                [1],
                cancellationToken);

            // Create the attendance report.

            var report = new MmAttendance
            {
                GroupId = groupId,
                TeamId = teamId,
                WorkEventId = workEventId,

                WorkedUnderCompany = companyName,
                Workplace = workplace?.Trim(),
                AutoCreditWorkEvents = !workEventId.HasValue,

                ReviewEngineerId = selectedEngineer?.Id,
                ReviewEngineerName = reportOwner,

                GroupName = group.Name,

                PublishedById = UserId,
                PublisherName = ActorName,

                WorkDate = workDate.Date,

                PermitCode = scan.Code,
                PermitPhotoPath = scan.PrivateFileName,
                ScannedAtUtc = scan.ScannedAtUtc,

                OvertimeMultiplier =
                    policy?.OvertimeMultiplier ?? 1m
            };

            db.Attendance.Add(report);

            var people = await db.People
                .Where(p => personIds.Contains(p.Id))
                .ToDictionaryAsync(
                    p => p.Id,
                    cancellationToken);

            foreach (var personId in personIds)
            {
                if (!people.TryGetValue(
                    personId,
                    out var person))
                {
                    throw new InvalidOperationException(
                        "Group member is missing.");
                }

                var entry = entries[person.Id];

                db.AttendanceLines.Add(
                    new MmAttendanceLine
                    {
                        AttendanceId = report.Id,
                        PersonId = person.Id,
                        PersonName = person.Name,
                        Present = entry.Present,
                        Hours = entry.Hours,
                        RateSnapshot = person.HourlyRate
                    });
            }

            // Create the attendance event.

            db.Events.Add(new MmEvent
            {
                GroupId = groupId,
                TeamId = teamId,
                AuthorId = UserId,
                Kind = "attendance",
                ReferenceId = report.Id,

                Text = requiresEngineerApproval
                    ? $"Attendance published under " +
                      $"{reportOwner} - PTW {scan.Code}"
                    : $"Attendance published under " +
                      $"Cytech - PTW {scan.Code}"
            });

            // Notify the engineer ONLY when selected.

            if (selectedEngineer != null)
            {
                await notifications.EnqueueSystemEventAsync(
                    "Attendance review required",

                    $"Attendance for {companyName} on " +
                    $"{workDate:dd MMM yyyy} is waiting " +
                    "for your engineer review.",

                    "operations",
                    "important",
                    UserId,
                    ActorName,
                    [selectedEngineer.Id],
                    groupId,
                    cancellationToken, teamId);
            }

            // Notify Admin in both cases.

            await notifications.EnqueueForAdminsAsync(

                requiresEngineerApproval
                    ? "Attendance published for review"
                    : "Cytech attendance published",

                requiresEngineerApproval
                    ? $"{ActorName} submitted attendance " +
                      $"for {companyName} to {reportOwner}."
                    : $"{ActorName} published attendance " +
                      $"under Cytech for {companyName}.",

                "operations",
                "important",
                UserId,
                ActorName,
                groupId,
                cancellationToken,
                teamId);

            if (!await lateAttendance.AuthorizePublicationAsync(groupId,teamId,workDate,UserId,Admin,cancellationToken))
                return StatusCode(423, ManpowerLateAttendanceService.LockedMessage);
            await db.SaveChangesAsync(cancellationToken);
            if (!requiresEngineerApproval)
                await workEventService.TryAutoCompleteAsync(report, UserId, ActorName, cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            committed = true;

            TempData["Success"] = requiresEngineerApproval

                ? $"Attendance successfully published under " +
                  $"{reportOwner}. Waiting for engineer approval."

                : "Attendance successfully published under Cytech.";

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                return Json(new { redirect = Url.Action(nameof(Index), new { tab = "groups", groupId, teamId }) + "#mm-attendance" });

            return Back("groups", groupId, teamId);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException
            or DbUpdateException
            or IOException)
        {
            logger.LogWarning(
                ex,
                "Manpower attendance publication failed");

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                return BadRequest("Attendance could not be saved. Check the permit and group, then try again.");
            TempData["Error"] = ex.Message;

            return Back("groups", groupId, teamId);
        }
        finally
        {
            if (!committed &&
                scan != null &&
                !string.IsNullOrWhiteSpace(scan.PrivateFileName))
            {
                reader.Remove(scan.PrivateFileName);
            }
        }
    }
    [HttpPost("attendance/approve")]
    public async Task<IActionResult> Approve(Guid reportId) {
        var report=await db.Attendance.FindAsync(reportId);
        if(report==null)return NotFound();
        if(Admin||UserId==null||report.IsSuperseded||report.PublishedById==UserId||
           !await db.Groups.AnyAsync(g=>g.Id==report.GroupId&&!g.IsArchived)||
           !ManpowerAttendanceRouting.CanReview(report,UserId,Engineer(report.GroupId)))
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
        if(report.ReviewEngineerId==null)approvalRecipients.AddRange(ManpowerTeamWorkspaceAccess.MemberIdsForRole(
            db,report.GroupId,report.TeamId,"supervisor",UserId));
        approvalRecipients.AddRange(await notifications.GetActiveAdminIdsAsync(UserId,HttpContext.RequestAborted));
        await notifications.EnqueueSystemEventAsync("Attendance approved",
            $"{ActorName} approved attendance for {groupName} on {report.WorkDate:dd MMM yyyy}.",
            "operations","normal",UserId,ActorName,approvalRecipients,report.GroupId,HttpContext.RequestAborted,report.TeamId);
        try{await db.SaveChangesAsync();await workEventService.TryAutoCompleteAsync(report,UserId,ActorName,HttpContext.RequestAborted);await tx.CommitAsync();}
        catch(DbUpdateException){return Conflict("This approval has already been recorded.");}
        TempData["Success"]="Attendance approved. Your name now appears on the official notice.";
        return Back("approvals");
    }
    [HttpPost("attendance/{id:guid}/delete")]
    public async Task<IActionResult> DeleteAttendance([FromRoute] Guid id,[FromForm] Guid? confirmation,
        [FromForm] Guid? groupId,[FromForm] string? q,[FromForm] DateTime? fromDate,
        [FromForm] DateTime? toDate,[FromForm] int recordsPage=1,CancellationToken ct=default) {
        if(!Admin)return Denied();
        if(!ModelState.IsValid||id==Guid.Empty||confirmation!=id)
            return BadRequest("Confirm the attendance report you want to delete.");
        if(!await hardDelete.DeleteAttendanceReportAsync(id,ct))
            return NotFound("Attendance report not found.");
        TempData["Success"]="Attendance report deleted.";
        return RedirectToAction(nameof(Index),new {
            tab="records",groupId,q,recordsPage,
            fromDate=fromDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
            toDate=toDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)
        });
    }

    [HttpGet("attendance/{id:guid}/permit")]
    public async Task<IActionResult> Permit(Guid id){
        var report=await db.Attendance.FindAsync(id);
        if(report==null)return NotFound();
        if(!ManpowerAttendanceRouting.CanRead(report,Admin,UserId,Engineer(report.GroupId),TeamAccess(report.GroupId,report.TeamId)))return Denied();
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
    public async Task<IActionResult> Events(Guid id,DateTime? since,Guid? teamId){
        if(!TeamAccess(id,teamId))return Denied();
        var result=await db.Events.Where(e=>e.GroupId==id&&e.TeamId==teamId&&(since==null||e.CreatedAtUtc>=since))
            .OrderBy(e=>e.CreatedAtUtc).ThenBy(e=>e.Id).Take(300).ToListAsync();
        var reportIds=result.Where(e=>e.Kind=="attendance"&&e.ReferenceId.HasValue).Select(e=>e.ReferenceId!.Value).ToArray();
        var permittedReports=(await db.Attendance.AsNoTracking().Where(a=>reportIds.Contains(a.Id)).ToListAsync())
            .Where(a=>ManpowerAttendanceRouting.CanRead(a,Admin,UserId,Engineer(id),TeamAccess(id,teamId))).Select(a=>a.Id).ToHashSet();
        result=result.Where(e=>e.Kind!="attendance"||e.ReferenceId is Guid reportId&&permittedReports.Contains(reportId)).ToList();
        var authorIds=result.Where(e=>e.AuthorId.HasValue).Select(e=>e.AuthorId!.Value).Distinct().ToArray();
        var names=await db.People.Where(p=>authorIds.Contains(p.Id)).ToDictionaryAsync(p=>p.Id,p=>p.Name);
        return Json(result.Select(e=>new{e.Id,e.Kind,e.Text,e.ReferenceId,e.CreatedAtUtc,TeamId=e.TeamId,AuthorId=e.AuthorId?.ToString(),
            Author=e.AuthorId!=null&&names.TryGetValue(e.AuthorId.Value,out var name)?name:"Cytech Admin"}));
    }

    [HttpGet("attendance/download")]
    public async Task<IActionResult> AttendanceDownload(DateTime? fromDate,DateTime? toDate,
        Guid? groupId,Guid? teamId,string? q,string? format,string? tab,CancellationToken ct)
    {
        if(!SignedIn)return Denied();
        if(!ModelState.IsValid||fromDate is not DateTime start||toDate?.Date<start.Date)
            return BadRequest("Choose a work date or a valid date range.");
        var page=await ManpowerAttendanceReports.LoadAsync(db,Admin,UserId,start,toDate,groupId,teamId,q,ct,tab=="approvals");
        if(format=="print")return View("DailyPrint",page);
        if(page.Attendance.Count==0)return NotFound("No current reports match these filters.");
        return File(ManpowerAttendanceReports.Csv(page),"text/csv; charset=utf-8",
            ManpowerAttendanceReports.Filename(start,toDate));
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

