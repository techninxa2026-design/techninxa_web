using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed class ManpowerNotificationService(
    ManpowerDbContext db, ILogger<ManpowerNotificationService> logger) {
    public static readonly string[] Categories = ["general", "operations", "maintenance", "safety"];
    public static readonly string[] Priorities = ["normal", "important", "urgent"];

    public Task<List<Guid>> GetActiveAdminIdsAsync(Guid? excludingPersonId = null,
        CancellationToken ct = default) => db.People.AsNoTracking()
        .Where(person => person.IsManpowerAdmin && person.IsActive && person.DeletedAtUtc == null &&
            (excludingPersonId == null || person.Id != excludingPersonId))
        .Select(person => person.Id).ToListAsync(ct);

    public async Task<List<Guid>> GetActiveGroupRecipientIdsAsync(Guid groupId,
        string[]? roles = null, Guid? excludingPersonId = null, CancellationToken ct = default) {
        var query = from assignment in db.Assignments.AsNoTracking()
                    join person in db.People.AsNoTracking() on assignment.PersonId equals person.Id
                    where assignment.GroupId == groupId && person.IsActive && person.DeletedAtUtc == null &&
                        (excludingPersonId == null || person.Id != excludingPersonId)
                    select new { assignment.PersonId, assignment.Role };
        if (roles is { Length: > 0 }) query = query.Where(row => roles.Contains(row.Role));
        return await query.Select(row => row.PersonId).Distinct().ToListAsync(ct);
    }

    /// <summary>
    /// Adds a role-targeted activity alert to the current DbContext without saving.
    /// Call this before the business operation's SaveChanges so the event and action
    /// are committed together.
    /// </summary>
    public async Task<int> EnqueueSystemEventAsync(string? title, string? message,
        string category, string priority, Guid? actorId, string actorName,
        IEnumerable<Guid> recipientIds, Guid? groupId = null, CancellationToken ct = default,
        Guid? teamId = null, Guid? workEventId = null) {
        var cleanTitle = (title ?? "").Trim();
        var cleanMessage = (message ?? "").Trim();
        var cleanActorName = string.IsNullOrWhiteSpace(actorName) ? "Cytech Manpower system" : actorName.Trim();
        if (cleanTitle.Length == 0 || cleanMessage.Length == 0) return 0;
        if (!Categories.Contains(category) || !Priorities.Contains(priority))
            throw new ArgumentException("Invalid system notification category or priority.");

        var requested = recipientIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (requested.Length == 0) return 0;
        var recipients = await db.People.AsNoTracking()
            .Where(person => requested.Contains(person.Id) && person.IsActive && person.DeletedAtUtc == null)
            .Select(person => person.Id).Distinct().ToListAsync(ct);
        if (recipients.Count == 0) return 0;

        var notification = new MmNotification {
            Title = cleanTitle[..Math.Min(120, cleanTitle.Length)],
            Message = cleanMessage[..Math.Min(2000, cleanMessage.Length)],
            Category = category,
            Priority = priority,
            AudienceType = "system",
            GroupId = groupId,
            TeamId = teamId,
            WorkEventId = workEventId,
            CreatedById = actorId,
            CreatedByName = cleanActorName[..Math.Min(120, cleanActorName.Length)],
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Notifications.Add(notification);
        db.NotificationRecipients.AddRange(recipients.Select(personId =>
            new MmNotificationRecipient { NotificationId = notification.Id, PersonId = personId }));
        return recipients.Count;
    }

    /// <summary>Publishes a system event after a separately committed operation.</summary>
    public async Task<int> PublishSystemEventAsync(string? title, string? message,
        string category, string priority, Guid? actorId, string actorName,
        IEnumerable<Guid> recipientIds, Guid? groupId = null, CancellationToken ct = default,
        Guid? teamId = null, Guid? workEventId = null) {
        try {
            var count = await EnqueueSystemEventAsync(title, message, category, priority,
                actorId, actorName, recipientIds, groupId, ct, teamId, workEventId);
            if (count > 0) await db.SaveChangesAsync(ct);
            return count;
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            logger.LogWarning(ex, "Could not save Manpower system notification {Title}.", title);
            return 0;
        }
    }

    public async Task<int> EnqueueForAdminsAsync(string title, string message,
        string category, string priority, Guid? actorId, string actorName,
        Guid? groupId = null, CancellationToken ct = default, Guid? teamId = null) {
        var admins = await GetActiveAdminIdsAsync(actorId, ct);
        return await EnqueueSystemEventAsync(title, message, category, priority,
            actorId, actorName, admins, groupId, ct, teamId);
    }

    public async Task<int> PublishToAdminsAsync(string title, string message,
        string category, string priority, Guid? actorId, string actorName,
        Guid? groupId = null, CancellationToken ct = default, Guid? teamId = null) {
        try {
            var admins = await GetActiveAdminIdsAsync(actorId, ct);
            return await PublishSystemEventAsync(title, message, category, priority,
                actorId, actorName, admins, groupId, ct, teamId);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            logger.LogWarning(ex, "Could not resolve admin recipients for Manpower notification {Title}.", title);
            return 0;
        }
    }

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
                      AudienceType=notice.AudienceType, GroupId=notice.GroupId, TeamId=notice.TeamId,
                      WorkEventId=notice.WorkEventId,
                      GroupName=groupRow==null?null:groupRow.Name,
                      CreatedByName=notice.CreatedByName, CreatedAtUtc=notice.CreatedAtUtc,
                      IsRead=receipt.ReadAtUtc!=null, ReadAtUtc=receipt.ReadAtUtc
                  };
        return await query.Take(Math.Clamp(take,1,200)).ToListAsync(ct);
    }

    public Task<int> CountUnreadAsync(Guid personId,CancellationToken ct=default) =>
        db.NotificationRecipients.AsNoTracking()
            .CountAsync(r=>r.PersonId==personId&&r.ReadAtUtc==null,ct);

    public async Task<int> CountAdminActivityUnreadAsync(CancellationToken ct=default) =>
        await db.NotificationRecipients.AsNoTracking()
            .Where(receipt=>receipt.ReadAtUtc==null&&db.People.Any(person=>
                person.Id==receipt.PersonId&&person.IsManpowerAdmin&&person.IsActive&&person.DeletedAtUtc==null))
            .Select(receipt=>receipt.NotificationId).Distinct().CountAsync(ct);

    public async Task<List<ManpowerNotificationInboxItem>> GetAdminActivityInboxAsync(
        int take=100,CancellationToken ct=default) {
        var rows=await db.Notifications.AsNoTracking()
            .Where(notice=>db.NotificationRecipients.Any(receipt=>
                receipt.NotificationId==notice.Id&&db.People.Any(person=>person.Id==receipt.PersonId&&
                    person.IsManpowerAdmin&&person.IsActive&&person.DeletedAtUtc==null)))
            .OrderByDescending(notice=>notice.CreatedAtUtc).Take(Math.Clamp(take,1,200)).ToListAsync(ct);
        var ids=rows.Select(row=>row.Id).ToArray();
        if(ids.Length==0)return [];
        var states=await db.NotificationRecipients.AsNoTracking()
            .Where(receipt=>ids.Contains(receipt.NotificationId)&&db.People.Any(person=>
                person.Id==receipt.PersonId&&person.IsManpowerAdmin&&person.IsActive&&person.DeletedAtUtc==null))
            .GroupBy(receipt=>receipt.NotificationId)
            .Select(group=>new{Id=group.Key,Unread=group.Count(receipt=>receipt.ReadAtUtc==null)})
            .ToDictionaryAsync(state=>state.Id,state=>state.Unread,ct);
        var groupIds=rows.Where(row=>row.GroupId.HasValue).Select(row=>row.GroupId!.Value).Distinct().ToArray();
        var groups=await db.Groups.AsNoTracking().Where(group=>groupIds.Contains(group.Id))
            .ToDictionaryAsync(group=>group.Id,group=>group.Name,ct);
        return rows.Select(row=>new ManpowerNotificationInboxItem {
            Id=row.Id,Title=row.Title,Message=row.Message,Category=row.Category,Priority=row.Priority,
            AudienceType=row.AudienceType,GroupId=row.GroupId,TeamId=row.TeamId,
            WorkEventId=row.WorkEventId,
            GroupName=row.GroupId is Guid groupId&&groups.TryGetValue(groupId,out var groupName)?groupName:null,
            CreatedByName=row.CreatedByName,CreatedAtUtc=row.CreatedAtUtc,
            IsRead=states.TryGetValue(row.Id,out var unread)&&unread==0
        }).ToList();
    }

    public async Task<List<ManpowerNotificationSentItem>> GetSentAsync(
        Guid? authorId,int take=100,CancellationToken ct=default) {
        var query=from notice in db.Notifications.AsNoTracking()
                  join groupRow in db.Groups.AsNoTracking()
                      on notice.GroupId equals (Guid?)groupRow.Id into groupJoin
                  from groupRow in groupJoin.DefaultIfEmpty()
                  where notice.CreatedById==authorId && notice.AudienceType!="system"
                  orderby notice.CreatedAtUtc descending
                  select new ManpowerNotificationSentItem {
                      Id=notice.Id, Title=notice.Title, Message=notice.Message,
                      Category=notice.Category, Priority=notice.Priority,
                      AudienceType=notice.AudienceType, GroupId=notice.GroupId, TeamId=notice.TeamId,
                      WorkEventId=notice.WorkEventId,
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

    public async Task MarkAdminActivityReadAsync(Guid notificationId,CancellationToken ct=default) {
        var rows=await db.NotificationRecipients.Where(receipt=>receipt.NotificationId==notificationId&&
            receipt.ReadAtUtc==null&&db.People.Any(person=>person.Id==receipt.PersonId&&
                person.IsManpowerAdmin&&person.IsActive&&person.DeletedAtUtc==null)).ToListAsync(ct);
        if(rows.Count==0)return;
        var now=DateTime.UtcNow;
        foreach(var row in rows)row.ReadAtUtc=now;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllAdminActivityReadAsync(CancellationToken ct=default) {
        var rows=await db.NotificationRecipients.Where(receipt=>receipt.ReadAtUtc==null&&
            db.People.Any(person=>person.Id==receipt.PersonId&&person.IsManpowerAdmin&&
                person.IsActive&&person.DeletedAtUtc==null)).ToListAsync(ct);
        if(rows.Count==0)return;
        var now=DateTime.UtcNow;
        foreach(var row in rows)row.ReadAtUtc=now;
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
    public Guid? TeamId { get; init; }
    public Guid? WorkEventId { get; init; }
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
    public Guid? TeamId { get; init; }
    public Guid? WorkEventId { get; init; }
    public string? GroupName { get; init; }
    public string CreatedByName { get; init; } = "";
    public DateTime CreatedAtUtc { get; init; }
    public int RecipientCount { get; init; }
    public int UnreadCount { get; init; }
}
