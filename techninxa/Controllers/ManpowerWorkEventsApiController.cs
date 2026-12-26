using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record HardDeleteGroupRequest(string Confirmation);

    [HttpGet("groups/{groupId:guid}/teams/{teamId:guid}/work-events")]
    public async Task<IActionResult> ListWorkEvents(Guid groupId,Guid teamId,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!TeamAccess(actor,groupId,teamId)&&!Engineer(actor,groupId))return Forbid();
        var full=actor.IsManpowerAdmin||Engineer(actor,groupId);
        var rows=await db.WorkEvents.AsNoTracking()
            .Where(e=>e.GroupId==groupId&&e.TeamId==teamId)
            .OrderByDescending(e=>e.StartDate).ThenByDescending(e=>e.CreatedAtUtc)
            .Take(300).Select(e=>new MmWorkEvent{
                Id=e.Id,GroupId=e.GroupId,TeamId=e.TeamId,Title=e.Title,RowVersion=e.RowVersion,
                Description="",RequiredWorkerCount=e.RequiredWorkerCount,CompletedWorkerCount=e.CompletedWorkerCount,StartDate=e.StartDate,
                PlannedEndDate=e.PlannedEndDate,EndedAtUtc=e.EndedAtUtc,
                CreatedAtUtc=e.CreatedAtUtc,CreatedByName=e.CreatedByName,
                DocumentName=e.DocumentName
            }).ToListAsync(ct);
        if(full)await workEventService.LoadProgressAsync(rows,ct);
        var ids=rows.Select(e=>e.Id).ToArray();
        var members=await db.WorkEventMembers.AsNoTracking()
            .Where(m=>ids.Contains(m.WorkEventId)).ToListAsync(ct);
        var personIds=full?members.Select(m=>m.PersonId).Distinct().ToArray():Array.Empty<Guid>();
        var names=await db.People.AsNoTracking().Where(p=>personIds.Contains(p.Id)).ToDictionaryAsync(p=>p.Id,p=>p.Name,ct);
        return Ok(new {workEvents=rows.Select(e=>ManpowerWorkEventService.Summary(e,
            members.Where(m=>m.WorkEventId==e.Id).Select(m=>m.PersonId),full,names:names))});
    }

    [HttpPost("groups/{groupId:guid}/teams/{teamId:guid}/work-events")]
    [HttpPost("groups/{groupId:guid}/teams/{teamId:guid}/work-events/{editId:guid}/edit")]
    [EnableRateLimiting("public-write")]
    [RequestSizeLimit(8*1024*1024)]
    public async Task<IActionResult> SaveWorkEvent(Guid groupId,Guid teamId,
        [FromRoute] Guid? editId,[FromForm] string? version,[FromForm] string? title,
        [FromForm] DateTime startDate,[FromForm] DateTime? endDate,
        [FromForm] string? memberIdsJson,[FromForm] IFormFile? document,[FromForm] int? requiredWorkerCount,CancellationToken ct) {
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(!ModelState.IsValid)return BadRequest(new{error="Check the work event dates, target and selected workers."});
        Guid[] ids;
        try{ids=JsonSerializer.Deserialize<Guid[]>(memberIdsJson??"[]")??[];}
        catch(JsonException){return BadRequest(new{error="Invalid selected workers."});}
        try{
            var e=await workEventService.SaveAsync(groupId,teamId,title,
                startDate,endDate,ids,document,actor.Id,actor.Name,ct,requiredWorkerCount,editId,version);
            return Ok(new {id=e.Id.ToString(),version=Convert.ToBase64String(e.RowVersion),
                message=e.EndedAtUtc.HasValue?"Target reached. Work event completed.":
                    editId.HasValue?"Work event updated and team notified.":"Work event created and team notified."});
        }catch(WorkEventRuleException ex){return BadRequest(new{error=ex.Message});}
        catch(DbUpdateConcurrencyException){return Conflict(new{error="Work event changed. Refresh and try again."});}
    }

    [HttpPost("groups/{groupId:guid}/teams/{teamId:guid}/work-events/{id:guid}/end")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> EndWorkEvent(Guid groupId,Guid teamId,Guid id,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var e=await db.WorkEvents.SingleOrDefaultAsync(x=>x.Id==id&&
            x.GroupId==groupId&&x.TeamId==teamId,ct);
        if(e==null)return NotFound();
        try{
            await workEventService.FinishAsync(e,actor.Id,actor.Name,ct);
            await tx.CommitAsync(ct);
            return Ok(new{message="Work event ended. Team members have been notified."});
        }catch(WorkEventRuleException ex){return BadRequest(new{error=ex.Message});}
        catch(DbUpdateConcurrencyException){return Conflict(new{error="This Work Event was updated. Refresh and try again."});}
    }

    [HttpGet("groups/{groupId:guid}/teams/{teamId:guid}/work-events/{id:guid}/document")]
    public async Task<IActionResult> DownloadWorkEventDocument(Guid groupId,Guid teamId,
        Guid id,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin&&!Engineer(actor,groupId))return Forbid();
        var e=await db.WorkEvents.AsNoTracking().Where(x=>x.Id==id&&
            x.GroupId==groupId&&x.TeamId==teamId)
            .Select(x=>new{x.DocumentBytes,x.DocumentType,x.DocumentName})
            .SingleOrDefaultAsync(ct);
        if(e?.DocumentBytes is not {Length:>0}||e.DocumentName==null)return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        Response.Headers["Cache-Control"]="no-store, private";
        Response.Headers["Content-Security-Policy"]="sandbox";
        return File(e.DocumentBytes,e.DocumentType??"application/octet-stream",
            e.DocumentName,enableRangeProcessing:false);
    }

    [HttpDelete("groups/{groupId:guid}/teams/{teamId:guid}/activity/{kind}/{id:guid}")]
    public async Task<IActionResult> PermanentlyDeleteTeamActivity(Guid groupId,Guid teamId,
        string kind,Guid id,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        if(kind is not ("chat" or "issue" or "notice" or "attendance" or "workevent"))
            return BadRequest(new{error="Unsupported record type."});
        var deleted=await hardDelete.DeleteTeamItemAsync(groupId,teamId,kind,id,ct);
        return deleted?NoContent():NotFound();
    }

    [HttpDelete("groups/{groupId:guid}")]
    public async Task<IActionResult> PermanentlyDeleteGroup(Guid groupId,
        [FromBody] HardDeleteGroupRequest? input,CancellationToken ct){
        var actor=await Current(ct);if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var group=await db.Groups.AsNoTracking().Where(g=>g.Id==groupId)
            .Select(g=>new{g.Name}).SingleOrDefaultAsync(ct);
        if(group==null)return NotFound();
        if(input?.Confirmation!=group.Name)
            return BadRequest(new{error="Type the exact Group name to permanently delete it."});
        var deleted=await hardDelete.DeleteGroupAsync(groupId,ct);
        return deleted?NoContent():NotFound();
    }
}

