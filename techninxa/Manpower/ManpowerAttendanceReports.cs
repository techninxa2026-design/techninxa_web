using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public static class ManpowerAttendanceReports
{
    // Query the selected work dates independently of room and mobile feed limits.
    public static async Task<ManpowerPage> LoadAsync(ManpowerDbContext db, bool admin, Guid? actor,
        DateTime start, DateTime? through, Guid? group, Guid? team, string? search, CancellationToken ct, bool reviewOnly=false)
    {
        var first=start.Date;
        var last=(through??start).Date;
        var page=new ManpowerPage {
            Admin=admin, UserId=actor, Date=first, ReportFrom=first, ReportTo=last,
            SelectedGroupId=group, SelectedTeamId=team, Search=search?.Trim()??""
        };
        var query=db.Attendance.AsNoTracking()
            .Where(a=>!a.IsSuperseded&&a.WorkDate>=first&&a.WorkDate<=last);
        if(group.HasValue)query=query.Where(a=>a.GroupId==group);
        if(team.HasValue)query=query.Where(a=>a.TeamId==team);
        if(!admin){
            if(actor is not Guid id || !await db.People.AsNoTracking()
                .AnyAsync(p=>p.Id==id&&p.IsActive&&p.DeletedAtUtc==null,ct))return page;
            // Export rights are restricted even for historical reports visible in a team feed.
            query=query.Where(a=>db.Groups.Any(g=>g.Id==a.GroupId&&!g.IsArchived)&&
                db.Assignments.Any(m=>m.GroupId==a.GroupId&&m.PersonId==id&&
                    ((!reviewOnly&&a.PublishedById==id&&
                        (a.TeamId==null?!db.GroupTeams.Any(l=>l.GroupId==a.GroupId):
                        db.GroupTeams.Any(l=>l.GroupId==a.GroupId&&l.TeamId==a.TeamId)&&
                        db.TeamMembers.Any(t=>t.TeamId==a.TeamId&&t.PersonId==id)))||(a.ReviewEngineerId==id&&m.Role=="engineer"))));
        }
        page.Attendance=await query.OrderBy(a=>a.WorkDate).ThenBy(a=>a.GroupName)
            .ThenBy(a=>a.TeamId).ThenBy(a=>a.PublishedAtUtc).ToListAsync(ct);
        if(page.Attendance.Count==0)return page;
        var ids=page.Attendance.Select(a=>a.Id).ToArray();
        var teamIds=page.Attendance.Select(a=>a.TeamId).OfType<Guid>().Distinct().ToArray();
        page.ReportTeamNames=await db.Teams.AsNoTracking().Where(t=>teamIds.Contains(t.Id))
            .ToDictionaryAsync(t=>t.Id,t=>t.Name,ct);
        page.Lines=await db.AttendanceLines.AsNoTracking().Where(l=>ids.Contains(l.AttendanceId))
            .OrderBy(l=>l.PersonName).ThenBy(l=>l.PersonId).ToListAsync(ct);
        if(page.Search.Length>0){
            var matched=page.Records.Select(a=>a.Id).ToHashSet();
            page.Attendance.RemoveAll(a=>!matched.Contains(a.Id));
            page.Lines.RemoveAll(l=>!matched.Contains(l.AttendanceId));
            ids=matched.ToArray();
        }
        page.Approvals=await db.Approvals.AsNoTracking().Where(a=>ids.Contains(a.AttendanceId))
            .OrderBy(a=>a.ApprovedAtUtc).ToListAsync(ct);
        return page;
    }

    public static string Filename(DateTime first,DateTime? last) =>
        (last??first).Date==first.Date ? $"Cytech_Attendance_{first:yyyy-MM-dd}.csv" :
            $"Cytech_Attendance_{first:yyyy-MM-dd}_to_{last:yyyy-MM-dd}.csv";

    private static string Cell(string? raw)
    {
        var value=(raw??"").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
        if(value.Length>0 && "=+-@".Contains(value[0]))value="'"+value;
        return "\""+value.Replace("\"","\"\"")+"\"";
    }

    public static byte[] Csv(ManpowerPage page)
    {
        var result=new StringBuilder("\uFEFFDate,Group,Team,Worker,Status,Working days,Regular hours,Overtime hours,Total hours,Permit number,Workplace,Company,Worked under,Published by,Review,Approved by\r\n");
        var lines=page.Lines.ToLookup(l=>l.AttendanceId);
        var approvals=page.Approvals.ToLookup(a=>a.AttendanceId);
        static string Hours(decimal x)=>x.ToString("0.##",CultureInfo.InvariantCulture);
        foreach(var report in page.Attendance){
            var reviewers=string.Join(", ",approvals[report.Id].Select(a=>a.EngineerName));
            var review=ManpowerAttendanceRouting.IsCytech(report)?"Published":reviewers.Length>0?"Approved":"Pending";
            foreach(var line in lines[report.Id]){
                result.AppendJoin(',',new[]{
                    report.WorkDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture), Cell(report.GroupName),
                    Cell(page.ReportTeam(report.TeamId)),Cell(line.PersonName),line.Present?"Present":"Absent",
                    line.Present&&line.Hours>=8m?"1":"0",Hours(line.Present?line.RegularHours:0),
                    Hours(line.Present?line.OvertimeHours:0),Hours(line.Present?line.Hours:0),
                    Cell(report.PermitCode),Cell(report.Workplace),Cell(report.WorkedUnderCompany),
                    Cell(report.ReviewEngineerName),Cell(report.PublisherName),review,Cell(reviewers)
                }).Append("\r\n");
            }
        }
        return Encoding.UTF8.GetBytes(result.ToString());
    }
}
