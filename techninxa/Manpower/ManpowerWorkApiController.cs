using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[ApiController,Route("manpower/api")]
[Authorize(AuthenticationSchemes="Manpower")]
[AutoValidateAntiforgeryToken]
public sealed class ManpowerWorkApiController(ApplicationDbContext db,ManpowerOcr ocr,
    IHubContext<ManpowerHub> hub):ControllerBase
{
    private int Id=>ManpowerAccess.Id(User);
    private Task<bool> Visible(int groupId,CancellationToken ct)=>ManpowerAccess.Group(db,Id,groupId,ct);
    private Task<bool> Supervisor(int groupId,CancellationToken ct)=>ManpowerAccess.Supervisor(db,Id,groupId,ct);

    [HttpGet("groups/{groupId:int}/room")]
    public async Task<IActionResult> Room(int groupId,CancellationToken ct)
    {
        if(!await Visible(groupId,ct))return Forbid();
        var messages=await db.MmMessages.AsNoTracking().Where(x=>x.GroupId==groupId)
            .OrderByDescending(x=>x.CreatedAt).ThenByDescending(x=>x.Id).Take(150).ToListAsync(ct);
        var complaints=await db.MmComplaints.AsNoTracking().Where(x=>x.GroupId==groupId)
            .OrderByDescending(x=>x.CreatedAt).Take(150).ToListAsync(ct);
        var members=await db.MmGroupUsers.AsNoTracking().Where(x=>x.GroupId==groupId).ToListAsync(ct);
        var participants=await db.MmUsers.AsNoTracking().Where(x=>members.Select(y=>y.UserId).Contains(x.Id)).ToListAsync(ct);
        var attendance=await db.MmAttendances.AsNoTracking().Where(x=>x.GroupId==groupId)
            .OrderByDescending(x=>x.WorkDate).ThenByDescending(x=>x.PublishedAt).ThenByDescending(x=>x.Id)
            .Take(100).ToListAsync(ct);
        var approvals=await db.MmApprovals.AsNoTracking().Where(x=>attendance.Select(a=>a.Id).Contains(x.AttendanceId)).ToListAsync(ct);
        var items=await db.MmAttendanceItems.AsNoTracking().Where(x=>attendance.Select(a=>a.Id).Contains(x.AttendanceId)).ToListAsync(ct);
        var publishers=await db.MmUsers.AsNoTracking().Where(x=>attendance.Select(a=>a.AuthorId)
            .Concat(messages.Select(m=>m.AuthorId)).Concat(complaints.Select(c=>c.AuthorId)).Contains(x.Id))
            .Select(x=>new{x.Id,x.Name}).ToListAsync(ct);
        return Ok(new {
            messages=messages.OrderBy(x=>x.CreatedAt).Select(x=>new{x.Id,x.GroupId,x.AuthorId,x.Body,x.CreatedAt,
                author=publishers.FirstOrDefault(u=>u.Id==x.AuthorId)?.Name??"Worker"}),
            complaints=complaints.Select(x=>new{x.Id,x.GroupId,x.AuthorId,x.Body,x.Status,x.CreatedAt,
                author=publishers.FirstOrDefault(u=>u.Id==x.AuthorId)?.Name??"Worker"}),
            members=members.Select(m=>new{userId=m.UserId,m.Role,m.AssignedOn,
                name=participants.FirstOrDefault(x=>x.Id==m.UserId)?.Name??"Unknown"}),
            attendance=attendance.Select(x=>new{x.Id,x.WorkDate,x.GroupId,x.GroupNameSnapshot,x.AuthorId,x.PublishedAt,x.PermitCode,
                current=!attendance.Any(y=>y.Id!=x.Id&&y.WorkDate==x.WorkDate&&
                    (y.PublishedAt>x.PublishedAt||y.PublishedAt==x.PublishedAt&&y.Id>x.Id)),
                hasPermit=!string.IsNullOrEmpty(x.PermitPhoto),
                publisher=publishers.FirstOrDefault(u=>u.Id==x.AuthorId)?.Name??"Worker",
                approvals=approvals.Where(y=>y.AttendanceId==x.Id)
                    .Select(y=>new{y.EngineerId,y.EngineerNameSnapshot,y.ApprovedAt}),
                entries=items.Where(y=>y.AttendanceId==x.Id)
                    .Select(y=>new{y.UserId,y.NameSnapshot,y.Present,y.Hours,
                        regularHours=Math.Min(y.Hours,8m),overtimeHours=Math.Max(y.Hours-8m,0m)})})
        });
    }

    [HttpPost("groups/{groupId:int}/messages")]
    public async Task<IActionResult> Message(int groupId,[FromBody] ManpowerMessageForm form,CancellationToken ct)
    {
        if(!await Visible(groupId,ct))return Forbid();
        var text=form.Text?.Trim()??"";
        if(text.Length is < 1 or > 2000)return BadRequest(new{error="Message must be 1-2000 characters."});
        var message=new MmMessage{GroupId=groupId,AuthorId=Id,Body=text};
        db.MmMessages.Add(message);
        await db.SaveChangesAsync(ct);
        var author=await db.MmUsers.AsNoTracking().Where(x=>x.Id==Id).Select(x=>x.Name).FirstAsync(ct);
        await hub.Clients.Group("manpower-"+groupId).SendAsync("GroupUpdate",new {
            kind="chat",groupId,id=message.Id,authorId=Id,author,text=message.Body,createdAt=message.CreatedAt},ct);
        return Ok(new{message.Id,message.CreatedAt});
    }

    [HttpPost("groups/{groupId:int}/complaints")]
    public async Task<IActionResult> Complain(int groupId,[FromBody] ManpowerComplaintForm form,CancellationToken ct)
    {
        if(!await db.MmGroupUsers.AnyAsync(x=>x.GroupId==groupId&&x.UserId==Id&&x.Role=="engineer",ct)
            ||await db.MmUsers.AnyAsync(x=>x.Id==Id&&x.IsAdmin,ct))return Forbid();
        var text=form.Text?.Trim()??"";
        if(text.Length is < 5 or > 4000)return BadRequest(new{error="Complaint must contain 5-4000 characters."});
        var complaint=new MmComplaint{GroupId=groupId,AuthorId=Id,Body=text};
        db.MmComplaints.Add(complaint);await db.SaveChangesAsync(ct);
        await hub.Clients.Group("manpower-"+groupId).SendAsync("GroupUpdate",new{kind="complaint",groupId,id=complaint.Id},ct);
        return Ok(new{complaint.Id});
    }

    [HttpPut("groups/{groupId:int}/complaints/{complaintId:long}/status")]
    public async Task<IActionResult> UpdateComplaint(int groupId,long complaintId,
        [FromBody] ManpowerComplaintStatusForm form,CancellationToken ct)
    {
        if(!await Supervisor(groupId,ct))return Forbid();
        if(form.Status is not ("Open" or "Under Review" or "Resolved"))
            return BadRequest(new{error="Invalid complaint status."});
        var complaint=await db.MmComplaints.FirstOrDefaultAsync(x=>x.Id==complaintId&&x.GroupId==groupId,ct);
        if(complaint==null)return NotFound();
        complaint.Status=form.Status;
        ManpowerAccess.Audit(db,Id,"ComplaintStatusChanged","Complaint",complaint.Id,form.Status);
        await db.SaveChangesAsync(ct);
        await hub.Clients.Group("manpower-"+groupId).SendAsync("GroupUpdate",new{kind="complaint",groupId,id=complaint.Id},ct);
        return Ok(new{complaint.Id,complaint.Status});
    }

    [HttpPost("work-notices")]
    public async Task<IActionResult> PublishWorkNotice([FromBody] ManpowerWorkNoticeForm form,CancellationToken ct)
    {
        var admin=await ManpowerAccess.Admin(db,Id,ct);
        if(!admin&&!await ManpowerAccess.AnySupervisor(db,Id,ct))return Forbid();
        if(string.IsNullOrWhiteSpace(form.Company)||form.Company.Length>150||
           string.IsNullOrWhiteSpace(form.Location)||form.Location.Length>250||
           form.Instructions?.Length>1200||form.Date.Year is < 2020 or > 2100||
           form.MemberIds==null||form.MemberIds.Count==0||form.MemberIds.Count>2000||
           form.MemberIds.Distinct().Count()!=form.MemberIds.Count)
            return BadRequest(new{error="Company, location, valid date and selected members required."});
        var eligible=await db.MmTeamUsers.Join(db.MmTeams,m=>m.TeamId,t=>t.Id,(m,t)=>new{m.UserId,t.Archived})
            .Where(x=>!x.Archived).Select(x=>x.UserId).Distinct().ToListAsync(ct);
        if(form.MemberIds.Any(x=>!eligible.Contains(x)))
            return BadRequest(new{error="Select registered active-team members only."});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var notice=new MmWorkNotice{
            AuthorId=Id,Company=form.Company.Trim(),Location=form.Location.Trim(),WorkDate=form.Date,
            ReportingTime=form.ReportingTime,Instructions=form.Instructions?.Trim()??""};
        db.MmWorkNotices.Add(notice);await db.SaveChangesAsync(ct);
        db.MmNoticeUsers.AddRange(form.MemberIds.Select(x=>new MmNoticeUser{NoticeId=notice.Id,UserId=x}));
        ManpowerAccess.Audit(db,Id,"PublicWorkNoticePublished","WorkNotice",notice.Id);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Ok(new{notice.Id});
    }

    [HttpGet("groups/{groupId:int}/photo")]
    public async Task<IActionResult> GroupPhoto(int groupId,CancellationToken ct)
    {
        if(!await Visible(groupId,ct))return Forbid();
        var name=await db.MmGroups.AsNoTracking().Where(x=>x.Id==groupId).Select(x=>x.ImagePath).FirstOrDefaultAsync(ct);
        if(string.IsNullOrEmpty(name))return NotFound();
        var path=ocr.PrivateFile("groups",name);
        return System.IO.File.Exists(path)?PhysicalFile(path,"image/jpeg"):NotFound();
    }
}
