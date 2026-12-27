using Techninxa.Manpower;

var workDate = new DateTime(2026, 12, 31);
var cutoff = new DateTimeOffset(2026, 12, 31, 16, 30, 0, TimeSpan.Zero);
void Check(DateTime date, DateTimeOffset instant, bool locked)
{
    if (ManpowerAttendanceDeadline.RequiresApproval(date, instant) != locked)
        throw new InvalidOperationException($"Incorrect lock for {date:d} at {instant:o}");
}
Check(workDate, cutoff.AddTicks(-1), false);
Check(workDate, cutoff, true);
Check(workDate, cutoff.AddSeconds(1), true);
Check(workDate, cutoff.ToOffset(TimeSpan.FromHours(-5)), true);
Check(workDate, cutoff.AddMinutes(90), true);
Check(workDate, cutoff.AddHours(15), true);
Check(workDate.AddDays(1), cutoff.AddMinutes(90), false);
Console.WriteLine("PASS Bangladesh cutoff, midnight and backdated attendance.");
