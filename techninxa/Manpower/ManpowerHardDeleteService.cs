using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

/// <summary>
/// Explicit Admin hard delete. No soft-delete, archive, or orphaned SQL children.
/// Attendance deletion irreversibly changes payroll totals and removes permits.
/// </summary>
public sealed class ManpowerHardDeleteService(
    ManpowerDbContext db, ManpowerPermitReader permitReader) {

    private static async Task DeleteNotificationsAsync(ManpowerDbContext db,
        IQueryable<MmNotification> selection,CancellationToken ct) {
        var ids=await selection.Select(n=>n.Id).ToArrayAsync(ct);
        if(ids.Length==0)return;
        var outboxIds=await db.PushOutbox.Where(o=>ids.Contains(o.NotificationId))
            .Select(o=>o.Id).ToArrayAsync(ct);
        await db.PushDeliveries.Where(d=>outboxIds.Contains(d.OutboxId)).ExecuteDeleteAsync(ct);
        await db.PushOutbox.Where(o=>ids.Contains(o.NotificationId)).ExecuteDeleteAsync(ct);
        await db.NotificationRecipients.Where(n=>ids.Contains(n.NotificationId)).ExecuteDeleteAsync(ct);
        await db.Notifications.Where(n=>ids.Contains(n.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task<int> DeleteAttendanceAsync(IQueryable<MmAttendance> items,
        List<string> orphanedEvidence,CancellationToken ct) {
        var rows=await items.Select(a=>new{a.Id,a.PermitPhotoPath}).ToListAsync(ct);
        if(rows.Count==0)return 0;
        var ids=rows.Select(a=>a.Id).ToArray();
        orphanedEvidence.AddRange(rows.Where(a=>!string.IsNullOrWhiteSpace(a.PermitPhotoPath))
            .Select(a=>a.PermitPhotoPath));
        await db.Approvals.Where(a=>ids.Contains(a.AttendanceId)).ExecuteDeleteAsync(ct);
        await db.AttendanceLines.Where(a=>ids.Contains(a.AttendanceId)).ExecuteDeleteAsync(ct);
        await db.Events.Where(e=>e.Kind=="attendance"&&
            e.ReferenceId!=null&&ids.Contains(e.ReferenceId.Value)).ExecuteDeleteAsync(ct);
        return await db.Attendance.Where(a=>ids.Contains(a.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task DeleteWorkEventsAsync(IQueryable<MmWorkEvent> items,
        CancellationToken ct) {
        var ids=await items.Select(e=>e.Id).ToArrayAsync(ct);
        if(ids.Length==0)return;
        await DeleteNotificationsAsync(db,db.Notifications.Where(n=>
            n.WorkEventId!=null&&ids.Contains(n.WorkEventId.Value)),ct);
        await db.WorkEventMembers.Where(m=>ids.Contains(m.WorkEventId)).ExecuteDeleteAsync(ct);
        await db.Events.Where(e=>e.Kind=="workevent"&&e.ReferenceId!=null&&
            ids.Contains(e.ReferenceId.Value)).ExecuteDeleteAsync(ct);
        await db.WorkEvents.Where(e=>ids.Contains(e.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task DeleteNoticesAsync(IQueryable<MmWorkNotice> selection,CancellationToken ct) {
        var ids=await selection.Select(n=>n.Id).ToArrayAsync(ct);
        if(ids.Length==0)return;
        await db.WorkNoticeMembers.Where(m=>ids.Contains(m.NoticeId)).ExecuteDeleteAsync(ct);
        await db.WorkNotices.Where(n=>ids.Contains(n.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task DeleteRecordsAsync(Guid? groupId,Guid? teamId,
        List<string> evidence,CancellationToken ct) {
        IQueryable<MmWorkEvent> eventQuery=db.WorkEvents;
        IQueryable<MmAttendance> attendanceQuery=db.Attendance;
        IQueryable<MmComplaint> complaintQuery=db.Complaints;
        IQueryable<MmEvent> chatQuery=db.Events;
        IQueryable<MmTeamNotice> noticeQuery=db.TeamNotices;
        IQueryable<MmWorkNotice> publicQuery=db.WorkNotices;
        IQueryable<MmNotification> notificationQuery=db.Notifications;
        if(groupId is Guid g){
            eventQuery=eventQuery.Where(x=>x.GroupId==g);
            attendanceQuery=attendanceQuery.Where(x=>x.GroupId==g);
            complaintQuery=complaintQuery.Where(x=>x.GroupId==g);
            chatQuery=chatQuery.Where(x=>x.GroupId==g);
            noticeQuery=noticeQuery.Where(x=>x.GroupId==g);
            publicQuery=publicQuery.Where(x=>x.GroupId==g);
            notificationQuery=notificationQuery.Where(x=>x.GroupId==g);
        }else if(teamId is Guid t){
            eventQuery=eventQuery.Where(x=>x.TeamId==t);
            attendanceQuery=attendanceQuery.Where(x=>x.TeamId==t);
            complaintQuery=complaintQuery.Where(x=>x.TeamId==t);
            chatQuery=chatQuery.Where(x=>x.TeamId==t);
            noticeQuery=noticeQuery.Where(x=>x.TeamId==t);
            publicQuery=publicQuery.Where(x=>x.TeamId==t);
            notificationQuery=notificationQuery.Where(x=>x.TeamId==t);
        }else throw new ArgumentException("Team or Group scope is required.");
        await DeleteWorkEventsAsync(eventQuery,ct);
        await DeleteAttendanceAsync(attendanceQuery,evidence,ct);
        await DeleteNoticesAsync(publicQuery,ct);
        await complaintQuery.ExecuteDeleteAsync(ct);
        await noticeQuery.ExecuteDeleteAsync(ct);
        await chatQuery.ExecuteDeleteAsync(ct);
        await DeleteNotificationsAsync(db,notificationQuery,ct);
    }

    private void RemovePermitFiles(IEnumerable<string> paths) {
        foreach(var old in paths.Distinct()){
            // Evidence files are managed under the permit reader's private root.
            // Never remove arbitrary paths from a database field.
            var name=Path.GetFileName(old);
            if(!string.Equals(name,old,StringComparison.Ordinal) ||
               !System.Text.RegularExpressions.Regex.IsMatch(name,
                 @"^[a-fA-F0-9]{32}\.(png|jpg|jpeg|webp)$"))continue;
            var path=Path.Combine(permitReader.EvidenceRoot,name);
            try{if(File.Exists(path))File.Delete(path);}catch(IOException){/* SQL is authoritative. */}
        }
    }

    // Records also includes historical group reports without a team. The report ID
    // is the only deletion key, independent of current team links or list filters.
    public async Task<bool> DeleteAttendanceReportAsync(Guid id,CancellationToken ct) {
        var evidence=new List<string>();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        IQueryable<MmAttendance> reports=db.Attendance;
        if(db.Database.IsSqlServer())
            reports=db.Attendance.FromSqlRaw("SELECT * FROM [MmAttendance] WITH (UPDLOCK, HOLDLOCK)");
        var deleted=await DeleteAttendanceAsync(reports.Where(a=>a.Id==id),evidence,ct);
        if(deleted!=1)return false;
        if(evidence.Count>0 && await db.Attendance.AnyAsync(a=>a.PermitPhotoPath==evidence[0],ct))
            evidence.Clear();
        await tx.CommitAsync(ct);
        RemovePermitFiles(evidence);
        return true;
    }

    public async Task<bool> DeleteTeamItemAsync(Guid groupId,Guid teamId,
        string kind,Guid id,CancellationToken ct) {
        if(!db.GroupTeams.Any(link=>link.GroupId==groupId&&link.TeamId==teamId))
            return false;
        var oldEvidence=new List<string>();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var deleted=kind switch {
            "chat"=>await db.Events.Where(e=>e.Id==id&&e.Kind=="chat"&&
                e.GroupId==groupId&&e.TeamId==teamId).ExecuteDeleteAsync(ct),
            "issue"=>await DeleteIssueAsync(groupId,teamId,id,ct),
            "notice"=>await DeleteTeamNoticeAsync(groupId,teamId,id,ct),
            "attendance"=>await DeleteAttendanceAsync(db.Attendance.Where(a=>
                a.Id==id&&a.GroupId==groupId&&a.TeamId==teamId),oldEvidence,ct),
            "workevent"=>await DeleteSingleWorkEventAsync(groupId,teamId,id,ct),
            _=>0
        };
        await tx.CommitAsync(ct);
        RemovePermitFiles(oldEvidence);
        return deleted!=0;
    }

    private async Task<int> DeleteIssueAsync(Guid groupId,Guid teamId,Guid id,CancellationToken ct){
        var count=await db.Complaints.Where(c=>c.Id==id&&c.GroupId==groupId&&c.TeamId==teamId)
            .ExecuteDeleteAsync(ct);
        if(count!=0)await db.Events.Where(e=>e.Kind=="complaint"&&e.GroupId==groupId&&
            e.TeamId==teamId&&e.ReferenceId==id).ExecuteDeleteAsync(ct);
        return count;
    }

    private async Task<int> DeleteTeamNoticeAsync(Guid groupId,Guid teamId,Guid id,CancellationToken ct){
        var count=await db.TeamNotices.Where(n=>n.Id==id&&n.GroupId==groupId&&n.TeamId==teamId)
            .ExecuteDeleteAsync(ct);
        if(count!=0)await db.Events.Where(e=>e.Kind=="notice"&&e.GroupId==groupId&&
            e.TeamId==teamId&&e.ReferenceId==id).ExecuteDeleteAsync(ct);
        return count;
    }

    private async Task<int> DeleteSingleWorkEventAsync(Guid groupId,Guid teamId,Guid id,CancellationToken ct){
        var matching=db.WorkEvents.Where(e=>e.Id==id&&e.GroupId==groupId&&e.TeamId==teamId);
        if(!await matching.AnyAsync(ct))return 0;
        await DeleteWorkEventsAsync(matching,ct);
        return 1;
    }

    public async Task<bool> DeleteGroupAsync(Guid groupId,CancellationToken ct){
        var group=await db.Groups.AsNoTracking().SingleOrDefaultAsync(g=>g.Id==groupId,ct);
        if(group==null)return false;
        var files=new List<string>();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await DeleteRecordsAsync(groupId,null,files,ct);
        await db.Appeals.Where(a=>a.GroupId==groupId).ExecuteDeleteAsync(ct);
        var teamIds=await db.GroupTeams.Where(x=>x.GroupId==groupId).Select(x=>x.TeamId).ToArrayAsync(ct);
        await db.GroupTeams.Where(x=>x.GroupId==groupId).ExecuteDeleteAsync(ct);
        if(teamIds.Length>0)await ManpowerGroupTeamService.ReleaseUnusedAsync(db,teamIds,ct);
        await db.Assignments.Where(x=>x.GroupId==groupId).ExecuteDeleteAsync(ct);
        await db.Groups.Where(g=>g.Id==groupId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        RemovePermitFiles(files);
        if(!string.IsNullOrWhiteSpace(group.ImagePath) &&
           System.Text.RegularExpressions.Regex.IsMatch(group.ImagePath,
               @"^[a-fA-F0-9]{32}\.(png|jpg|webp)$")){
            var path=Path.Combine(permitReader.EvidenceRoot,"groups",group.ImagePath);
            try{if(File.Exists(path))File.Delete(path);}catch(IOException){/* Server log can be cleaned separately. */}
        }
        return true;
    }

    // Team deletion must also purge its otherwise orphaned Team workspaces.
    public async Task DeleteTeamWorkspacesAsync(Guid teamId,CancellationToken ct){
        var files=new List<string>();
        await DeleteRecordsAsync(null,teamId,files,ct);
        RemovePermitFiles(files);
    }
}
