using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

// The Manpower tables are intentionally separate from the public site's
// TeamMembers, Project and User tables. Never reuse the corporate Admin session.
public sealed class MmUser
{
    public int Id { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [Required, MaxLength(60)] public string Username { get; set; } = "";
    [Required] public string PasswordHash { get; set; } = "";
    public bool IsAdmin { get; set; }
    [Precision(18, 2)] public decimal? HourlyRate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmTeam
{
    public int Id { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(700)] public string Description { get; set; } = "";
    public bool Archived { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmTeamUser { public int Id { get; set; } public int TeamId { get; set; } public int UserId { get; set; } }
public sealed class MmGroup
{
    public int Id { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(700)] public string Description { get; set; } = "";
    [MaxLength(255)] public string? ImagePath { get; set; }
    public bool Archived { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmGroupUser
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    [Required, MaxLength(20)] public string Role { get; set; } = "member"; // supervisor, engineer, member
    public DateOnly AssignedOn { get; set; }
}
public sealed class MmMessage
{
    public long Id { get; set; }
    public int GroupId { get; set; }
    public int AuthorId { get; set; }
    [Required, MaxLength(2000)] public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmComplaint
{
    public long Id { get; set; }
    public int GroupId { get; set; }
    public int AuthorId { get; set; }
    [Required, MaxLength(4000)] public string Body { get; set; } = "";
    [Required, MaxLength(24)] public string Status { get; set; } = "Open";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmWorkNotice
{
    public long Id { get; set; }
    public int AuthorId { get; set; }
    [Required, MaxLength(150)] public string Company { get; set; } = "";
    [Required, MaxLength(250)] public string Location { get; set; } = "";
    public DateOnly WorkDate { get; set; }
    public TimeOnly ReportingTime { get; set; }
    [MaxLength(1200)] public string Instructions { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmNoticeUser { public long Id { get; set; } public long NoticeId { get; set; } public int UserId { get; set; } }
public sealed class MmAttendance
{
    public long Id { get; set; }
    public int GroupId { get; set; }
    [Required, MaxLength(150)] public string GroupNameSnapshot { get; set; } = "";
    public int AuthorId { get; set; }
    public DateOnly WorkDate { get; set; }
    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(5)] public string PermitCode { get; set; } = "";
    [MaxLength(300)] public string PermitPhoto { get; set; } = ""; // app-private, not wwwroot
    public DateTime ScannedAt { get; set; }
    [Precision(5,2)] public decimal OvertimeMultiplier { get; set; } = 1m;
}
public sealed class MmAttendanceItem
{
    public long Id { get; set; }
    public long AttendanceId { get; set; }
    public int UserId { get; set; }
    [Required, MaxLength(120)] public string NameSnapshot { get; set; } = "";
    public bool Present { get; set; }
    [Precision(5, 2)] public decimal Hours { get; set; }
    [Precision(18, 2)] public decimal? HourlyRateSnapshot { get; set; }
}
public sealed class MmApproval
{
    public long Id { get; set; }
    public long AttendanceId { get; set; }
    public int EngineerId { get; set; }
    [Required, MaxLength(120)] public string EngineerNameSnapshot { get; set; } = "";
    public DateTime ApprovedAt { get; set; } = DateTime.UtcNow;
}
public sealed class MmSettings
{
    public int Id { get; set; }
    [Precision(5,2)] public decimal OvertimeMultiplier { get; set; } = 1m;
}
public sealed class MmAudit
{
    public long Id { get; set; }
    public int ActorId { get; set; }
    [Required, MaxLength(80)] public string Action { get; set; } = "";
    [Required, MaxLength(80)] public string Subject { get; set; } = "";
    public long SubjectId { get; set; }
    [MaxLength(800)] public string Detail { get; set; } = "";
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}

public static class ManpowerSchema
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<MmUser>().HasIndex(x => x.Username).IsUnique();
        model.Entity<MmTeamUser>().HasIndex(x => new { x.TeamId, x.UserId }).IsUnique();
        model.Entity<MmGroupUser>().HasIndex(x => new { x.GroupId, x.UserId }).IsUnique();
        model.Entity<MmNoticeUser>().HasIndex(x => new { x.NoticeId, x.UserId }).IsUnique();
        model.Entity<MmAttendance>().HasIndex(x => new { x.GroupId, x.WorkDate, x.PublishedAt });
        model.Entity<MmAttendanceItem>().HasIndex(x => new { x.AttendanceId, x.UserId }).IsUnique();
        model.Entity<MmApproval>().HasIndex(x => new { x.AttendanceId, x.EngineerId }).IsUnique();
        model.Entity<MmMessage>().HasIndex(x => new { x.GroupId, x.CreatedAt });
        model.Entity<MmAudit>().HasIndex(x => x.OccurredAt);
        model.Entity<MmUser>().Property(x => x.Username).UseCollation("SQL_Latin1_General_CP1_CI_AS");
        model.Entity<MmTeamUser>().HasOne<MmTeam>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MmTeamUser>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmGroupUser>().HasOne<MmGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MmGroupUser>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmMessage>().HasOne<MmGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmMessage>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmComplaint>().HasOne<MmGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmComplaint>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmWorkNotice>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmNoticeUser>().HasOne<MmWorkNotice>().WithMany().HasForeignKey(x => x.NoticeId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MmNoticeUser>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmAttendance>().HasOne<MmGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmAttendance>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmAttendanceItem>().HasOne<MmAttendance>().WithMany().HasForeignKey(x => x.AttendanceId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MmAttendanceItem>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmApproval>().HasOne<MmAttendance>().WithMany().HasForeignKey(x => x.AttendanceId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MmApproval>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.EngineerId).OnDelete(DeleteBehavior.NoAction);
        model.Entity<MmAudit>().HasOne<MmUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
    }
}
