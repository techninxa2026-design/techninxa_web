namespace Techninxa.Manpower;

// Attendance days follow Bangladesh (UTC+06:00), independent of device and server time zones.
public static class ManpowerAttendanceDeadline
{
    public static readonly TimeSpan Cutoff = new(22, 30, 0);
    public static DateTime LocalTime(DateTimeOffset instant) =>
        instant.ToOffset(TimeSpan.FromHours(6)).DateTime;
    public static DateTime Today => LocalTime(DateTimeOffset.UtcNow).Date;
    public static bool Valid(DateTime day) => day != default && day.Date <= Today.AddDays(14);

    public static bool RequiresApproval(DateTime day, DateTimeOffset instant)
    {
        var now = LocalTime(instant);
        return day.Date < now.Date || now.TimeOfDay >= Cutoff;
    }
}
