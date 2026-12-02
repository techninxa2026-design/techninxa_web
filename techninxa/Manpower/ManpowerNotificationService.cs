using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed class ManpowerNotificationService(ManpowerDbContext db) {
    public static readonly string[] Categories = ["general", "operations", "maintenance", "safety"];
    public static readonly string[] Priorities = ["normal", "important", "urgent"];

    public async Task<ManpowerNotificationCreateResult> CreateAsync(
        Guid? authorId, string authorName, string? title, string? message,
        string? category, string? priority, string? audience, Guid? groupId,
        IReadOnlyCollection<Guid>? personIds, CancellationToken ct = default) {
        var cleanTitle=(title??"").Trim();
        var cleanMessage=(message??"").Trim();
        var cleanCategory=(category??"general").Trim().ToLowerInvariant();
        var cleanPriority=(priority??"normal").Trim().ToLowerInvariant();
        var cleanAudience=(audience??"all").Trim().ToLowerInvariant();
        var cleanAuthorName=(authorName??"").Trim();
        if(cleanTitle.Length is <3 or >120)
            return ManpowerNotificationCreateResult.Invalid("Title must be 3–120 characters.");
        if(cleanMessage.Length is <1 or >2000)
            return ManpowerNotificationCreateResult.Invalid("Message must be 1–2000 characters.");
        if(!Categories.Contains(cleanCategory))
            return ManpowerNotificationCreateResult.Invalid("Choose a valid notification category.");
        if(!Priorities.Contains(cleanPriority))
            return ManpowerNotificationCreateResult.Invalid("Choose a valid notification priority.");
        if(cleanAudience is not ("all" or "group" or "people"))
            return ManpowerNotificationCreateResult.Invalid("Choose a valid audience.");

        List<Guid> recipients;
        Guid? selectedGroup=null;
        if(cleanAudience=="all") {
            recipients=await db.People.AsNoTracking()
                .Where(p=>p.IsActive&&p.DeletedAtUtc==null)
                .Select(p=>p.Id).ToListAsync(ct);
        } else if(cleanAudience=="group") {
            if(groupId is not Guid id ||
               !await db.Groups.AnyAsync(g=>g.Id==id&&!g.IsArchived,ct))
                return ManpowerNotificationCreateResult.Invalid("Choose an active group.");
            selectedGroup=id;
            recipients=await db.Assignments.AsNoTracking()
                .Where(a=>a.GroupId==id&&db.People.Any(p=>p.Id==a.PersonId&&
                    p.IsActive&&p.DeletedAtUtc==null))
                .Select(a=>a.PersonId).Distinct().ToListAsync(ct);
        } else {
            var requested=(personIds??[]).Where(id=>id!=Guid.Empty).Distinct().ToList();
            if(requested.Count is <1 or >500)
                return ManpowerNotificationCreateResult.Invalid("Select between 1 and 500 workers.");
            recipients=await db.People.AsNoTracking()
                .Where(p=>requested.Contains(p.Id)&&p.IsActive&&p.DeletedAtUtc==null)
                .Select(p=>p.Id).ToListAsync(ct);
            if(recipients.Count!=requested.Count)
                return ManpowerNotificationCreateResult.Invalid("One or more selected workers are no longer active.");
        }
        if(recipients.Count==0)
            return ManpowerNotificationCreateResult.Invalid("There are no active workers in this audience.");

        var row=new MmNotification {
            Title=cleanTitle, Message=cleanMessage, Category=cleanCategory,
            Priority=cleanPriority, AudienceType=cleanAudience, GroupId=selectedGroup,
            CreatedById=authorId, CreatedByName=cleanAuthorName[..Math.Min(120,cleanAuthorName.Length)],
            CreatedAtUtc=DateTime.UtcNow
        };
        db.Notifications.Add(row);
        db.NotificationRecipients.AddRange(recipients.Select(personId=>
            new MmNotificationRecipient {NotificationId=row.Id,PersonId=personId}));
        await db.SaveChangesAsync(ct);
        return new ManpowerNotificationCreateResult(row,recipients.Count,null);
    }

    public async Task<List<ManpowerNotificationInboxItem>> GetInboxAsync(
        Guid personId, bool unreadOnly=false, int take=100, CancellationToken ct=default) {
        var query=from receipt in db.NotificationRecipients.AsNoTracking()
                  join notice in db.Notifications.AsNoTracking()
                      on receipt.NotificationId equals notice.Id
                  join groupRow in db.Groups.AsNoTracking()
                      on notice.GroupId equals (Guid?)groupRow.Id into groupJoin
                  from groupRow in groupJoin.DefaultIfEmpty()
                  where receipt.PersonId==personId && (!unreadOnly||receipt.ReadAtUtc==null)
                  orderby notice.CreatedAtUtc descending
                  select new ManpowerNotificationInboxItem {
                      Id=notice.Id, Title=notice.Title, Message=notice.Message,
                      Category=notice.Category, Priority=notice.Priority,
                      AudienceType=notice.AudienceType, GroupId=notice.GroupId,
                      GroupName=groupRow==null?null:groupRow.Name,
                      CreatedByName=notice.CreatedByName, CreatedAtUtc=notice.CreatedAtUtc,
                      IsRead=receipt.ReadAtUtc!=null, ReadAtUtc=receipt.ReadAtUtc
                  };
        return await query.Take(Math.Clamp(take,1,200)).ToListAsync(ct);
    }

    public Task<int> CountUnreadAsync(Guid personId,CancellationToken ct=default) =>
        db.NotificationRecipients.AsNoTracking()
            .CountAsync(r=>r.PersonId==personId&&r.ReadAtUtc==null,ct);

    public async Task<List<ManpowerNotificationSentItem>> GetSentAsync(
        Guid? authorId,int take=100,CancellationToken ct=default) {
        var query=from notice in db.Notifications.AsNoTracking()
                  join groupRow in db.Groups.AsNoTracking()
                      on notice.GroupId equals (Guid?)groupRow.Id into groupJoin
                  from groupRow in groupJoin.DefaultIfEmpty()
                  where notice.CreatedById==authorId
                  orderby notice.CreatedAtUtc descending
                  select new ManpowerNotificationSentItem {
                      Id=notice.Id, Title=notice.Title, Message=notice.Message,
                      Category=notice.Category, Priority=notice.Priority,
                      AudienceType=notice.AudienceType, GroupId=notice.GroupId,
                      GroupName=groupRow==null?null:groupRow.Name,
                      CreatedByName=notice.CreatedByName, CreatedAtUtc=notice.CreatedAtUtc,
                      RecipientCount=db.NotificationRecipients.Count(r=>r.NotificationId==notice.Id),
                      UnreadCount=db.NotificationRecipients.Count(r=>r.NotificationId==notice.Id&&r.ReadAtUtc==null)
                  };
        return await query.Take(Math.Clamp(take,1,200)).ToListAsync(ct);
    }

    public async Task<bool> MarkReadAsync(Guid personId,Guid notificationId,CancellationToken ct=default) {
        var receipt=await db.NotificationRecipients.SingleOrDefaultAsync(
            r=>r.PersonId==personId&&r.NotificationId==notificationId,ct);
        if(receipt is null)return false;
        if(receipt.ReadAtUtc is null) {
            receipt.ReadAtUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    public async Task MarkAllReadAsync(Guid personId,CancellationToken ct=default) {
        var unread=await db.NotificationRecipients.Where(
            r=>r.PersonId==personId&&r.ReadAtUtc==null).ToListAsync(ct);
        if(unread.Count==0)return;
        var now=DateTime.UtcNow;
        foreach(var receipt in unread)receipt.ReadAtUtc=now;
        await db.SaveChangesAsync(ct);
    }
}

public sealed record ManpowerNotificationCreateResult(
    MmNotification? Notification,int RecipientCount,string? Error) {
    public static ManpowerNotificationCreateResult Invalid(string error)=>new(null,0,error);
}

public sealed class ManpowerNotificationInboxItem {
    public Guid Id { get; init; }
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public string Category { get; init; } = "general";
    public string Priority { get; init; } = "normal";
    public string AudienceType { get; init; } = "all";
    public Guid? GroupId { get; init; }
    public string? GroupName { get; init; }
    public string CreatedByName { get; init; } = "";
    public DateTime CreatedAtUtc { get; init; }
    public bool IsRead { get; init; }
    public DateTime? ReadAtUtc { get; init; }
}

public sealed class ManpowerNotificationSentItem {
    public Guid Id { get; init; }
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public string Category { get; init; } = "general";
    public string Priority { get; init; } = "normal";
    public string AudienceType { get; init; } = "all";
    public Guid? GroupId { get; init; }
    public string? GroupName { get; init; }
    public string CreatedByName { get; init; } = "";
    public DateTime CreatedAtUtc { get; init; }
    public int RecipientCount { get; init; }
    public int UnreadCount { get; init; }
}
