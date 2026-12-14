using Microsoft.AspNetCore.Mvc;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerController {
    [HttpPost("notifications/send")]
    public async Task<IActionResult> SendNotification(string title,string message,
        string? category,string? priority,string? audience,Guid? groupId,Guid[]? personIds,
        CancellationToken ct) {
        if(!Admin)return Denied();
        var result=await notifications.CreateAsync(UserId,ActorName,title,message,
            category,priority,audience,groupId,personIds,ct);
        if(result.Error is not null) {
            TempData["Error"]=result.Error;
            return Back("notifications");
        }
        TempData["Success"]=$"Notification sent to {result.RecipientCount} active worker(s).";
        return Back("notifications");
    }

    [HttpPost("notifications/open")]
    public async Task<IActionResult> OpenNotification(Guid notificationId,CancellationToken ct) {
        ManpowerNotificationInboxItem? item;
        if(UserId is Guid personId){
            item=(await notifications.GetInboxAsync(personId,unreadOnly:false,take:200,ct:ct))
                .FirstOrDefault(n=>n.Id==notificationId);
            if(item is null)return NotFound();
            await notifications.MarkReadAsync(personId,notificationId,ct);
        }else if(SiteAdmin){
            item=(await notifications.GetAdminActivityInboxAsync(200,ct))
                .FirstOrDefault(n=>n.Id==notificationId);
            if(item is null)return NotFound();
            await notifications.MarkAdminActivityReadAsync(notificationId,ct);
        }else return Denied();
        var title=item.Title.ToLowerInvariant();
        // Only trusted, fixed application destinations; never redirect to user-supplied URLs.
        if(title.Contains("appeal"))return Back("appeals");
        if(title.Contains("account")||title.Contains("user registration"))
            return Back(Admin?"users":"profile");
        if(title.Contains("worker rate")||title.Contains("hourly rate"))
            return Back(Admin?"worker-rates":"home");
        if(title.Contains("inventory")||title.Contains("stock"))
            return Back(Admin?"inventory":"home");
        if(title.Contains("work notice"))return Back("notices");
        if(title.Contains("attendance review") && !Admin)return Back("approvals");
        if(item.GroupId is Guid groupId){
            // Redirect only to active, authorized workspaces.
            // Group-level assignment notices open the Group's Team directory.
            // Team-specific events open the authorized Team and its tab.
            if(item.TeamId is Guid target){
                if(!TeamAccess(groupId,target)&&!Admin)return Back("notifications");
            }else if(!Member(groupId)&&!Admin)return Back("notifications");
            var url=$"/manpower?tab=groups&groupId={groupId:D}";
            if(item.TeamId is not Guid teamId)return Redirect(url);
            var section=item.WorkEventId.HasValue||title.Contains("work event")?
                "mm-workevents":title.Contains("issue")||title.Contains("complaint")?"mm-issues":
                title.Contains("attendance")?"mm-attendance":
                title.Contains("notice")?"mm-notices":"mm-chat";
            url+=$"&teamId={teamId:D}";
            return Redirect(url+"#"+section);
        }
        if(title.Contains("notice")||title.Contains("schedule"))return Back("notices");
        if(title.Contains("team")||title.Contains("group"))return Back("groups");
        return Back("notifications");
    }

    [HttpPost("notifications/read")]
    public async Task<IActionResult> MarkNotificationRead(Guid notificationId,CancellationToken ct) {
        if(UserId is Guid personId) {
            if(!await notifications.MarkReadAsync(personId,notificationId,ct))return NotFound();
        } else if(SiteAdmin) await notifications.MarkAdminActivityReadAsync(notificationId,ct);
        else return Back("notifications");
        return Back("notifications");
    }

    [HttpPost("notifications/read-all")]
    public async Task<IActionResult> MarkAllNotificationsRead(CancellationToken ct) {
        if(UserId is Guid personId)await notifications.MarkAllReadAsync(personId,ct);
        else if(SiteAdmin)await notifications.MarkAllAdminActivityReadAsync(ct);
        return Back("notifications");
    }

    [HttpGet("notifications/unread-count")]
    public async Task<IActionResult> UnreadNotificationCount(CancellationToken ct) {
        if(UserId is Guid personId)return Json(new{count=await notifications.CountUnreadAsync(personId,ct)});
        if(SiteAdmin)return Json(new{count=await notifications.CountAdminActivityUnreadAsync(ct)});
        return Json(new{count=0});
    }
}
