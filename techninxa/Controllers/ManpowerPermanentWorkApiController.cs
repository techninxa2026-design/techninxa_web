using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

// These APIs are authenticated by the same revocable bearer session as work notices.
// Never return another Engineer's permanent company/site to the requester.
public sealed partial class ManpowerApiController {
    public sealed record PermanentStatusInput(Guid WorkerId,Guid? TeamId,
        string Company,string Location,bool Active);
    public sealed record PermanentRequestInput(Guid? TeamId,DateTime WorkDate,
        string Company,string Location,List<Guid> MemberIds);
    public sealed record PermanentDecisionInput(bool Approve);

    [HttpGet("permanent-work")]
    public async Task<IActionResult> GetPermanentWork(CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        if(!permanentWork.CanSchedule(actor.Id,actor.IsManpowerAdmin))return Forbid();
        var owned=await permanentWork.VisiblePermanentAsync(actor.Id,actor.IsManpowerAdmin,ct);
        var requests=await permanentWork.VisibleRequestsAsync(actor.Id,actor.IsManpowerAdmin,ct);
        var names=await db.People.AsNoTracking().Select(p=>new{p.Id,p.Name}).ToListAsync(ct);
        var teamNames=await db.Teams.AsNoTracking().Select(t=>new{t.Id,t.Name}).ToListAsync(ct);
        string Name(Guid id)=>id==Guid.Empty?"Cytech Administrator":
            names.FirstOrDefault(p=>p.Id==id)?.Name??"Former worker";
        return Ok(new {
            canManage=permanentWork.IsEngineer(actor.Id)&&!actor.IsManpowerAdmin,
            permanent=owned.Select(p=>new {
                id=p.Id.ToString(),workerId=p.WorkerId.ToString(),workerName=Name(p.WorkerId),
                teamId=p.TeamId?.ToString(),
                teamName=p.TeamId is Guid team?teamNames.FirstOrDefault(t=>t.Id==team)?.Name:null,
                company=p.TeamId==null?p.Company:null,
                location=p.TeamId==null?p.Location:null,
                createdAt=Iso(p.CreatedAtUtc)
            }),
            requests=requests.Select(r=>new {
                id=r.Id.ToString(),workerId=r.WorkerId.ToString(),workerName=Name(r.WorkerId),
                requesterName=Name(r.RequesterId),
                company=r.Company,location=r.Location,date=Day(r.WorkDate),
                status=r.Status,requestedAt=Iso(r.RequestedAtUtc),
                canReview=!actor.IsManpowerAdmin&&r.EngineerId==actor.Id&&r.Status=="pending",
                ownRequest=r.RequesterId==actor.Id
            })
        });
    }

    [HttpPost("permanent-work/toggle")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> TogglePermanentWork([FromBody] PermanentStatusInput input,
        CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            await permanentWork.SetPermanentAsync(actor.Id,actor.IsManpowerAdmin,
                input.WorkerId,input.TeamId,input.Company,input.Location,input.Active,ct);
            return Ok(new{message=input.Active?"Worker marked permanent.":"Worker released from permanent assignment."});
        } catch(WorkforceRuleException ex){return StatusCode(ex.StatusCode,new{error=ex.Message});}
    }

    [HttpPost("permanent-work/requests")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> AskForPermanentWork([FromBody] PermanentRequestInput input,
        CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            var count=await permanentWork.RequestForNoticeAsync(actor.Id,actor.IsManpowerAdmin,
                input.TeamId,input.WorkDate,(input.MemberIds??[]).Distinct().ToList(),
                input.Company,input.Location,ct);
            return StatusCode(201,new{count,message="Approval requested from the owning Engineer. Publish only after approval."});
        } catch(WorkforceRuleException ex){return StatusCode(ex.StatusCode,new{error=ex.Message});}
    }

    [HttpPost("permanent-work/requests/{id:guid}/review")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> DecidePermanentWork(Guid id,
        [FromBody] PermanentDecisionInput input,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            await permanentWork.ReviewAsync(actor.Id,actor.IsManpowerAdmin,id,input.Approve,ct);
            return Ok(new{message=input.Approve?"Approved for this site and date once.":"Request declined."});
        } catch(WorkforceRuleException ex){return StatusCode(ex.StatusCode,new{error=ex.Message});}
    }
}
