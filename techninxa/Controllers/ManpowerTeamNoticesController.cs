using Microsoft.AspNetCore.Mvc;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerController {
    [HttpPost("groups/team-notices")]
    public async Task<IActionResult> PublishTeamNotice(Guid groupId,Guid teamId,
        string? title,string? text,CancellationToken ct) {
        if(!ManpowerTeamWorkspaceAccess.CanPublish(db,groupId,teamId,UserId,Admin))
            return Denied();
        title=(title??"").Trim();text=(text??"").Trim();
        if(title.Length is <3 or >140 || text.Length is <1 or >3000){
            TempData["Error"]="Enter a notice title and message.";
            return RedirectToAction("Index",new{tab="groups",groupId,teamId});
        }
        var notice=new MmTeamNotice {
            GroupId=groupId,TeamId=teamId,AuthorId=UserId,
            AuthorName=ActorName,Title=title,Text=text
        };
        db.TeamNotices.Add(notice);
        db.Events.Add(new MmEvent{GroupId=groupId,TeamId=teamId,AuthorId=UserId,
            Kind="notice",Text=title,ReferenceId=notice.Id});
        var recipients=ManpowerTeamWorkspaceAccess.MemberIds(db,groupId,teamId)
            .Where(id=>id!=UserId)
            .Concat(await notifications.GetActiveAdminIdsAsync(UserId,ct)).Distinct().ToArray();
        await notifications.EnqueueSystemEventAsync("New team notice",
            $"{ActorName} published {title}. Open the Team notice board.",
            "operations","important",UserId,ActorName,recipients,groupId,ct,teamId);
        await db.SaveChangesAsync(ct);
        TempData["Success"]="Notice published to this Team.";
        return RedirectToAction("Index",new{tab="groups",groupId,teamId});
    }
}
