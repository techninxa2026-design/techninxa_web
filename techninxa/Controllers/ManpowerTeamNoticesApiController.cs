using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record TeamNoticeInput(string Title,string Text);

    [HttpPost("groups/{groupId:guid}/teams/{teamId:guid}/notices")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> PublishTeamNotice(Guid groupId,Guid teamId,
        [FromBody] TeamNoticeInput input,CancellationToken ct) {
        var actor=await Current(ct);
        if(actor is null)return Unauthorized();
        if(!TeamSupervisor(actor,groupId,teamId))return Forbid();
        var title=(input.Title??"").Trim();
        var text=(input.Text??"").Trim();
        if(title.Length is <3 or >140||text.Length is <1 or >3000)
            return BadRequest(new{error="Provide a title (3–140) and message (1–3000 characters)."});
        var notice=new MmTeamNotice {
            GroupId=groupId,TeamId=teamId,AuthorId=actor.Id,AuthorName=actor.Name,
            Title=title,Text=text
        };
        db.TeamNotices.Add(notice);
        db.Events.Add(new MmEvent {
            GroupId=groupId,TeamId=teamId,AuthorId=actor.Id,
            Kind="notice",ReferenceId=notice.Id,Text=title
        });
        var recipients=ManpowerTeamWorkspaceAccess.MemberIds(db,groupId,teamId)
            .Where(id=>id!=actor.Id)
            .Concat(await notifications.GetActiveAdminIdsAsync(actor.Id,ct)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("New team notice",
            $"{actor.Name} published {title}. Open the Team notice board for details.",
            "operations","important",actor.Id,actor.Name,recipients,groupId,ct,teamId);
        await db.SaveChangesAsync(ct);
        return Ok(new{id=notice.Id.ToString(),message="Team notice published."});
    }
}
