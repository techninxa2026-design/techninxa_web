using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[ApiController,Route("manpower/api")]
[Authorize(AuthenticationSchemes="Manpower")]
[AutoValidateAntiforgeryToken]
public sealed class ManpowerAttendanceApiController(ApplicationDbContext db,ManpowerOcr ocr,
    ManpowerScanCache cache,IHubContext<ManpowerHub> hub,
    ILogger<ManpowerAttendanceApiController> logger):ControllerBase
{
    private int Id=>ManpowerAccess.Id(User);
    private Task<bool> Admin(CancellationToken ct)=>ManpowerAccess.Admin(db,Id,ct);

    [HttpPost("permit/scan")]
    [RequestSizeLimit(16_000_000)]
    public async Task<IActionResult> Scan(IFormFile? image,CancellationToken ct)
    {
        if(!await Admin(ct)&&!await ManpowerAccess.AnySupervisor(db,Id,ct))return Forbid();
        if(image==null)return BadRequest(new{error="Take a clear Work Permit photo or choose one from the gallery."});
        try
        {
            var scan=await ocr.ScanAsync(Id,image,cache,ct);
            return Ok(new{scan.Token,scan.Code,scan.ScannedAt,
                note="Check that the detected 5-digit code matches the printed number before publishing."});
        }
        catch(ArgumentException ex){return BadRequest(new{error=ex.Message});}
        catch(InvalidOperationException ex){return UnprocessableEntity(new{error=ex.Message});}
    }

    [HttpPost("groups/{groupId:int}/attendance")]
    public async Task<IActionResult> Publish(int groupId,[FromBody] ManpowerAttendanceForm form,CancellationToken ct)
    {
        if(!await ManpowerAccess.Supervisor(db,Id,groupId,ct))return Forbid();
        var group=await db.MmGroups.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==groupId&&!x.Archived,ct);
        if(group==null)return NotFound();
        if(form.Date.Year is < 2020 or > 2100||form.Members==null||form.Members.Count==0||
           form.Members.Count>2000||form.Members.Select(x=>x.UserId).Distinct().Count()!=form.Members.Count)
            return BadRequest(new{error="Choose a date and provide one entry for each worker."});
        var assignees=await db.MmGroupUsers.AsNoTracking().Where(x=>x.GroupId==groupId).Select(x=>x.UserId).ToListAsync(ct);
        if(form.Members.Any(x=>!assignees.Contains(x.UserId)||x.Hours<0||x.Hours>24||
            x.Hours*2!=decimal.Truncate(x.Hours*2)||!x.Present&&x.Hours!=0))
            return BadRequest(new{error="Invalid member or hours. Enter 0-24 hours in half-hour steps. Absent workers must have 0 hours."});
        var proof=cache.Get(Id,form.PermitToken??"");
        if(proof==null||!Regex.IsMatch(proof.Code,@"^\d{5}$")||!System.IO.File.Exists(proof.TemporaryFile))
            return Conflict(new{error="Verified Work Permit scan is missing or expired. Scan again to publish."});
        var rates=await db.MmUsers.AsNoTracking().Where(x=>form.Members.Select(y=>y.UserId).Contains(x.Id))
            .ToDictionaryAsync(x=>x.Id,ct);
        if(rates.Count!=form.Members.Count)return BadRequest(new{error="Unknown worker in attendance."});
        var multiplier=await db.MmSettings.AsNoTracking().Select(x=>x.OvertimeMultiplier).FirstOrDefaultAsync(ct);
        if(multiplier is not (1m or 1.5m or 2m))multiplier=1m;
        var folder=Path.Combine(ocr.Root,"permits");Directory.CreateDirectory(folder);
        var fileName=Guid.NewGuid().ToString("N")+".jpg";
        var destination=Path.Combine(folder,fileName);
        try{System.IO.File.Move(proof.TemporaryFile,destination);}
        catch(IOException){return Conflict(new{error="Unable to store the scanned photo. Scan again."});}
        var committed=false;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            var report=new MmAttendance{
                GroupId=groupId,GroupNameSnapshot=group.Name,AuthorId=Id,WorkDate=form.Date,
                OvertimeMultiplier=multiplier,PermitCode=proof.Code,PermitPhoto=fileName,ScannedAt=proof.ScannedAt};
            db.MmAttendances.Add(report);
            await db.SaveChangesAsync(ct);
            db.MmAttendanceItems.AddRange(form.Members.Select(x=>new MmAttendanceItem{
                AttendanceId=report.Id,UserId=x.UserId,NameSnapshot=rates[x.UserId].Name,
                Present=x.Present,Hours=x.Present?x.Hours:0m,
                HourlyRateSnapshot=rates[x.UserId].HourlyRate??0m
            }));
            ManpowerAccess.Audit(db,Id,"AttendancePublished","Attendance",report.Id,
                "PTW "+proof.Code+" / "+form.Date);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            committed=true;
            cache.Consume(form.PermitToken??"");
            try
            {
                await hub.Clients.Group("manpower-"+groupId).SendAsync("GroupUpdate",
                    new{kind="attendance",groupId,id=report.Id},ct);
            }
            catch(Exception ex) when(!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex,"Attendance {AttendanceId} saved but SignalR delivery failed.",report.Id);
            }
            return Ok(new{report.Id,report.PermitCode,date=report.WorkDate});
        }
        catch
        {
            // Never delete a permit photo if its SQL record already committed.
            if(!committed)
                try{System.IO.File.Delete(destination);}catch(IOException){}
            cache.Consume(form.PermitToken??"");
            throw;
        }
    }

    private async Task<List<MmAttendance>> AllowedReports(DateOnly? day,int? groupId,CancellationToken ct)
    {
        var admin=await Admin(ct);
        var query=db.MmAttendances.AsNoTracking().AsQueryable();
        if(day!=null)query=query.Where(x=>x.WorkDate==day);
        if(groupId!=null)query=query.Where(x=>x.GroupId==groupId);
        if(!admin)
        {
            var allowed=await db.MmGroupUsers.AsNoTracking().Where(x=>x.UserId==Id)
                .Select(x=>x.GroupId).ToListAsync(ct);
            query=query.Where(x=>allowed.Contains(x.GroupId));
        }
        return await query.OrderByDescending(x=>x.WorkDate).ThenByDescending(x=>x.PublishedAt)
            .ThenByDescending(x=>x.Id).Take(1500).ToListAsync(ct);
    }

    private static bool Current(MmAttendance report,List<MmAttendance> all)=>
        !all.Any(x=>x.GroupId==report.GroupId&&x.WorkDate==report.WorkDate&&
            (x.PublishedAt>report.PublishedAt||
             x.PublishedAt==report.PublishedAt&&x.Id>report.Id));

    private async Task<object> Shape(MmAttendance report,bool current,CancellationToken ct)
    {
        var items=await db.MmAttendanceItems.AsNoTracking().Where(x=>x.AttendanceId==report.Id)
            .OrderBy(x=>x.Id).ToListAsync(ct);
        var approvals=await db.MmApprovals.AsNoTracking().Where(x=>x.AttendanceId==report.Id)
            .OrderBy(x=>x.ApprovedAt).ToListAsync(ct);
        var engineers=await db.MmGroupUsers.AsNoTracking().Where(x=>x.GroupId==report.GroupId&&x.Role=="engineer")
            .Select(x=>x.UserId).ToListAsync(ct);
        var pending=engineers.Where(x=>!approvals.Any(a=>a.EngineerId==x)&&x!=report.AuthorId).ToList();
        var users=await db.MmUsers.AsNoTracking().Where(x=>pending.Contains(x.Id)).Select(x=>new{x.Id,x.Name}).ToListAsync(ct);
        return new {
            report.Id,report.GroupId,groupName=report.GroupNameSnapshot,
            date=report.WorkDate,report.AuthorId,report.PublishedAt,report.PermitCode,
            hasPermit=report.PermitPhoto.Length>0,report.OvertimeMultiplier,current,
            present=items.Count(x=>x.Present),absent=items.Count(x=>!x.Present),
            totalHours=items.Sum(x=>x.Hours),overtimeHours=items.Sum(x=>Math.Max(0m,x.Hours-8m)),
            members=items.Select(x=>new{x.UserId,name=x.NameSnapshot,x.Present,x.Hours,
                regularHours=Math.Min(x.Hours,8m),overtimeHours=Math.Max(0m,x.Hours-8m),
                hourlyRate=(User.IsInRole("Admin")?x.HourlyRateSnapshot:null)}),
            approvals=approvals.Select(x=>new{x.EngineerId,engineerName=x.EngineerNameSnapshot,x.ApprovedAt}),
            pendingEngineers=users,
            canApprove=current&&engineers.Contains(Id)&&report.AuthorId!=Id&&!approvals.Any(x=>x.EngineerId==Id)
        };
    }

    [HttpGet("attendance")]
    public async Task<IActionResult> Records([FromQuery] DateOnly? date,[FromQuery] int? groupId,
        [FromQuery] string? search,CancellationToken ct)
    {
        var all=await AllowedReports(date,groupId,ct);
        if(!string.IsNullOrWhiteSpace(search))
        {
            var term=search.Trim();
            var matching=await db.MmAttendanceItems.AsNoTracking().Where(x=>x.NameSnapshot.Contains(term))
                .Select(x=>x.AttendanceId).Distinct().ToListAsync(ct);
            all=all.Where(x=>x.GroupNameSnapshot.Contains(term,StringComparison.OrdinalIgnoreCase)||
                x.PermitCode.Contains(term,StringComparison.OrdinalIgnoreCase)||
                matching.Contains(x.Id)||x.WorkDate.ToString().Contains(term,StringComparison.OrdinalIgnoreCase)).ToList();
        }
        // Determine current status against all reports, not just the selected search results.
        var dates=all.Select(x=>x.WorkDate).Distinct().ToList();
        var groupIds=all.Select(x=>x.GroupId).Distinct().ToList();
        var revisions=await db.MmAttendances.AsNoTracking().Where(x=>dates.Contains(x.WorkDate)&&groupIds.Contains(x.GroupId))
            .ToListAsync(ct);
        var shaped=new List<object>();
        foreach(var report in all.Take(300))shaped.Add(await Shape(report,Current(report,revisions),ct));
        return Ok(shaped);
    }

    [HttpGet("attendance/{reportId:long}")]
    public async Task<IActionResult> Details(long reportId,CancellationToken ct)
    {
        var report=await db.MmAttendances.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==reportId,ct);
        if(report==null)return NotFound();
        if(!await ManpowerAccess.Group(db,Id,report.GroupId,ct))return Forbid();
        var revisions=await db.MmAttendances.AsNoTracking().Where(x=>x.GroupId==report.GroupId&&x.WorkDate==report.WorkDate)
            .ToListAsync(ct);
        return Ok(await Shape(report,Current(report,revisions),ct));
    }

    [HttpGet("attendance/{reportId:long}/permit")]
    public async Task<IActionResult> Permit(long reportId,CancellationToken ct)
    {
        var report=await db.MmAttendances.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==reportId,ct);
        if(report==null)return NotFound();
        if(!await ManpowerAccess.Group(db,Id,report.GroupId,ct))return Forbid();
        if(string.IsNullOrEmpty(report.PermitPhoto))return NotFound();
        var path=ocr.PrivateFile("permits",report.PermitPhoto);
        if(!System.IO.File.Exists(path))return NotFound();
        Response.Headers.CacheControl="private, no-store";
        return PhysicalFile(path,"image/jpeg");
    }

    [HttpGet("approvals")]
    public async Task<IActionResult> Approvals([FromQuery] string? status,CancellationToken ct)
    {
        var groups=await db.MmGroupUsers.AsNoTracking().Where(x=>x.UserId==Id&&x.Role=="engineer")
            .Select(x=>x.GroupId).ToListAsync(ct);
        var reports=await db.MmAttendances.AsNoTracking().Where(x=>groups.Contains(x.GroupId))
            .OrderByDescending(x=>x.WorkDate).ThenByDescending(x=>x.PublishedAt).Take(500).ToListAsync(ct);
        var done=await db.MmApprovals.AsNoTracking().Where(x=>x.EngineerId==Id)
            .Select(x=>x.AttendanceId).ToListAsync(ct);
        var all=await db.MmAttendances.AsNoTracking().Where(x=>groups.Contains(x.GroupId)).ToListAsync(ct);
        var chosen=reports.Where(x=>status=="approved"?done.Contains(x.Id):
            !done.Contains(x.Id)&&x.AuthorId!=Id&&Current(x,all)).Take(120).ToList();
        var shaped=new List<object>();
        foreach(var x in chosen)shaped.Add(await Shape(x,Current(x,all),ct));
        return Ok(shaped);
    }

    [HttpPost("attendance/{reportId:long}/approve")]
    public async Task<IActionResult> Approve(long reportId,CancellationToken ct)
    {
        var report=await db.MmAttendances.FirstOrDefaultAsync(x=>x.Id==reportId,ct);
        if(report==null)return NotFound();
        if(report.AuthorId==Id||!await ManpowerAccess.Engineer(db,Id,report.GroupId,ct))return Forbid();
        if(await db.MmAttendances.AnyAsync(x=>x.GroupId==report.GroupId&&x.WorkDate==report.WorkDate&&
            (x.PublishedAt>report.PublishedAt||x.PublishedAt==report.PublishedAt&&x.Id>report.Id),ct))
            return Conflict(new{error="This notice was replaced by corrected attendance. Review the new notice."});
        if(await db.MmApprovals.AnyAsync(x=>x.AttendanceId==report.Id&&x.EngineerId==Id,ct))
            return Conflict(new{error="You have already approved this notice."});
        var engineer=await db.MmUsers.AsNoTracking().FirstAsync(x=>x.Id==Id&&x.IsActive,ct);
        var approval=new MmApproval{AttendanceId=report.Id,EngineerId=Id,
            EngineerNameSnapshot=engineer.Name};
        db.MmApprovals.Add(approval);
        ManpowerAccess.Audit(db,Id,"AttendanceApproved","Attendance",report.Id,engineer.Name);
        try{await db.SaveChangesAsync(ct);}
        catch(DbUpdateException){return Conflict(new{error="Approval already recorded or could not be saved."});}
        await hub.Clients.Group("manpower-"+report.GroupId).SendAsync("GroupUpdate",
            new{kind="approval",groupId=report.GroupId,reportId,engineer=engineer.Name},ct);
        return Ok(new{approved=true,engineerName=engineer.Name,approval.ApprovedAt});
    }
}
