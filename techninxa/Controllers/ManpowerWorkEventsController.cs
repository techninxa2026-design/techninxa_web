using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerController {
    private IActionResult WorkEventReturn(Guid groupId,Guid teamId,string tab="mm-workevents") =>
        Redirect($"/manpower?tab=groups&groupId={groupId:D}&teamId={teamId:D}#{tab}");

    [HttpPost("groups/work-events/create")]
    [HttpPost("groups/work-events/{editId:guid}/edit")]
    [RequestSizeLimit(8*1024*1024)]
    public async Task<IActionResult> SaveWorkEvent(Guid groupId,Guid teamId,
        string? title,DateTime startDate,DateTime? endDate,
        Guid[]? memberIds,IFormFile? document,int? requiredWorkerCount,
        [FromRoute] Guid? editId,[FromForm] string? version,CancellationToken ct){
        if(!Admin)return Denied();
        try{
            if(!ModelState.IsValid)throw new WorkEventRuleException("Check the event dates, worker target and selected workers.");
            var saved=await workEventService.SaveAsync(groupId,teamId,title,
                startDate,endDate,memberIds,document,UserId,ActorName,ct,requiredWorkerCount,editId,version);
            TempData["Success"]=saved.EndedAtUtc.HasValue?"Target reached. Work event completed.":
                editId.HasValue?"Work event updated and team notified.":"Work event created and team notified.";
        }catch(WorkEventRuleException ex){TempData["Error"]=ex.Message;}
        catch(DbUpdateConcurrencyException){TempData["Error"]="Work event changed. Refresh and try again.";}
        return WorkEventReturn(groupId,teamId);
    }

    [HttpPost("groups/work-events/end")]
    public async Task<IActionResult> EndWorkEvent(Guid groupId,Guid teamId,Guid id,CancellationToken ct){
        if(!Admin)return Denied();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var e=await db.WorkEvents.SingleOrDefaultAsync(x=>x.Id==id&&
            x.GroupId==groupId&&x.TeamId==teamId,ct);
        if(e==null)return NotFound();
        try{
            await workEventService.FinishAsync(e,UserId,ActorName,ct);
            await tx.CommitAsync(ct);
            TempData["Success"]="Work event completed and Team notified.";
        }catch(WorkEventRuleException ex){TempData["Error"]=ex.Message;}
        catch(DbUpdateConcurrencyException){TempData["Error"]="Work event changed; refresh and try again.";}
        return WorkEventReturn(groupId,teamId);
    }

    [HttpGet("groups/work-events/{id:guid}/document")]
    public async Task<IActionResult> WorkEventDocument(Guid id,CancellationToken ct){
        var metadata=await db.WorkEvents.AsNoTracking()
            .Where(e=>e.Id==id)
            .Select(e=>new{e.GroupId,e.TeamId}).SingleOrDefaultAsync(ct);
        if(metadata==null)return NotFound();
        if(!Admin&&!Engineer(metadata.GroupId))return Denied();
        var file=await db.WorkEvents.AsNoTracking().Where(e=>e.Id==id)
            .Select(e=>new{e.DocumentName,e.DocumentType,e.DocumentBytes})
            .SingleAsync(ct);
        if(file.DocumentBytes is not {Length:>0} || file.DocumentName==null)return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        Response.Headers["Cache-Control"]="private, no-store";
        Response.Headers["Content-Security-Policy"]="sandbox";
        return File(file.DocumentBytes,file.DocumentType??"application/octet-stream",
            file.DocumentName,enableRangeProcessing:false);
    }

    [HttpPost("groups/activity/delete")]
    public async Task<IActionResult> DeleteTeamActivity(Guid groupId,Guid teamId,
        Guid id,string kind,string? confirmation,CancellationToken ct){
        if(!Admin)return Denied();
        if(confirmation!="DELETE"||kind is not ("chat" or "issue" or "notice" or "attendance" or "workevent"))
            return BadRequest("Confirm permanent deletion of a supported record.");
        var deleted=await hardDelete.DeleteTeamItemAsync(groupId,teamId,kind,id,ct);
        if(!deleted)return NotFound();
        TempData["Success"]="Record permanently deleted from the database.";
        var section=kind switch {
            "chat"=>"mm-chat","issue"=>"mm-issues","notice"=>"mm-notices",
            "attendance"=>"mm-attendance",_=>"mm-workevents"
        };
        return WorkEventReturn(groupId,teamId,section);
    }

    [HttpPost("groups/delete")]
    public async Task<IActionResult> DeleteGroupPermanent(Guid id,string? confirmation,
        CancellationToken ct){
        if(!Admin)return Denied();
        var name=await db.Groups.AsNoTracking().Where(g=>g.Id==id)
            .Select(g=>g.Name).FirstOrDefaultAsync(ct);
        if(name==null)return NotFound();
        if(confirmation!=name){
            TempData["Error"]="Type the exact Group name to confirm permanent deletion.";
            return Back("groups",id);
        }
        await hardDelete.DeleteGroupAsync(id,ct);
        TempData["Success"]="Group, Team activity, documents, attendance and related SQL records permanently deleted.";
        return Back("groups");
    }
}

