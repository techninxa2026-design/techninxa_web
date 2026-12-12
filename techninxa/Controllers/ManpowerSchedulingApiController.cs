using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record AppealSubmitInput(Guid GroupId, DateTime WorkDate,
        string Category, string? Explanation);
    public sealed record AppealDecisionInput(bool Approve);

    private async Task<object> AppealResponseAsync(MmAppeal appeal, MmPerson viewer,
        CancellationToken ct) {
        var memberName=await db.People.AsNoTracking().Where(p=>p.Id==appeal.MemberId)
            .Select(p=>p.Name).FirstOrDefaultAsync(ct)??"Former worker";
        var groupName=await db.Groups.AsNoTracking().Where(g=>g.Id==appeal.GroupId)
            .Select(g=>g.Name).FirstOrDefaultAsync(ct)??"Archived group";
        var engineerName=appeal.EngineerId is Guid eid
            ? await db.People.AsNoTracking().Where(p=>p.Id==eid)
                .Select(p=>p.Name).FirstOrDefaultAsync(ct) : null;
        var adminName=appeal.AdminId is Guid aid
            ? await db.People.AsNoTracking().Where(p=>p.Id==aid)
                .Select(p=>p.Name).FirstOrDefaultAsync(ct) : null;
        return new {
            id=appeal.Id.ToString(),memberId=appeal.MemberId.ToString(),memberName,
            groupId=appeal.GroupId.ToString(),groupName,
            date=Day(appeal.WorkDate),appeal.Category,appeal.Explanation,
            status=appeal.Status,appeal.EngineerDecision,appeal.AdminDecision,
            engineerName,adminName,
            createdAt=Iso(appeal.CreatedAtUtc),
            engineerDecidedAt=appeal.EngineerDecidedAtUtc is DateTime et?Iso(et):null,
            adminDecidedAt=appeal.AdminDecidedAtUtc is DateTime at?Iso(at):null,
            cancelledAt=appeal.CancelledAtUtc is DateTime cancelled?Iso(cancelled):null,
            canCancel=!viewer.IsManpowerAdmin && viewer.Id==appeal.MemberId &&
                appeal.Status is ("pending_engineer" or "pending_admin"),
            canEngineerReview=appeal.Status=="pending_engineer" &&
                scheduling.CanEngineerReview(viewer.Id,viewer.IsManpowerAdmin,appeal.GroupId),
            canAdminReview=viewer.IsManpowerAdmin && appeal.Status=="pending_admin"
        };
    }

    [HttpGet("appeals")]
    public async Task<IActionResult> GetAppeals(CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        var appeals=await scheduling.AppealsAsync(actor.Id,actor.IsManpowerAdmin,ct);
        var mapped=new List<object>(appeals.Count);
        foreach(var a in appeals)mapped.Add(await AppealResponseAsync(a,actor,ct));
        return Ok(new{appeals=mapped,canSubmit=scheduling.CanSubmitAppeal(actor.Id,actor.IsManpowerAdmin)});
    }

    [HttpPost("appeals")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> SubmitAppeal([FromBody] AppealSubmitInput input,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            var appeal=await scheduling.SubmitAppealAsync(actor.Id,input.GroupId,input.WorkDate,
                input.Category,input.Explanation,ct);
            return StatusCode(201,await AppealResponseAsync(appeal,actor,ct));
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }

    [HttpPost("appeals/{id:guid}/cancel")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> CancelAppeal(Guid id,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        if(actor.IsManpowerAdmin)return Forbid();
        try {
            var appeal=await scheduling.CancelAsync(actor.Id,id,ct);
            return Ok(await AppealResponseAsync(appeal,actor,ct));
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }

    [HttpPost("appeals/{id:guid}/engineer")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReviewAppealEngineer(Guid id,
        [FromBody] AppealDecisionInput input,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            var appeal=await scheduling.DecideAsync(actor.Id,actor.IsManpowerAdmin,id,
                "engineer",input.Approve,ct);
            return Ok(await AppealResponseAsync(appeal,actor,ct));
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }

    [HttpPost("appeals/{id:guid}/admin")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReviewAppealAdmin(Guid id,
        [FromBody] AppealDecisionInput input,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        try {
            var appeal=await scheduling.DecideAsync(actor.Id,actor.IsManpowerAdmin,id,
                "admin",input.Approve,ct);
            return Ok(await AppealResponseAsync(appeal,actor,ct));
        } catch(WorkforceRuleException ex) {
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }

    [HttpGet("availability")]
    public async Task<IActionResult> WorkerAvailability([FromQuery] string? date,
        CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        if(!scheduling.CanViewAvailability(actor.Id,actor.IsManpowerAdmin))return Forbid();
        if(!DateTime.TryParseExact(date??Day(DateTime.Today),"yyyy-MM-dd",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out var workDate))
            return BadRequest(new{error="Date must be yyyy-MM-dd."});
        var records=await scheduling.AvailabilityAsync(actor.Id,actor.IsManpowerAdmin,workDate,ct);
        return Ok(new{date=Day(workDate),workers=records.Select(w=>new{
            id=w.WorkerId.ToString(),name=w.WorkerName,available=w.Available,
            status=w.Status,teamName=w.TeamName,company=w.Company
        })});
    }
}
