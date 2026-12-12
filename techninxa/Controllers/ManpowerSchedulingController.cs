using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Techninxa.Manpower;

namespace techninxa.Controllers;

// Cookie-authenticated equivalents of the mobile appeal workflow.
// Business decisions are centralized in ManpowerSchedulingService.
public sealed partial class ManpowerController {
    [HttpPost("appeals/submit")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> SubmitAppeal(Guid groupId,DateTime workDate,
        string category,string? explanation) {
        if(UserId is not Guid memberId || Admin)return Denied();
        try {
            await scheduling.SubmitAppealAsync(memberId,groupId,workDate,category,explanation,
                HttpContext.RequestAborted);
            TempData["Success"]="Appeal submitted. Engineer review is required before Admin approval.";
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
        }
        return Back("appeals");
    }

    [HttpPost("appeals/cancel")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> CancelAppeal(Guid id) {
        if(UserId is not Guid memberId || Admin)return Denied();
        try {
            await scheduling.CancelAsync(memberId,id,HttpContext.RequestAborted);
            TempData["Success"]="Your pending appeal was cancelled.";
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
        }
        return Back("appeals");
    }

    [HttpPost("appeals/engineer")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReviewAppealEngineer(Guid id,bool approve) {
        if(UserId is not Guid engineerId || Admin)return Denied();
        try {
            await scheduling.DecideAsync(engineerId,false,id,"engineer",approve,
                HttpContext.RequestAborted);
            TempData["Success"]=approve?"Engineer approved. Admin approval is still required.":
                "Appeal rejected at Engineer stage.";
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
        }
        return Back("appeals");
    }

    [HttpPost("appeals/admin")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReviewAppealAdmin(Guid id,bool approve) {
        if(!Admin)return Denied();
        try {
            await scheduling.DecideAsync(UserId,true,id,"admin",approve,HttpContext.RequestAborted);
            TempData["Success"]=approve?"Appeal fully approved by Engineer and Admin.":"Appeal rejected by Admin.";
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
        }
        return Back("appeals");
    }
}
