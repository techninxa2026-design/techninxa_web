using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

// Web Admin selects whole existing teams, not individual workers.
public sealed partial class ManpowerController {
    [HttpPost("groups/teams/save")]
    public async Task<IActionResult> SaveGroupTeams(Guid groupId,
        Guid[]? teamIds,string role,DateTime assignedOn) {
        if(!Admin)return Denied();
        if(role=="supervisor"){
            TempData["Error"]="Choose one Team Leader in Users & roles.";
            return Back("groups",groupId);
        }
        if(!ManpowerGroupTeamService.ValidRole(role)||assignedOn==default) {
            TempData["Error"]="Select a valid role and assignment date.";
            return Back("groups",groupId);
        }
        var teamList=(teamIds??[]).Distinct().ToList();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,
            HttpContext.RequestAborted);
        try {
            // Each submission adds/updates the checked teams. Existing teams
            // stay linked until explicitly removed from the group.
            var existing=await db.GroupTeams.AsNoTracking().Where(x=>x.GroupId==groupId)
                .Select(x=>new GroupTeamSelection(x.TeamId,x.Role,x.AssignedOn))
                .ToListAsync(HttpContext.RequestAborted);
            var desired=existing.Where(x=>!teamList.Contains(x.TeamId)).Concat(
                teamList.Select(id=>new GroupTeamSelection(id,role,assignedOn))).ToList();
            var count=await groupTeamService.ReplaceLinksAsync(groupId,desired,UserId,ActorName,
                HttpContext.RequestAborted);
            await tx.CommitAsync(HttpContext.RequestAborted);
            TempData["Success"]=$"Team assignment saved. {count} group members synchronized.";
        } catch(WorkforceRuleException ex) {
            TempData["Error"]=ex.Message;
        }
        return Back("groups",groupId);
    }

    [HttpPost("groups/teams/remove")]
    public async Task<IActionResult> RemoveGroupTeam(Guid groupId,Guid teamId) {
        if(!Admin)return Denied();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,
            HttpContext.RequestAborted);
        try {
            var existing=await db.GroupTeams.AsNoTracking()
                .Where(x=>x.GroupId==groupId&&x.TeamId!=teamId)
                .Select(x=>new GroupTeamSelection(x.TeamId,x.Role,x.AssignedOn))
                .ToListAsync(HttpContext.RequestAborted);
            var count=await groupTeamService.ReplaceLinksAsync(groupId,existing,UserId,ActorName,
                HttpContext.RequestAborted);
            await tx.CommitAsync(HttpContext.RequestAborted);
            TempData["Success"]=$"Team removed. {count} active group members remain.";
        } catch(WorkforceRuleException ex){TempData["Error"]=ex.Message;}
        return Back("groups",groupId);
    }
}
