using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Techninxa.Manpower;

namespace techninxa.Controllers;

// Cookie + antiforgery protected work-site permissions. Both interfaces use the
// same server-enforced SQL workflow, not a client-side checkbox authorization.
public sealed partial class ManpowerController {
    [HttpPost("permanent-work/toggle")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> TogglePermanent(Guid workerId,Guid? teamId,
        string company,string location,bool active) {
        if(UserId is not Guid engineer||Admin)return Denied();
        try {
            await permanentWork.SetPermanentAsync(engineer,false,workerId,teamId,
                company,location,active,HttpContext.RequestAborted);
            TempData["Success"]=active?"Worker marked as permanent under your Engineer approval.":
                "Permanent worker released.";
        }catch(WorkforceRuleException ex){TempData["Error"]=ex.Message;}
        return Back("notices");
    }

    [HttpPost("permanent-work/requests")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> RequestPermanentApproval(Guid? teamId,DateTime workDate,
        string company,string location,Guid[]? members) {
        if(UserId is null||!NoticePublisher())return Denied();
        try {
            var count=await permanentWork.RequestForNoticeAsync(UserId,Admin,teamId,workDate,
                (members??[]).Distinct().ToArray(),company,location,HttpContext.RequestAborted);
            TempData["Success"]=$"Sent {count} outside-site approval request(s). Publish after the Engineer approves.";
        }catch(WorkforceRuleException ex){TempData["Error"]=ex.Message;}
        return Back("notices");
    }

    [HttpPost("permanent-work/requests/review")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReviewPermanentApproval(Guid id,bool approve) {
        if(UserId is null||Admin)return Denied();
        try {
            await permanentWork.ReviewAsync(UserId,false,id,approve,HttpContext.RequestAborted);
            TempData["Success"]=approve?"One-time work permission approved.":"Outside-site request rejected.";
        }catch(WorkforceRuleException ex){TempData["Error"]=ex.Message;}
        return Back("notices");
    }
}
