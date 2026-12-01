using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[Route("manpower")]
[AutoValidateAntiforgeryToken]
public sealed class ManpowerController(ApplicationDbContext db):Controller
{
    public sealed record Credentials(string Username,string Password);
    public sealed record Registration(string Name,string Username,string Password);

    [HttpGet("")]
    [HttpGet("login")]
    public async Task<IActionResult> Index()
    {
        // The corporate site's default scheme is CompanyChat, not Manpower.
        // Authenticate Manpower explicitly before Razor generates an identity-
        // bound antiforgery token, or post-login forms fail with HTTP 400.
        var auth=await HttpContext.AuthenticateAsync("Manpower");
        if(auth.Succeeded&&auth.Principal!=null)HttpContext.User=auth.Principal;
        return View("Index");
    }

    [HttpGet("api/session")]
    public async Task<IActionResult> Session(CancellationToken ct)
    {
        // Optional authentication: anonymous users need a 200 signedIn:false.
        var auth=await HttpContext.AuthenticateAsync("Manpower");
        if(auth.Succeeded&&auth.Principal!=null)HttpContext.User=auth.Principal;
        var id=Id;
        var user=id==0?null:await db.MmUsers.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.IsActive,ct);
        return Ok(new { signedIn=user!=null, user=user==null?null:PublicUser(user,true) });
    }

    [HttpPost("api/auth/register")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Register([FromBody] Registration form,CancellationToken ct)
    {
        var name=form.Name?.Trim()??"";
        var username=form.Username?.Trim().ToLowerInvariant()??"";
        if(name.Length is < 2 or > 120||!System.Text.RegularExpressions.Regex.IsMatch(username,@"^[a-z][a-z0-9_.-]{2,59}$")||
           form.Password?.Length is < 8 or > 128)
            return BadRequest(new {error="Enter a full name, valid username (3-60) and password (8-128 characters)."});
        if(await db.MmUsers.AnyAsync(x=>x.Username==username,ct))
            return Conflict(new {error="Username already registered."});
        var user=new MmUser{Name=name,Username=username,IsActive=true,IsAdmin=false};
        user.PasswordHash=ManpowerBootstrap.Hash(user,form.Password!);
        db.MmUsers.Add(user);
        try{await db.SaveChangesAsync(ct);}
        catch(DbUpdateException){return Conflict(new {error="Username already registered."});}
        await SignIn(user);
        return Ok(new {user=PublicUser(user,true)});
    }

    [HttpPost("api/auth/login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] Credentials form,CancellationToken ct)
    {
        var username=form.Username?.Trim().ToLowerInvariant()??"";
        var user=await db.MmUsers.SingleOrDefaultAsync(x=>x.Username==username&&x.IsActive,ct);
        if(user==null||!ManpowerBootstrap.Verify(user,form.Password??""))
            return Unauthorized(new {error="Invalid username or password."});
        await SignIn(user);
        return Ok(new {user=PublicUser(user,true)});
    }

    [Authorize(AuthenticationSchemes="Manpower")]
    [HttpPost("api/auth/logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("Manpower");
        return Ok(new {ok=true});
    }

    [Authorize(AuthenticationSchemes="Manpower")]
    [HttpGet("api/bootstrap")]
    public async Task<IActionResult> Bootstrap(CancellationToken ct)
    {
        var me=await db.MmUsers.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(me==null)return Unauthorized();
        var assignments=await db.MmGroupUsers.AsNoTracking().ToListAsync(ct);
        var membership=assignments.Where(x=>x.UserId==me.Id).ToList();
        var supervisor=membership.Any(x=>x.Role=="supervisor");
        var engineer=membership.Any(x=>x.Role=="engineer");
        var allMembers=await db.MmTeamUsers.AsNoTracking().ToListAsync(ct);
        var userIds=me.IsAdmin||supervisor
            ?(await db.MmUsers.AsNoTracking().Where(x=>x.IsActive).Select(x=>x.Id).ToListAsync(ct)).ToHashSet()
            :allMembers.Where(x=>allMembers.Any(y=>y.UserId==me.Id&&y.TeamId==x.TeamId)).Select(x=>x.UserId)
                .Append(me.Id).ToHashSet();
        var people=await db.MmUsers.AsNoTracking().Where(x=>userIds.Contains(x.Id)).OrderBy(x=>x.Name).ToListAsync(ct);
        var teams=await db.MmTeams.AsNoTracking().Where(x=>!x.Archived).OrderBy(x=>x.Name).ToListAsync(ct);
        if(!me.IsAdmin)teams=teams.Where(x=>allMembers.Any(m=>m.TeamId==x.Id&&m.UserId==me.Id)).ToList();
        var groups=await db.MmGroups.AsNoTracking().Where(x=>!x.Archived).OrderBy(x=>x.Name).ToListAsync(ct);
        if(!me.IsAdmin)groups=groups.Where(x=>membership.Any(m=>m.GroupId==x.Id)).ToList();
        var notices=await db.MmWorkNotices.AsNoTracking().OrderByDescending(x=>x.CreatedAt).Take(300).ToListAsync(ct);
        var noticeMembers=await db.MmNoticeUsers.AsNoTracking().Where(x=>notices.Select(n=>n.Id).Contains(x.NoticeId)).ToListAsync(ct);
        if(!me.IsAdmin)notices=notices.Where(n=>n.AuthorId==me.Id||noticeMembers.Any(u=>u.NoticeId==n.Id&&u.UserId==me.Id)).ToList();
        var settings=await db.MmSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var pending=engineer?await db.MmAttendances.AsNoTracking().ToListAsync(ct):[];
        var approvals=engineer?await db.MmApprovals.AsNoTracking().Where(x=>x.EngineerId==me.Id).Select(x=>x.AttendanceId).ToListAsync(ct):[];
        var count=engineer?pending.Where(x=>
            assignments.Any(m=>m.UserId==me.Id&&m.GroupId==x.GroupId&&m.Role=="engineer")&&
            x.AuthorId!=me.Id&&!approvals.Contains(x.Id)&&
            !pending.Any(y=>y.GroupId==x.GroupId&&y.WorkDate==x.WorkDate&&
               (y.PublishedAt>x.PublishedAt||y.PublishedAt==x.PublishedAt&&y.Id>x.Id))).Count():0;
        return Ok(new {
            user=PublicUser(me,true),isAdmin=me.IsAdmin,hasEngineerRole=engineer,
            canPublishWorkNotice=me.IsAdmin||supervisor,pendingApprovals=count,
            overtimeMultiplier=settings?.OvertimeMultiplier??1m,
            people=people.Select(x=>PublicUser(x,me.IsAdmin)),
            teams=teams.Select(x=>new{x.Id,x.Name,x.Description,members=allMembers.Where(m=>m.TeamId==x.Id).Select(m=>m.UserId).ToArray()}),
            groups=groups.Select(x=>new{x.Id,x.Name,x.Description,hasImage=x.ImagePath!=null,
                members=assignments.Where(m=>m.GroupId==x.Id).Select(m=>new{userId=m.UserId,m.Role,assignedOn=m.AssignedOn}).ToArray(),
                myRole=me.IsAdmin?"admin":membership.FirstOrDefault(m=>m.GroupId==x.Id)?.Role??""}),
            notices=notices.Select(x=>new{x.Id,x.Company,x.Location,date=x.WorkDate,
                reportingTime=x.ReportingTime.ToString("HH:mm"),x.Instructions,x.AuthorId,x.CreatedAt,
                members=noticeMembers.Where(m=>m.NoticeId==x.Id).Select(m=>m.UserId).ToArray()}),
        });
    }

    private int Id=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private async Task SignIn(MmUser user)
    {
        var claims=new[]{new Claim(ClaimTypes.NameIdentifier,user.Id.ToString()),
            new Claim(ClaimTypes.Name,user.Name),new Claim(ClaimTypes.Role,user.IsAdmin?"Admin":"Worker")};
        var identity=new ClaimsIdentity(claims,"Manpower");
        await HttpContext.SignInAsync("Manpower",new ClaimsPrincipal(identity));
    }
    private static object PublicUser(MmUser u,bool admin)=>
        new {u.Id,u.Name,u.Username,u.IsAdmin,hourlyRate=admin?u.HourlyRate:null,u.IsActive};
}
