using System.Data;
using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed class WorkEventRuleException(string message) : Exception(message);

/// <summary>
/// Writes and date notifications are atomic. An event has a fixed Team boundary;
/// assigned workers are a validated subset of current active Team membership.
/// </summary>
public sealed class ManpowerWorkEventService(
    ManpowerDbContext db, ManpowerNotificationService notifications) {
    public const long DocumentLimit = 5 * 1024 * 1024;
    public static DateTime TodayInBangladesh => DateTime.UtcNow.AddHours(6).Date;

    public static object Summary(MmWorkEvent e,IEnumerable<Guid> memberIds,bool full=true,string teamName="",IReadOnlyDictionary<Guid,string>? names=null) => new {
        id=e.Id.ToString(),groupId=e.GroupId.ToString(),teamId=e.TeamId.ToString(),teamName,
        e.Title,startDate=e.StartDate.ToString("yyyy-MM-dd"),canViewDetails=full,
        canLinkAttendance=e.RequiredWorkerCount.HasValue&&e.EndedAtUtc==null,
        version=full?Convert.ToBase64String(e.RowVersion):null,
        description="",requiredWorkerCount=full?e.RequiredWorkerCount:null,
        completedWorkerCount=full?e.CompletedWorkerCount:0,
        endDate=full?e.PlannedEndDate?.ToString("yyyy-MM-dd"):null,
        endedAt=full?e.EndedAtUtc?.ToString("O"):null,
        createdAt=full?e.CreatedAtUtc.ToString("O"):"",
        createdByName=full?e.CreatedByName:"",
        memberIds=full?memberIds.Select(x=>x.ToString()).ToArray():Array.Empty<string>(),
        memberNames=full?memberIds.Distinct().ToDictionary(id=>id.ToString(),id=>names?.GetValueOrDefault(id)??"Former member"):new Dictionary<string,string>(),
        documentName=full?e.DocumentName:null,hasDocument=full&&!string.IsNullOrWhiteSpace(e.DocumentName)
    };

    private async Task<Guid[]> EventRecipients(Guid group,Guid team,CancellationToken ct) =>
        ManpowerTeamWorkspaceAccess.MemberIds(db,group,team)
            .Concat(await db.Assignments.AsNoTracking().Where(a=>a.GroupId==group&&a.Role=="engineer")
              .Select(a=>a.PersonId).ToArrayAsync(ct))
            .Concat(await notifications.GetActiveAdminIdsAsync(ct:ct)).Distinct().ToArray();

    private static async Task<(string name,string type,byte[] bytes)?> ValidateDocumentAsync(
        IFormFile? document, CancellationToken ct) {
        if(document is null || document.Length==0)return null;
        if(document.Length>DocumentLimit)throw new WorkEventRuleException("Document must be 5 MB or smaller.");
        var name=Path.GetFileName(document.FileName??"").Trim();
        if(name.Length is <1 or >180 || name.IndexOfAny(['/', '\\', '\0'])>=0)
            throw new WorkEventRuleException("Invalid document name.");
        var ext=Path.GetExtension(name).ToLowerInvariant();
        if(ext is not (".pdf" or ".docx" or ".doc" or ".txt" or ".png" or ".jpg" or ".jpeg"))
            throw new WorkEventRuleException("Accepted documents: PDF, Word, TXT, JPG or PNG.");
        using var ms=new MemoryStream();
        await document.CopyToAsync(ms,ct);
        var data=ms.ToArray();
        if(data.Length==0 || data.Length>DocumentLimit)
            throw new WorkEventRuleException("Invalid document size.");
        bool Prefix(params byte[] signature)=>data.Length>=signature.Length &&
            data.AsSpan(0,signature.Length).SequenceEqual(signature);
        string contentType;
        switch(ext){
            case ".pdf":
                if(!Prefix(0x25,0x50,0x44,0x46,0x2D))
                    throw new WorkEventRuleException("PDF document content is invalid.");
                contentType="application/pdf";break;
            case ".docx":
                if(!Prefix(0x50,0x4B))throw new WorkEventRuleException("Invalid Word document.");
                try{
                    using var archive=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read);
                    if(archive.GetEntry("[Content_Types].xml")==null ||
                       archive.GetEntry("word/document.xml")==null)
                        throw new WorkEventRuleException("Invalid Word document structure.");
                }catch(InvalidDataException){
                    throw new WorkEventRuleException("Invalid Word document structure.");
                }
                contentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document";break;
            case ".doc":
                if(!Prefix(0xD0,0xCF,0x11,0xE0,0xA1,0xB1,0x1A,0xE1))
                    throw new WorkEventRuleException("Invalid Word document signature.");
                contentType="application/msword";break;
            case ".txt":
                if(data.Contains((byte)0))throw new WorkEventRuleException("Invalid TXT document.");
                try{_=new UTF8Encoding(false,true).GetString(data);}
                catch(DecoderFallbackException){
                    throw new WorkEventRuleException("TXT documents must use UTF-8.");
                }
                contentType="text/plain";break;
            case ".png":
                if(!Prefix(137,80,78,71,13,10,26,10))
                    throw new WorkEventRuleException("Invalid PNG document.");
                contentType="image/png";break;
            default:
                if(!Prefix(0xFF,0xD8,0xFF))
                    throw new WorkEventRuleException("Invalid JPEG document.");
                contentType="image/jpeg";break;
        }
        return (name,contentType,data);
    }

    public async Task<MmWorkEvent> SaveAsync(Guid groupId,Guid teamId,
        string? title,DateTime startDate,DateTime? plannedEndDate,
        IEnumerable<Guid>? selectedMemberIds,IFormFile? document,Guid? actorId,
        string actorName,CancellationToken ct,int? requiredWorkerCount,Guid? editId,string? version) {
        title=(title??"").Trim();
        if(title.Length is <3 or >160)
            throw new WorkEventRuleException("Work event title must be 3–160 characters.");
        if(startDate==default || startDate.Date<TodayInBangladesh.AddYears(-1) ||
           startDate.Date>TodayInBangladesh.AddYears(5))
            throw new WorkEventRuleException("Choose a valid Work Event starting date.");
        if(plannedEndDate.HasValue &&
           (plannedEndDate.Value.Date<startDate.Date ||
            plannedEndDate.Value.Date>startDate.Date.AddYears(5)))
            throw new WorkEventRuleException("Ending date must be on or after the start date.");
        if(requiredWorkerCount is <1)throw new WorkEventRuleException("The worker target must be at least one.");
        var attachment=await ValidateDocumentAsync(document,ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(!db.GroupTeams.Any(link=>link.GroupId==groupId&&link.TeamId==teamId) ||
           !db.Groups.Any(group=>group.Id==groupId&&!group.IsArchived))
            throw new WorkEventRuleException("Choose an active Team linked to this Group.");
        var members=(selectedMemberIds??[]).Distinct().ToArray();
        var eligible=await ManpowerAttendanceRouting.WorkerIdsAsync(db,groupId,teamId,ct);
        if(members.Length==0 || members.Except(eligible).Any())
            throw new WorkEventRuleException("Select one or more currently assigned workers in this Team.");
        MmWorkEvent workEvent;
        var existing=new List<MmWorkEventMember>();
        if(editId is Guid id) {
            workEvent=await db.WorkEvents.SingleOrDefaultAsync(e=>e.Id==id&&e.GroupId==groupId&&e.TeamId==teamId,ct)
                ??throw new WorkEventRuleException("This work event is no longer available in this team.");
            if(workEvent.EndedAtUtc!=null)
                throw new WorkEventRuleException("Completed work events cannot be changed.");
            if(version!=Convert.ToBase64String(workEvent.RowVersion))
                throw new DbUpdateConcurrencyException();
            if(workEvent.StartDate!=startDate.Date)workEvent.StartReminderSentAtUtc=null;
            if(workEvent.PlannedEndDate!=plannedEndDate?.Date)workEvent.EndReminderSentAtUtc=null;
            existing=await db.WorkEventMembers.Where(m=>m.WorkEventId==id).ToListAsync(ct);
            db.WorkEventMembers.RemoveRange(existing.Where(m=>!members.Contains(m.PersonId)));
            // Advance the version even when only the crew changes.
            db.Entry(workEvent).Property(e=>e.Title).IsModified=true;
        }else{
            workEvent=new MmWorkEvent {GroupId=groupId,TeamId=teamId,CreatedById=actorId,CreatedByName=actorName};
            db.WorkEvents.Add(workEvent);
        }
        workEvent.Title=title;
        workEvent.StartDate=startDate.Date;
        workEvent.PlannedEndDate=plannedEndDate?.Date;
        // Only use the initial crew size as a default when creating a new PO.
        workEvent.RequiredWorkerCount=requiredWorkerCount??(editId.HasValue?workEvent.RequiredWorkerCount:members.Length);
        if(attachment is { } upload){
            workEvent.DocumentName=upload.name;
            workEvent.DocumentType=upload.type;
            workEvent.DocumentBytes=upload.bytes;
        }
        db.WorkEventMembers.AddRange(members.Except(existing.Select(m=>m.PersonId)).Select(idToAdd=>new MmWorkEventMember {
            WorkEventId=workEvent.Id,PersonId=idToAdd
        }));
        var announcement=$"Work event: {title} starts {startDate:yyyy-MM-dd}";
        if(editId.HasValue){
            var post=await db.Events.FirstOrDefaultAsync(e=>e.GroupId==groupId&&e.TeamId==teamId&&
                e.Kind=="workevent"&&e.ReferenceId==workEvent.Id,ct);
            if(post!=null)post.Text=announcement;
        }else{
            db.Events.Add(new MmEvent{GroupId=groupId,TeamId=teamId,AuthorId=actorId,
                Kind="workevent",ReferenceId=workEvent.Id,Text=announcement});
        }
        await db.SaveChangesAsync(ct);
        if(editId.HasValue)await LoadProgressAsync([workEvent],ct);
        if(workEvent.RequiredWorkerCount is int target&&workEvent.CompletedWorkerCount>=target){
            await CompleteAsync(workEvent,actorId,actorName,ct);
        }else{
            var recipients=await EventRecipients(groupId,teamId,ct);
            await notifications.EnqueueSystemEventAsync(editId.HasValue?"Work event updated":"New work event scheduled",
                $"{title} starts {startDate:dd MMM yyyy}.",
                "operations","important",actorId,actorName,recipients,groupId,ct,teamId,workEvent.Id);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return workEvent;
    }

    public async Task FinishAsync(MmWorkEvent workEvent,Guid? actorId,
        string actorName,CancellationToken ct=default) {
        if(workEvent.EndedAtUtc!=null)
            throw new WorkEventRuleException("This work event is already ended.");
        if(workEvent.RequiredWorkerCount.HasValue)throw new WorkEventRuleException("This PO event ends automatically when its required workers have approved attendance.");
        if(workEvent.StartDate.Date>TodayInBangladesh)
            throw new WorkEventRuleException("Cannot end a work event before its starting date.");
        if(workEvent.PlannedEndDate is DateTime expected &&
           expected.Date>TodayInBangladesh)
            throw new WorkEventRuleException("The planned ending date has not arrived.");
        await CompleteAsync(workEvent,actorId,actorName,ct);
    }

    // Legacy clients may explicitly link one PO. Current clients omit the picker.
    public async Task<bool> IsValidAttendanceEventAsync(Guid id,Guid groupId,Guid? teamId,DateTime date,CancellationToken ct) =>
        await db.WorkEvents.AnyAsync(e=>e.Id==id&&e.GroupId==groupId&&e.TeamId==teamId&&
            e.RequiredWorkerCount!=null&&e.EndedAtUtc==null&&e.StartDate<=date.Date&&date.Date<=TodayInBangladesh,ct);

    // Count memberships, not shifts. Overlapping POs each get one credit per worker.
    private IQueryable<MmWorkEventMember> CompletedWorkers(Guid[] eventIds) {
        var today=TodayInBangladesh;
        return from member in db.WorkEventMembers
               join po in db.WorkEvents on member.WorkEventId equals po.Id
               where eventIds.Contains(po.Id) &&
                   db.AttendanceLines.Any(line=>line.PersonId==member.PersonId&&line.Present&&line.Hours>0&&
                       db.Attendance.Any(a=>a.Id==line.AttendanceId&&!a.IsSuperseded&&
                           a.GroupId==po.GroupId&&a.TeamId==po.TeamId&&a.WorkDate>=po.StartDate&&a.WorkDate<=today&&
                           (a.WorkEventId==po.Id||(a.AutoCreditWorkEvents&&a.PublishedAtUtc>=po.CreatedAtUtc))&&
                           ((a.ReviewEngineerId==null&&a.ReviewEngineerName=="Cytech")||
                               db.Approvals.Any(ap=>ap.AttendanceId==a.Id))))
               select member;
    }

    public async Task LoadProgressAsync(IEnumerable<MmWorkEvent> items,CancellationToken ct=default) {
        var active=items.Where(e=>e.RequiredWorkerCount.HasValue&&e.EndedAtUtc==null).ToArray();
        if(active.Length==0)return;
        var ids=active.Select(e=>e.Id).ToArray();
        var counts=await CompletedWorkers(ids).GroupBy(m=>m.WorkEventId)
            .Select(g=>new {Id=g.Key,Count=g.Count()}).ToDictionaryAsync(g=>g.Id,g=>g.Count,ct);
        foreach(var item in active)item.CompletedWorkerCount=Math.Min(item.RequiredWorkerCount!.Value,counts.GetValueOrDefault(item.Id));
    }

    // Run inside the approval or publication transaction, after saving attendance.
    public async Task TryAutoCompleteAsync(MmAttendance report,Guid? actorId,string actorName,CancellationToken ct=default) {
        if(report.TeamId is not Guid team || report.IsSuperseded || report.WorkDate>TodayInBangladesh)return;
        var open=await db.WorkEvents.Where(e=>e.GroupId==report.GroupId&&e.TeamId==team&&
            e.EndedAtUtc==null&&e.RequiredWorkerCount!=null&&e.StartDate<=report.WorkDate&&
            (report.WorkEventId==null||e.Id==report.WorkEventId))
            .OrderBy(e=>e.StartDate).ThenBy(e=>e.CreatedAtUtc).ThenBy(e=>e.Id).ToListAsync(ct);
        if(open.Count==0)return;
        await LoadProgressAsync(open,ct);
        foreach(var item in open.Where(e=>e.CompletedWorkerCount>=e.RequiredWorkerCount!.Value))
            await CompleteAsync(item,actorId,actorName,ct);
    }

    private async Task CompleteAsync(MmWorkEvent workEvent,Guid? actorId,string actorName,CancellationToken ct) {
        workEvent.EndedAtUtc=DateTime.UtcNow;
        workEvent.EndedById=actorId;
        db.Events.Add(new MmEvent{GroupId=workEvent.GroupId,TeamId=workEvent.TeamId,
            AuthorId=actorId,Kind="workevent",ReferenceId=workEvent.Id,
            Text=$"Work event ended: {workEvent.Title}"});
        var recipients=await EventRecipients(workEvent.GroupId,workEvent.TeamId,ct);
        await notifications.EnqueueSystemEventAsync("Work event ended",
            $"{workEvent.Title} has completed.",
            "operations","important",actorId,actorName,recipients,workEvent.GroupId,ct,
            workEvent.TeamId,workEvent.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task SendDueRemindersAsync(CancellationToken ct) {
        var today=TodayInBangladesh;
        // SQL Serializable and tracked stamps prevent duplicate reminders from
        // concurrently running replicas and retry only if the transaction fails.
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var due=await db.WorkEvents
            .Where(e=>e.EndedAtUtc==null &&
                ((e.StartDate<=today && e.StartReminderSentAtUtc==null) ||
                 (e.PlannedEndDate!=null && e.PlannedEndDate<=today &&
                   e.EndReminderSentAtUtc==null)))
            .OrderBy(e=>e.StartDate).Take(100).ToListAsync(ct);
        foreach(var item in due) {
            // Missing Team links make old reminders invisible; never notify a
            // deleted Team or Group.
            if(!db.GroupTeams.Any(l=>l.GroupId==item.GroupId&&l.TeamId==item.TeamId) ||
               !db.Groups.Any(g=>g.Id==item.GroupId&&!g.IsArchived))continue;
            var recipients=await EventRecipients(item.GroupId,item.TeamId,ct);
            if(item.StartDate<=today && item.StartReminderSentAtUtc==null){
                item.StartReminderSentAtUtc=DateTime.UtcNow;
                await notifications.EnqueueSystemEventAsync("Work event starting",
                    $"{item.Title} starts {item.StartDate:dd MMM yyyy}.",
                    "operations","important",item.CreatedById,"Cytech Work Events",
                    recipients,item.GroupId,ct,item.TeamId,item.Id);
            }
            if(item.PlannedEndDate<=today && item.EndReminderSentAtUtc==null){
                item.EndReminderSentAtUtc=DateTime.UtcNow;
                await notifications.EnqueueSystemEventAsync("Work event ending date",
                    $"{item.Title} is due for review.",
                    "operations","important",item.CreatedById,"Cytech Work Events",
                    recipients,item.GroupId,ct,item.TeamId,item.Id);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

public sealed class ManpowerWorkEventReminderWorker(
    IServiceScopeFactory scopes,ILogger<ManpowerWorkEventReminderWorker> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken token) {
        while(!token.IsCancellationRequested) {
            try {
                using var scope=scopes.CreateScope();
                var service=scope.ServiceProvider.GetRequiredService<ManpowerWorkEventService>();
                await service.SendDueRemindersAsync(token);
            }catch(OperationCanceledException) when(token.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogWarning(ex,"Work Event reminder retry on next interval");}
            try{await Task.Delay(TimeSpan.FromMinutes(10),token);}
            catch(OperationCanceledException){break;}
        }
    }
}

