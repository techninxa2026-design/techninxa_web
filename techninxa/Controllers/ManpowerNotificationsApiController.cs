using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record NotificationInput(
        string Title,string Message,string? Category,string? Priority,string? Audience,
        Guid? GroupId,List<Guid>? RecipientIds);

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(bool unreadOnly=false,int take=100,
        CancellationToken ct=default) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        var items=await notifications.GetInboxAsync(actor.Id,unreadOnly,take,ct);
        var unreadCount=await notifications.CountUnreadAsync(actor.Id,ct);
        return Ok(new {
            unreadCount,
            notifications=items.Select(item=>new {
                id=item.Id.ToString(),item.Title,item.Message,item.Category,item.Priority,
                item.AudienceType,groupId=item.GroupId?.ToString(),item.GroupName,
                item.CreatedByName,createdAt=Iso(item.CreatedAtUtc),
                item.IsRead,readAt=item.ReadAtUtc is null?null:Iso(item.ReadAtUtc.Value)
            })
        });
    }

    [HttpGet("notifications/sent")]
    public async Task<IActionResult> SentNotifications(int take=100,CancellationToken ct=default) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var items=await notifications.GetSentAsync(actor.Id,take,ct);
        return Ok(new {
            notifications=items.Select(item=>new {
                id=item.Id.ToString(),item.Title,item.Message,item.Category,item.Priority,
                item.AudienceType,groupId=item.GroupId?.ToString(),item.GroupName,
                item.CreatedByName,createdAt=Iso(item.CreatedAtUtc),
                item.RecipientCount,readCount=Math.Max(0,item.RecipientCount-item.UnreadCount),
                item.UnreadCount
            })
        });
    }

    [HttpPost("notifications")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> SendNotification([FromBody] NotificationInput input,
        CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        var created=await notifications.CreateAsync(actor.Id,actor.Name,input.Title,
            input.Message,input.Category,input.Priority,input.Audience,input.GroupId,
            input.RecipientIds,ct);
        if(created.Error is not null)return BadRequest(new{error=created.Error});
        return StatusCode(StatusCodes.Status201Created,new {
            id=created.Notification!.Id.ToString(),recipientCount=created.RecipientCount,
            createdAt=Iso(created.Notification.CreatedAtUtc)
        });
    }

    [HttpPost("notifications/{id:guid}/read")]
    public async Task<IActionResult> MarkNotificationRead(Guid id,CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        return await notifications.MarkReadAsync(actor.Id,id,ct)?NoContent():NotFound();
    }

    [HttpPost("notifications/read-all")]
    public async Task<IActionResult> MarkAllNotificationsRead(CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        await notifications.MarkAllReadAsync(actor.Id,ct);
        return NoContent();
    }
}
