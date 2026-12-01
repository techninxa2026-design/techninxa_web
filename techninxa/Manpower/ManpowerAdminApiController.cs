using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[ApiController,Route("manpower/api")]
[Authorize(AuthenticationSchemes="Manpower")]
[AutoValidateAntiforgeryToken]
public sealed class ManpowerAdminApiController(ApplicationDbContext db,ManpowerOcr ocr):ControllerBase
{
    private int Id=>ManpowerAccess.Id(User);
    private Task<bool> Admin(CancellationToken ct)=>ManpowerAccess.Admin(db,Id,ct);
    private static bool ValidText(string? s,int max)=>!string.IsNullOrWhiteSpace(s)&&s.Trim().Length<=max;

    [HttpPost("admin/workers")]
    public async Task<IActionResult> AddWorker([FromBody] ManpowerWorkerForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var name=form.Name?.Trim()??"";
        var username=form.Username?.Trim().ToLowerInvariant()??"";
        if(!ValidText(name,120)||!System.Text.RegularExpressions.Regex.IsMatch(username,@"^[a-z][a-z0-9_.-]{2,59}$")||
           form.HourlyRate is < 0 or > 1000000||form.Password?.Length is < 8 or > 128)
            return BadRequest(new{error="Name, valid username, hourly rate (0-1000000) and initial password (8+ characters) required."});
        if(await db.MmUsers.AnyAsync(x=>x.Username==username,ct))return Conflict(new{error="Username exists."});
        var user=new MmUser{Name=name,Username=username,HourlyRate=form.HourlyRate};
        user.PasswordHash=ManpowerBootstrap.Hash(user,form.Password!);
        db.MmUsers.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
            ManpowerAccess.Audit(db,Id,"WorkerCreated","Worker",user.Id,"Registered by admin");
            await db.SaveChangesAsync(ct);
        }
        catch(DbUpdateException){return Conflict(new{error="Could not create worker; check username."});}
        return Ok(new{user.Id,user.Name,user.Username,user.HourlyRate});
    }

    [HttpPut("admin/workers/{workerId:int}")]
    public async Task<IActionResult> UpdateWorker(int workerId,[FromBody] ManpowerWorkerForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var worker=await db.MmUsers.FirstOrDefaultAsync(x=>x.Id==workerId&&!x.IsAdmin,ct);
        if(worker==null)return NotFound();
        var name=form.Name?.Trim()??"";
        var username=form.Username?.Trim().ToLowerInvariant()??"";
        if(!ValidText(name,120)||!System.Text.RegularExpressions.Regex.IsMatch(username,@"^[a-z][a-z0-9_.-]{2,59}$")||
           form.HourlyRate is < 0 or > 1000000)
            return BadRequest(new{error="Invalid worker details."});
        if(await db.MmUsers.AnyAsync(x=>x.Id!=workerId&&x.Username==username,ct))
            return Conflict(new{error="Username already belongs to another member."});
        worker.Name=name;worker.Username=username;worker.HourlyRate=form.HourlyRate;
        if(!string.IsNullOrEmpty(form.Password))
        {
            if(form.Password.Length is < 8 or > 128)return BadRequest(new{error="New password must be 8-128 characters."});
            worker.PasswordHash=ManpowerBootstrap.Hash(worker,form.Password);
        }
        ManpowerAccess.Audit(db,Id,"WorkerUpdated","Worker",workerId,"Worker profile or hourly rate updated");
        try{await db.SaveChangesAsync(ct);}catch(DbUpdateException){return Conflict(new{error="Could not update worker."});}
        return Ok(new{worker.Id,worker.Name,worker.Username,worker.HourlyRate});
    }

    [HttpPost("teams")]
    public async Task<IActionResult> SaveTeam([FromBody] ManpowerTeamForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        if(!ValidText(form.Name,150)||form.Description?.Length>700||form.MemberIds==null||
           form.MemberIds.Count>2000||form.MemberIds.Distinct().Count()!=form.MemberIds.Count)
            return BadRequest(new{error="Invalid team details or duplicate members."});
        if(await db.MmUsers.CountAsync(u=>form.MemberIds.Contains(u.Id)&&u.IsActive,ct)!=form.MemberIds.Count)
            return BadRequest(new{error="Team contains unknown users."});
        MmTeam? team=form.Id.HasValue?await db.MmTeams.FirstOrDefaultAsync(x=>x.Id==form.Id&&!x.Archived,ct):null;
        if(form.Id.HasValue&&team==null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(team==null){team=new MmTeam();db.MmTeams.Add(team);}
        team.Name=form.Name.Trim();team.Description=form.Description?.Trim()??"";
        await db.SaveChangesAsync(ct);
        var old=await db.MmTeamUsers.Where(x=>x.TeamId==team.Id).ToListAsync(ct);
        db.MmTeamUsers.RemoveRange(old);
        await db.SaveChangesAsync(ct); // preserve unique-key order inside transaction
        db.MmTeamUsers.AddRange(form.MemberIds.Select(x=>new MmTeamUser{TeamId=team.Id,UserId=x}));
        ManpowerAccess.Audit(db,Id,"TeamSaved","Team",team.Id);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Ok(new{team.Id});
    }

    [HttpDelete("teams/{teamId:int}")]
    public async Task<IActionResult> ArchiveTeam(int teamId,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var team=await db.MmTeams.FirstOrDefaultAsync(x=>x.Id==teamId&&!x.Archived,ct);
        if(team==null)return NotFound();
        team.Archived=true;
        ManpowerAccess.Audit(db,Id,"TeamArchived","Team",team.Id);
        await db.SaveChangesAsync(ct);
        return Ok(new{ok=true});
    }

    [HttpPost("groups")]
    public async Task<IActionResult> SaveGroup([FromBody] ManpowerGroupForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        if(!ValidText(form.Name,150)||form.Description?.Length>700)
            return BadRequest(new{error="Group name required (150 characters max)."});
        MmGroup? group=form.Id.HasValue?await db.MmGroups.FirstOrDefaultAsync(x=>x.Id==form.Id&&!x.Archived,ct):null;
        if(form.Id.HasValue&&group==null)return NotFound();
        if(group==null){group=new MmGroup();db.MmGroups.Add(group);}
        group.Name=form.Name.Trim();group.Description=form.Description?.Trim()??"";
        await db.SaveChangesAsync(ct);
        ManpowerAccess.Audit(db,Id,"GroupSaved","Group",group.Id);
        await db.SaveChangesAsync(ct);
        return Ok(new{group.Id});
    }

    [HttpPost("groups/{groupId:int}/cover")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> Cover(int groupId,IFormFile? image,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var group=await db.MmGroups.FirstOrDefaultAsync(x=>x.Id==groupId&&!x.Archived,ct);
        if(group==null)return NotFound();
        if(image==null)return BadRequest(new{error="Choose a photo."});
        string? newFile=null;
        try{newFile=await ocr.SaveGroupImageAsync(image,ct);}
        catch(ArgumentException e){return BadRequest(new{error=e.Message});}
        var old=group.ImagePath;group.ImagePath=newFile;
        try{await db.SaveChangesAsync(ct);}
        catch{if(newFile!=null)System.IO.File.Delete(ocr.PrivateFile("groups",newFile));throw;}
        if(old!=null)try{System.IO.File.Delete(ocr.PrivateFile("groups",old));}catch(IOException){}
        return Ok(new{ok=true});
    }

    [HttpPost("groups/{groupId:int}/members")]
    public async Task<IActionResult> AssignGroup(int groupId,[FromBody] ManpowerAssignmentsForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var group=await db.MmGroups.FirstOrDefaultAsync(x=>x.Id==groupId&&!x.Archived,ct);
        if(group==null)return NotFound();
        var members=form.Members??[];
        if(members.Count>2000||members.Select(x=>x.UserId).Distinct().Count()!=members.Count||
           members.Any(x=>x.Role is not ("supervisor" or "engineer" or "member")||
             x.AssignedOn.Year<2020||x.AssignedOn.Year>2100))
            return BadRequest(new{error="Invalid role, date or duplicate assignment."});
        var eligible=await db.MmTeamUsers.Join(db.MmTeams,m=>m.TeamId,t=>t.Id,(m,t)=>new{m.UserId,t.Archived})
            .Where(x=>!x.Archived).Select(x=>x.UserId).Distinct().ToListAsync(ct);
        if(members.Any(x=>!eligible.Contains(x.UserId)))
            return BadRequest(new{error="Add each selected worker to an active team first."});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var old=await db.MmGroupUsers.Where(x=>x.GroupId==groupId).ToListAsync(ct);
        db.MmGroupUsers.RemoveRange(old);
        await db.SaveChangesAsync(ct); // remove prior assignments before inserting updates
        db.MmGroupUsers.AddRange(members.Select(x=>new MmGroupUser
        {GroupId=groupId,UserId=x.UserId,Role=x.Role,AssignedOn=x.AssignedOn}));
        ManpowerAccess.Audit(db,Id,"GroupAssignmentsChanged","Group",groupId,
            members.Count+" current assigned members");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Ok(new{ok=true});
    }

    [HttpDelete("groups/{groupId:int}")]
    public async Task<IActionResult> ArchiveGroup(int groupId,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        var group=await db.MmGroups.FirstOrDefaultAsync(x=>x.Id==groupId&&!x.Archived,ct);
        if(group==null)return NotFound();
        group.Archived=true; // Keep historical attendance, approvals, events and permit images.
        ManpowerAccess.Audit(db,Id,"GroupArchived","Group",groupId);
        await db.SaveChangesAsync(ct);
        return Ok(new{ok=true});
    }

    [HttpPut("admin/overtime")]
    public async Task<IActionResult> Overtime([FromBody] ManpowerOvertimeForm form,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        if(form.Multiplier is not (1m or 1.5m or 2m))
            return BadRequest(new{error="Choose 1.0x, 1.5x or 2.0x."});
        var current=await db.MmSettings.FirstOrDefaultAsync(ct);
        if(current==null){current=new MmSettings();db.MmSettings.Add(current);}
        current.OvertimeMultiplier=form.Multiplier;
        ManpowerAccess.Audit(db,Id,"OvertimePolicyUpdated","Settings",current.Id,
            form.Multiplier+"x for future publications");
        await db.SaveChangesAsync(ct);
        return Ok(new{multiplier=current.OvertimeMultiplier});
    }

    [HttpGet("admin/audit")]
    public async Task<IActionResult> Audit(CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        return Ok(await db.MmAudits.AsNoTracking().OrderByDescending(x=>x.OccurredAt).Take(300)
            .Select(x=>new{x.Id,x.ActorId,x.Action,x.Subject,x.SubjectId,x.Detail,x.OccurredAt}).ToListAsync(ct));
    }
}
