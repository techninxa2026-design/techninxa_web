using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[Authorize(AuthenticationSchemes="Manpower")]
public sealed class ManpowerHub(ApplicationDbContext db):Hub
{
    private int UserId=>int.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    public async Task JoinGroup(int groupId)
    {
        var allowed=await db.MmUsers.AnyAsync(x=>x.Id==UserId&&x.IsActive&&x.IsAdmin)
            ||await db.MmGroupUsers.AnyAsync(x=>x.GroupId==groupId&&x.UserId==UserId);
        if(!allowed)return;
        await Groups.AddToGroupAsync(Context.ConnectionId,"manpower-"+groupId);
    }
    public async Task LeaveGroup(int groupId)=>await Groups.RemoveFromGroupAsync(Context.ConnectionId,"manpower-"+groupId);
    // Messages are written by the authorized MVC API; clients never broadcast raw events.
}
