using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[Table("MmPeople")]
public sealed class MmPerson {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(80)] public string Username { get; set; } = "";
    [MaxLength(300)] public string PasswordHash { get; set; } = "";
    [Column(TypeName="decimal(18,2)")] public decimal? HourlyRate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? DeletedAtUtc { get; set; }
    public bool IsManpowerAdmin { get; set; } = false;
    [MaxLength(20)] public string RequestedRole { get; set; } = ManpowerRoles.Member;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
[Table("MmApiSessions")]
public sealed class MmApiSession {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    [MaxLength(64)] public string TokenHash { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}
[Table("MmTeams")]
public sealed class MmTeam {
    // One responsible member per team, independent of permanent worker count.
    public Guid? ResponsibleEngineerId { get; set; }
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(140)] public string Name { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
}
[Table("MmTeamMembers")]
public sealed class MmTeamMember {
    // Leadership is unique for a physical team and person across all groups.
    // A group-specific approval is still required to publish in a room.
    public bool IsTeamLeader { get; set; }
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TeamId { get; set; }
    public Guid PersonId { get; set; }
}
[Table("MmGroups")]
public sealed class MmGroup {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(140)] public string Name { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
    [MaxLength(300)] public string? ImagePath { get; set; }
    public bool IsArchived { get; set; }
}
// An Admin attaches whole existing teams to a group. The member roles in
// MmAssignments are a synchronized authorization projection, not the source.
[Table("MmGroupTeams")]
public sealed class MmGroupTeam {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid TeamId { get; set; }
    // Automatic links assign engineers or members. Leadership requires individual approval.
    [MaxLength(20)] public string Role { get; set; } = "auto";
    public DateTime AssignedOn { get; set; } = DateTime.Today;
}
// A role belongs to one live team membership in one group. Revoking either
// parent also removes its grant, so a later rejoin cannot revive old rights.
[Table("MmTeamRoles")]
public sealed class MmTeamRole {
    public Guid GroupTeamId { get; set; }
    public Guid TeamMemberId { get; set; }
    [MaxLength(20)] public string Role { get; set; } = "member";
}
[Table("MmAssignments")]
public sealed class MmAssignment {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid PersonId { get; set; }
    [MaxLength(20)] public string Role { get; set; } = "member";
    public DateTime AssignedOn { get; set; } = DateTime.UtcNow.Date;
}
[Table("MmEvents")]
public sealed class MmEvent {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    // Null only on historical pre-Team workspace events.
    public Guid? TeamId { get; set; }
    public Guid? AuthorId { get; set; }
    [MaxLength(25)] public string Kind { get; set; } = "chat";
    [MaxLength(3000)] public string Text { get; set; } = "";
    public Guid? ReferenceId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
[Table("MmAttendance")]
public sealed class MmAttendance {
    public bool AutoCreditWorkEvents { get; set; }
    [MaxLength(250)] public string? Workplace { get; set; }
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid? TeamId { get; set; }
    [MaxLength(140)] public string GroupName { get; set; } = "";
    public Guid? PublishedById { get; set; }
    [MaxLength(120)] public string PublisherName { get; set; } = "";
    public DateTime WorkDate { get; set; }
    public DateTime PublishedAtUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(5)] public string PermitCode { get; set; } = "";
    [MaxLength(300)] public string PermitPhotoPath { get; set; } = "";
    public DateTime ScannedAtUtc { get; set; }
    [Column(TypeName="decimal(4,2)")] public decimal OvertimeMultiplier { get; set; } = 1m;
    public bool IsSuperseded { get; set; }
    public Guid? WorkEventId { get; set; }
    [MaxLength(160)] public string WorkedUnderCompany { get; set; } = "";
    public Guid? ReviewEngineerId { get; set; }
    [MaxLength(120)] public string ReviewEngineerName { get; set; } = "";
}
[Table("MmAttendanceLines")]
public sealed class MmAttendanceLine {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AttendanceId { get; set; }
    public Guid PersonId { get; set; }
    [MaxLength(120)] public string PersonName { get; set; } = "";
    public bool Present { get; set; }
    [Column(TypeName="decimal(5,2)")] public decimal Hours { get; set; }
    [Column(TypeName="decimal(18,2)")] public decimal? RateSnapshot { get; set; }
    [NotMapped] public decimal RegularHours => Math.Min(Hours,8m);
    [NotMapped] public decimal OvertimeHours => Math.Max(0m,Hours-8m);
}
[Table("MmApprovals")]
public sealed class MmApproval {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AttendanceId { get; set; }
    public Guid EngineerId { get; set; }
    [MaxLength(120)] public string EngineerName { get; set; } = "";
    public DateTime ApprovedAtUtc { get; set; } = DateTime.UtcNow;
}
[Table("MmComplaints")]
public sealed class MmComplaint {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid? TeamId { get; set; }
    public Guid AuthorId { get; set; }
    [MaxLength(3000)] public string Text { get; set; } = "";
    [MaxLength(30)] public string Status { get; set; } = "Open";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
[Table("MmWorkNotices")]
public sealed class MmWorkNotice {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    // Optional group context; legacy notices remain independent of groups.
    public Guid? GroupId { get; set; }
    public Guid? AuthorId { get; set; }
    [MaxLength(120)] public string AuthorName { get; set; } = "";
    [MaxLength(160)] public string Company { get; set; } = "";
    [MaxLength(250)] public string Location { get; set; } = "";
    public DateTime WorkDate { get; set; }
    // Null only for legacy notices; team-specific disclosure is disabled then.
    public Guid? TeamId { get; set; }
    [MaxLength(20)] public string ReportingTime { get; set; } = "";
    [MaxLength(1500)] public string Instructions { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
// Appeals are durable requests. A two-stage approval is effective only when
// EngineerDecision and AdminDecision are both approved and not cancelled.
[Table("MmAppeals")]
public sealed class MmAppeal {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MemberId { get; set; }
    public Guid GroupId { get; set; }
    public DateTime WorkDate { get; set; }
    [MaxLength(40)] public string Category { get; set; } = "";
    [MaxLength(1000)] public string Explanation { get; set; } = "";
    [MaxLength(12)] public string EngineerDecision { get; set; } = "pending";
    public Guid? EngineerId { get; set; }
    public DateTime? EngineerDecidedAtUtc { get; set; }
    [MaxLength(12)] public string AdminDecision { get; set; } = "pending";
    public Guid? AdminId { get; set; }
    public DateTime? AdminDecidedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    [Timestamp] public byte[] RowVersion { get; set; } = [];
    [NotMapped] public string Status => CancelledAtUtc != null ? "cancelled" :
        EngineerDecision == "rejected" || AdminDecision == "rejected" ? "rejected" :
        EngineerDecision == "approved" && AdminDecision == "approved" ? "approved" :
        EngineerDecision == "approved" ? "pending_admin" : "pending_engineer";
}

// A worker may have only one active permanent Engineer/site commitment.
// Historical rows stay in SQL for auditing and account deletion must not erase them.
[Table("MmPermanentWorkers")]
public sealed class MmPermanentWorker {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkerId { get; set; }
    // Null for legacy site-based ownership, populated for new team-based assignments.
    public Guid? TeamId { get; set; }
    public Guid? EngineerId { get; set; }
    [MaxLength(160)] public string Company { get; set; } = "";
    [MaxLength(250)] public string Location { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReleasedAtUtc { get; set; }
    public Guid? ReleasedById { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

// One-time permission scoped to worker, requester, site AND date.
// A pending/rejected request is never a booking authorization.
[Table("MmPermanentWorkRequests")]
public sealed class MmPermanentWorkRequest {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkerId { get; set; }
    public Guid EngineerId { get; set; }
    public Guid RequesterId { get; set; }
    public Guid? TeamId { get; set; }
    [MaxLength(160)] public string Company { get; set; } = "";
    [MaxLength(250)] public string Location { get; set; } = "";
    public DateTime WorkDate { get; set; }
    [MaxLength(12)] public string Status { get; set; } = "pending";
    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAtUtc { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

// Durable, Team-owned work event. Manual completion is required even after the
// optional expected end date; the background worker only sends date reminders.
[Table("MmWorkEvents")]
public sealed class MmWorkEvent {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid TeamId { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    public int? RequiredWorkerCount { get; set; }
    public int CompletedWorkerCount { get; set; }
    [MaxLength(3000)] public string Description { get; set; } = "";
    public DateTime StartDate { get; set; }
    public DateTime? PlannedEndDate { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public Guid? EndedById { get; set; }
    public DateTime? StartReminderSentAtUtc { get; set; }
    public DateTime? EndReminderSentAtUtc { get; set; }
    public Guid? CreatedById { get; set; }
    [MaxLength(120)] public string CreatedByName { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(180)] public string? DocumentName { get; set; }
    [MaxLength(100)] public string? DocumentType { get; set; }
    public byte[]? DocumentBytes { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

[Table("MmWorkEventMembers")]
public sealed class MmWorkEventMember {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkEventId { get; set; }
    public Guid PersonId { get; set; }
}

[Table("MmTeamNotices")]
public sealed class MmTeamNotice {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Guid TeamId { get; set; }
    public Guid? AuthorId { get; set; }
    [MaxLength(120)] public string AuthorName { get; set; } = "";
    [MaxLength(140)] public string Title { get; set; } = "";
    [MaxLength(3000)] public string Text { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("MmWorkNoticeMembers")]
public sealed class MmWorkNoticeMember {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NoticeId { get; set; }
    public Guid PersonId { get; set; }
}

[Table("MmNotifications")]
public sealed class MmNotification {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? WorkEventId { get; set; }
    // Explicit workspace context for notifications generated by Team activity.
    public Guid? TeamId { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string Message { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "general";
    [MaxLength(20)] public string Priority { get; set; } = "normal";
    [MaxLength(20)] public string AudienceType { get; set; } = "all";
    public Guid? GroupId { get; set; }
    public Guid? CreatedById { get; set; }
    [MaxLength(120)] public string CreatedByName { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("MmNotificationRecipients")]
public sealed class MmNotificationRecipient {
    public Guid NotificationId { get; set; }
    public Guid PersonId { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}

[Table("MmPushDevices")]
public sealed class MmPushDevice {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PersonId { get; set; }
    [MaxLength(64)] public string TokenHash { get; set; } = "";
    [MaxLength(128)] public string? Fid { get; set; }
    [Column(TypeName="nvarchar(max)")] public string Token { get; set; } = "";
    [MaxLength(16)] public string Platform { get; set; } = "android";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("MmPushOutbox")]
public sealed class MmPushOutbox {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NotificationId { get; set; }
    public Guid PersonId { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    [MaxLength(1000)] public string? LastError { get; set; }
}

[Table("MmPushDeliveries")]
public sealed class MmPushDelivery {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OutboxId { get; set; }
    [MaxLength(64)] public string TokenHash { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentAtUtc { get; set; }
    [MaxLength(1000)] public string? LastError { get; set; }
}

[Table("MmSettings")]
public sealed class MmSettings {
    [Key] public int Id { get; set; } = 1;
    [Column(TypeName="decimal(4,2)")] public decimal OvertimeMultiplier { get; set; } = 1m;
}

[Table("MmInventoryItems")]
public sealed class MmInventoryItem {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(160)] public string Name { get; set; } = "";
    public Guid? SupplierId { get; set; }
    public MmInventorySupplier? Supplier { get; set; }
    [MaxLength(40)] public string PhotoFileName { get; set; } = "";
    [MaxLength(160)] public string ShopName { get; set; } = "";
    [MaxLength(500)] public string ShopAddress { get; set; } = "";
    [MaxLength(40)] public string? BusinessCardFileName { get; set; }
    [Column(TypeName="decimal(18,2)")] public decimal? UnitPrice { get; set; }
    public int QuantityOnHand { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

[Table("MmInventorySuppliers")]
public sealed class MmInventorySupplier {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(160)] public string NormalizedName { get; set; } = "";
    [MaxLength(500)] public string NormalizedAddress { get; set; } = "";
    [MaxLength(500)] public string Address { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

[Table("MmInventoryMovements")]
public sealed class MmInventoryMovement {
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    [MaxLength(20)] public string Type { get; set; } = "";
    public int Quantity { get; set; }
    public int StockDelta { get; set; }
    public int? UsedQuantity { get; set; }
    public int? ReturnedQuantity { get; set; }
    public Guid? RelatedMovementId { get; set; }
    [MaxLength(160)] public string? RecipientName { get; set; }
    [MaxLength(500)] public string? Reason { get; set; }
    [MaxLength(160)] public string? ShopNameSnapshot { get; set; }
    [MaxLength(500)] public string? ShopAddressSnapshot { get; set; }
    public Guid? IdempotencyKey { get; set; }
    public int? TargetIssueQuantity { get; set; }
    public Guid? ActorId { get; set; }
    [MaxLength(120)] public string ActorName { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ManpowerDbContext(DbContextOptions<ManpowerDbContext> options):DbContext(options) {
    public DbSet<MmPerson> People => Set<MmPerson>();
    public DbSet<MmApiSession> ApiSessions => Set<MmApiSession>();
    public DbSet<MmTeam> Teams => Set<MmTeam>();
    public DbSet<MmTeamRole> TeamRoles => Set<MmTeamRole>();
    public DbSet<MmTeamMember> TeamMembers => Set<MmTeamMember>();
    public DbSet<MmGroup> Groups => Set<MmGroup>();
    public DbSet<MmAssignment> Assignments => Set<MmAssignment>();
    public DbSet<MmGroupTeam> GroupTeams => Set<MmGroupTeam>();
    public DbSet<MmEvent> Events => Set<MmEvent>();
    public DbSet<MmLateAttendanceRequest> LateAttendanceRequests => Set<MmLateAttendanceRequest>();
    public DbSet<MmAttendance> Attendance => Set<MmAttendance>();
    public DbSet<MmAttendanceLine> AttendanceLines => Set<MmAttendanceLine>();
    public DbSet<MmApproval> Approvals => Set<MmApproval>();
    public DbSet<MmComplaint> Complaints => Set<MmComplaint>();
    public DbSet<MmWorkNotice> WorkNotices => Set<MmWorkNotice>();
    public DbSet<MmTeamNotice> TeamNotices => Set<MmTeamNotice>();
    public DbSet<MmWorkEvent> WorkEvents => Set<MmWorkEvent>();
    public DbSet<MmWorkEventMember> WorkEventMembers => Set<MmWorkEventMember>();
    public DbSet<MmAppeal> Appeals => Set<MmAppeal>();
    public DbSet<MmPermanentWorker> PermanentWorkers => Set<MmPermanentWorker>();
    public DbSet<MmPermanentWorkRequest> PermanentWorkRequests => Set<MmPermanentWorkRequest>();
    public DbSet<MmWorkNoticeMember> WorkNoticeMembers => Set<MmWorkNoticeMember>();
    public DbSet<MmNotification> Notifications => Set<MmNotification>();
    public DbSet<MmNotificationRecipient> NotificationRecipients => Set<MmNotificationRecipient>();
    public DbSet<MmPushDevice> PushDevices => Set<MmPushDevice>();
    public DbSet<MmPushOutbox> PushOutbox => Set<MmPushOutbox>();
    public DbSet<MmPushDelivery> PushDeliveries => Set<MmPushDelivery>();
    public DbSet<MmSettings> Settings => Set<MmSettings>();
    public DbSet<MmInventoryItem> InventoryItems => Set<MmInventoryItem>();
    public DbSet<MmInventorySupplier> InventorySuppliers => Set<MmInventorySupplier>();
    public DbSet<MmInventoryMovement> InventoryMovements => Set<MmInventoryMovement>();
    protected override void OnModelCreating(ModelBuilder b) {
        // Unlock permissions are scoped to an existing workspace and account.
        var late=b.Entity<MmLateAttendanceRequest>();
        late.HasOne<MmGroup>().WithMany().HasForeignKey(x=>x.GroupId).OnDelete(DeleteBehavior.Cascade);
        late.HasOne<MmTeam>().WithMany().HasForeignKey(x=>x.TeamId).OnDelete(DeleteBehavior.Cascade);
        late.HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.RequesterId).OnDelete(DeleteBehavior.Cascade);
        late.HasIndex(x=>new{x.GroupId,x.TeamId,x.WorkDate,x.RequesterId})
            .HasDatabaseName("UX_MmLateAttendance_Active").IsUnique().HasFilter("[ClosedAtUtc] IS NULL");
        late.HasIndex(x=>new{x.State,x.RequestedAtUtc})
            .HasDatabaseName("IX_MmLateAttendance_Queue").HasFilter("[ClosedAtUtc] IS NULL");
        // Explicit relationships ensure EF inserts parents before their children.
        // All deletes are restricted: historical payroll and permit evidence are never cascaded.
        b.Entity<MmTeamRole>().HasKey(x=>new{x.GroupTeamId,x.TeamMemberId});
        b.Entity<MmTeamRole>().HasOne<MmGroupTeam>().WithMany().HasForeignKey(x=>x.GroupTeamId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MmTeamRole>().HasOne<MmTeamMember>().WithMany().HasForeignKey(x=>x.TeamMemberId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MmTeamMember>().HasOne<MmTeam>().WithMany().HasForeignKey(x=>x.TeamId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmTeamMember>().HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.PersonId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmGroupTeam>().HasOne<MmGroup>().WithMany().HasForeignKey(x=>x.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmGroupTeam>().HasOne<MmTeam>().WithMany().HasForeignKey(x=>x.TeamId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmAssignment>().HasOne<MmGroup>().WithMany().HasForeignKey(x=>x.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmAssignment>().HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.PersonId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmAttendanceLine>().HasOne<MmAttendance>().WithMany().HasForeignKey(x=>x.AttendanceId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmApproval>().HasOne<MmAttendance>().WithMany().HasForeignKey(x=>x.AttendanceId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmWorkNoticeMember>().HasOne<MmWorkNotice>().WithMany().HasForeignKey(x=>x.NoticeId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmWorkEventMember>().HasOne<MmWorkEvent>().WithMany().HasForeignKey(x=>x.WorkEventId)
            .OnDelete(DeleteBehavior.Restrict);
        // Notice TeamId is a historical snapshot. A team may be deleted later;
        // availability will then withhold team details instead of losing the booking.
        // MemberId is deliberately a snapshot, not an FK: account deletion retains
        // an anonymized appeal audit without blocking user deletion.
        b.Entity<MmAppeal>().HasOne<MmGroup>().WithMany().HasForeignKey(x=>x.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmNotification>().HasOne<MmGroup>().WithMany().HasForeignKey(x=>x.GroupId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmNotification>().HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmNotificationRecipient>().HasKey(x=>new{x.NotificationId,x.PersonId});
        b.Entity<MmNotificationRecipient>().HasOne<MmNotification>().WithMany()
            .HasForeignKey(x=>x.NotificationId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmNotificationRecipient>().HasOne<MmPerson>().WithMany()
            .HasForeignKey(x=>x.PersonId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmPushDevice>().HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MmPushOutbox>().HasOne<MmNotificationRecipient>().WithMany()
            .HasForeignKey(x=>new{x.NotificationId,x.PersonId}).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MmPushDelivery>().HasOne<MmPushOutbox>().WithMany()
            .HasForeignKey(x=>x.OutboxId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MmApiSession>().HasOne<MmPerson>().WithMany().HasForeignKey(x=>x.PersonId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmInventoryMovement>().HasOne<MmInventoryItem>().WithMany()
            .HasForeignKey(x=>x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmInventoryItem>().HasOne(x=>x.Supplier).WithMany()
            .HasForeignKey(x=>x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmInventoryMovement>().HasOne<MmInventoryMovement>().WithMany()
            .HasForeignKey(x=>x.RelatedMovementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MmApiSession>().HasIndex(x=>x.TokenHash).IsUnique();
        b.Entity<MmPerson>().HasIndex(x=>x.Username).IsUnique();
        b.Entity<MmTeamMember>().HasIndex(x=>new{x.TeamId,x.PersonId}).IsUnique();
        b.Entity<MmTeamMember>().HasIndex(x=>x.TeamId).HasDatabaseName("UX_MmTeamLeader_Team")
            .IsUnique().HasFilter("[IsTeamLeader] = 1");
        b.Entity<MmTeamMember>().HasIndex(x=>x.PersonId).HasDatabaseName("UX_MmTeamLeader_Person")
            .IsUnique().HasFilter("[IsTeamLeader] = 1");
        b.Entity<MmAssignment>().HasIndex(x=>new{x.GroupId,x.PersonId}).IsUnique();
        b.Entity<MmGroupTeam>().HasIndex(x=>new{x.GroupId,x.TeamId}).IsUnique();
        b.Entity<MmWorkNoticeMember>().HasIndex(x=>new{x.NoticeId,x.PersonId}).IsUnique();
        b.Entity<MmWorkNotice>().HasIndex(x=>new{x.WorkDate,x.TeamId});
        b.Entity<MmPermanentWorker>().HasIndex(x=>x.WorkerId).IsUnique().HasFilter("[ReleasedAtUtc] IS NULL");
        b.Entity<MmPermanentWorker>().HasIndex(x=>new{x.EngineerId,x.ReleasedAtUtc});
        b.Entity<MmPermanentWorker>().HasIndex(x=>new{x.TeamId,x.ReleasedAtUtc});
        b.Entity<MmPermanentWorkRequest>().HasIndex(x=>new{x.WorkerId,x.WorkDate,x.Status});
        b.Entity<MmPermanentWorkRequest>().HasIndex(x=>new{x.EngineerId,x.Status,x.RequestedAtUtc});
        b.Entity<MmAppeal>().HasIndex(x=>new{x.MemberId,x.WorkDate,x.CreatedAtUtc});
        b.Entity<MmAppeal>().HasIndex(x=>new{x.GroupId,x.EngineerDecision,x.AdminDecision});
        b.Entity<MmNotification>().HasIndex(x=>x.CreatedAtUtc);
        b.Entity<MmNotificationRecipient>().HasIndex(x=>new{x.PersonId,x.ReadAtUtc});
        b.Entity<MmPushDevice>().HasIndex(x=>x.TokenHash).IsUnique();
        b.Entity<MmPushDevice>().HasIndex(x=>new{x.PersonId,x.UpdatedAtUtc});
        b.Entity<MmPushOutbox>().HasIndex(x=>new{x.Status,x.NextAttemptAtUtc});
        b.Entity<MmPushOutbox>().HasIndex(x=>new{x.NotificationId,x.PersonId}).IsUnique();
        b.Entity<MmPushDelivery>().HasIndex(x=>new{x.OutboxId,x.TokenHash}).IsUnique();
        b.Entity<MmPushDelivery>().HasIndex(x=>new{x.OutboxId,x.Status,x.NextAttemptAtUtc});
        b.Entity<MmApproval>().HasIndex(x=>new{x.AttendanceId,x.EngineerId}).IsUnique();
        b.Entity<MmEvent>().HasIndex(x=>new{x.GroupId,x.TeamId,x.CreatedAtUtc});
        b.Entity<MmComplaint>().HasIndex(x=>new{x.GroupId,x.TeamId,x.CreatedAtUtc});
        b.Entity<MmAttendance>().HasIndex(x=>new{x.GroupId,x.TeamId,x.WorkDate,x.PublishedAtUtc});
        b.Entity<MmTeamNotice>().HasIndex(x=>new{x.GroupId,x.TeamId,x.CreatedAtUtc});
        b.Entity<MmWorkEvent>().HasIndex(x=>new{x.GroupId,x.TeamId,x.StartDate});
        b.Entity<MmWorkEvent>().HasIndex(x=>new{x.EndedAtUtc,x.StartDate,x.PlannedEndDate});
        b.Entity<MmWorkEventMember>().HasIndex(x=>new{x.WorkEventId,x.PersonId}).IsUnique();
        b.Entity<MmWorkNotice>().HasIndex(x=>new{x.GroupId,x.TeamId,x.CreatedAtUtc});
        b.Entity<MmNotification>().HasIndex(x=>new{x.GroupId,x.TeamId,x.CreatedAtUtc});
        b.Entity<MmAttendance>().HasIndex(x=>new{x.GroupId,x.WorkDate,x.PublishedAtUtc});
        b.Entity<MmAttendanceLine>().HasIndex(x=>new{x.AttendanceId,x.PersonId}).IsUnique();
        b.Entity<MmInventoryItem>().HasIndex(x=>new{x.IsArchived,x.Name});
        b.Entity<MmInventorySupplier>().HasIndex(x=>new{x.NormalizedName,x.NormalizedAddress}).IsUnique();
        b.Entity<MmInventoryItem>().HasIndex(x=>x.SupplierId);
        b.Entity<MmInventoryMovement>().HasIndex(x=>new{x.ItemId,x.CreatedAtUtc});
        b.Entity<MmInventoryMovement>().HasIndex(x=>x.RelatedMovementId);
        b.Entity<MmInventoryMovement>().HasIndex(x=>x.IdempotencyKey).IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");
    }

    // Couple each new inbox receipt to its durable push job in the same SQL
    // transaction. This covers MVC and API event producers without requiring
    // every controller to implement its own push-delivery logic.
    private void AddPushJobsForNewRecipients() {
        ChangeTracker.DetectChanges();
        var pending = ChangeTracker.Entries<MmPushOutbox>()
            .Where(entry => entry.State != EntityState.Deleted)
            .Select(entry => (entry.Entity.NotificationId, entry.Entity.PersonId))
            .ToHashSet();
        var newRecipients = ChangeTracker.Entries<MmNotificationRecipient>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity)
            .Where(recipient => pending.Add((recipient.NotificationId, recipient.PersonId)))
            .ToArray();
        if (newRecipients.Length == 0) return;
        PushOutbox.AddRange(newRecipients.Select(recipient => new MmPushOutbox {
            NotificationId = recipient.NotificationId,
            PersonId = recipient.PersonId,
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow
        }));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) {
        AddPushJobsForNewRecipients();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default) {
        AddPushJobsForNewRecipients();
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}

