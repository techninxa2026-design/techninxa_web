using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

internal static class ManpowerAccess
{
    public static int Id(ClaimsPrincipal user)=>int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    public static Task<bool> Admin(ApplicationDbContext db,int user,CancellationToken ct=default)=>
        db.MmUsers.AnyAsync(x=>x.Id==user&&x.IsActive&&x.IsAdmin,ct);
    public static async Task<bool> Group(ApplicationDbContext db,int user,int groupId,CancellationToken ct=default)=>
        await Admin(db,user,ct)||await db.MmGroupUsers.AnyAsync(x=>x.GroupId==groupId&&x.UserId==user,ct);
    public static async Task<bool> Supervisor(ApplicationDbContext db,int user,int groupId,CancellationToken ct=default)=>
        await Admin(db,user,ct)||await db.MmGroupUsers.AnyAsync(x=>x.GroupId==groupId&&x.UserId==user&&x.Role=="supervisor",ct);
    public static Task<bool> Engineer(ApplicationDbContext db,int user,int groupId,CancellationToken ct=default)=>
        db.MmGroupUsers.AnyAsync(x=>x.GroupId==groupId&&x.UserId==user&&x.Role=="engineer",ct);
    public static Task<bool> AnySupervisor(ApplicationDbContext db,int user,CancellationToken ct=default)=>
        db.MmGroupUsers.AnyAsync(x=>x.UserId==user&&x.Role=="supervisor",ct);
    public static void Audit(ApplicationDbContext db,int actor,string action,string subject,long subjectId,string detail="")=>
        db.MmAudits.Add(new MmAudit{ActorId=actor,Action=action,Subject=subject,SubjectId=subjectId,
            Detail=detail.Length>800?detail[..800]:detail});
}

public sealed record ManpowerWorkerForm(string Name,string Username,decimal HourlyRate,string? Password);
public sealed record ManpowerTeamForm(int? Id,string Name,string Description,List<int> MemberIds);
public sealed record ManpowerGroupForm(int? Id,string Name,string Description);
public sealed record ManpowerGroupAssignment(int UserId,string Role,DateOnly AssignedOn);
public sealed record ManpowerAssignmentsForm(List<ManpowerGroupAssignment> Members);
public sealed record ManpowerOvertimeForm(decimal Multiplier);
public sealed record ManpowerMessageForm(string Text);
public sealed record ManpowerComplaintForm(string Text);
public sealed record ManpowerComplaintStatusForm(string Status);
public sealed record ManpowerWorkNoticeForm(string Company,string Location,DateOnly Date,
    TimeOnly ReportingTime,string Instructions,List<int> MemberIds);
public sealed record ManpowerAttendanceLineForm(int UserId,bool Present,decimal Hours);
public sealed record ManpowerAttendanceForm(DateOnly Date,string PermitToken,List<ManpowerAttendanceLineForm> Members);
