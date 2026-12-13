using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController {
    public sealed record GroupTeamsInput(List<GroupTeamsRow>? Teams);
    public sealed record GroupTeamsRow(Guid TeamId,string Role,DateTime AssignedOn);

    [HttpPut("groups/{groupId:guid}/teams")]
    [EnableRateLimiting("appeal-write")]
    public async Task<IActionResult> ReplaceGroupTeams(Guid groupId,
        [FromBody] GroupTeamsInput input,CancellationToken ct) {
        var actor=await Current(ct);if(actor is null)return Unauthorized();
        if(!actor.IsManpowerAdmin)return Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try {
            var selected=(input.Teams??[]).Select(t=>
                new GroupTeamSelection(t.TeamId,t.Role,t.AssignedOn)).ToArray();
            var count=await groupTeamService.ReplaceLinksAsync(groupId,selected,
                actor.Id,actor.Name,ct);
            await tx.CommitAsync(ct);
            return Ok(new{message="Group teams saved.",teamCount=selected.Length,memberCount=count});
        } catch(WorkforceRuleException ex){
            return StatusCode(ex.StatusCode,new{error=ex.Message});
        }
    }
}
