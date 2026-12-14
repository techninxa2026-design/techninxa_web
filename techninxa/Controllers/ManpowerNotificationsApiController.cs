using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record NotificationInput(
        string Title,string Message,string? Category,string? Priority,string? Audience,
        Guid? GroupId,List<Guid>? RecipientIds);
    public sealed record PushDeviceInput(string? Fid,string? Token);
    private sealed record PushDeviceRegistration(string Hash,string? Fid,string? Token);

    private static PushDeviceRegistration? ParsePushDevice(PushDeviceInput input) {
        var fid=string.IsNullOrWhiteSpace(input.Fid)?null:input.Fid.Trim();
        var token=string.IsNullOrWhiteSpace(input.Token)?null:input.Token.Trim();
        if((fid is null)==(token is null))return null;
        if(fid is not null&&(fid.Length<10||fid.Length>128))return null;
        if(token is not null&&(token.Length<20||token.Length>4096))return null;
        var registration=fid??token!;
        return new PushDeviceRegistration(ManpowerPushTokens.Hash(registration),fid,token);
    }

    [HttpPost("notifications/devices")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> RegisterPushDevice([FromBody] PushDeviceInput input,
        CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        var registration=ParsePushDevice(input);
        if(registration is null)
            return BadRequest(new{error="Provide one valid Firebase installation ID (fid) or legacy FCM token (token)."});
        var device=await db.PushDevices.SingleOrDefaultAsync(row=>row.TokenHash==registration.Hash,ct);
        if(device is null) {
            db.PushDevices.Add(new MmPushDevice {
                PersonId=actor.Id,TokenHash=registration.Hash,Fid=registration.Fid,
                Token=registration.Token??"",
                Platform="android",UpdatedAtUtc=DateTime.UtcNow
            });
            try { await db.SaveChangesAsync(ct); }
            catch(DbUpdateException) {
                // If two app callbacks register the same fresh token at once,
                // resolve the unique-token race as an idempotent upsert.
                db.ChangeTracker.Clear();
                device=await db.PushDevices.SingleOrDefaultAsync(row=>row.TokenHash==registration.Hash,ct);
                if(device is null)throw;
                device.PersonId=actor.Id;
                device.Fid=registration.Fid;
                device.Token=registration.Token??"";
                device.Platform="android";
                device.UpdatedAtUtc=DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        } else {
            // A shared phone can change accounts; the token must only notify
            // the account that authenticated most recently on this device.
            device.PersonId=actor.Id;
            device.Fid=registration.Fid;
            device.Token=registration.Token??"";
            device.Platform="android";
            device.UpdatedAtUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    [HttpPost("notifications/devices/unregister")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> UnregisterPushDevice([FromBody] PushDeviceInput input,
        CancellationToken ct) {
        var actor=await Current(ct);
        if(actor==null)return Unauthorized();
        var registration=ParsePushDevice(input);
        if(registration is null)
            return BadRequest(new{error="Provide one valid Firebase installation ID (fid) or legacy FCM token (token)."});
        await db.PushDevices.Where(row=>row.PersonId==actor.Id&&row.TokenHash==registration.Hash)
            .ExecuteDeleteAsync(ct);
        return NoContent();
    }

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
                item.AudienceType,groupId=item.GroupId?.ToString(),teamId=item.TeamId?.ToString(),
                workEventId=item.WorkEventId?.ToString(),item.GroupName,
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
                item.AudienceType,groupId=item.GroupId?.ToString(),teamId=item.TeamId?.ToString(),
                workEventId=item.WorkEventId?.ToString(),item.GroupName,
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
