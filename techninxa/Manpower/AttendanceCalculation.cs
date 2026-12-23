namespace Techninxa.Manpower;

public static class AttendanceCalculation
{
    public const decimal HoursPerDay = 8m;

    public static decimal TotalHours(
        bool present,
        decimal overtimeHours)
    {
        if (!present)
            return 0m;

        return HoursPerDay + Math.Max(0m, overtimeHours);
    }

    public static decimal CalculateSalary(
        bool present,
        decimal hourlyRate,
        decimal overtimeHours,
        decimal overtimeMultiplier)
    {
        if (!present)
            return 0m;

        decimal regularPay = HoursPerDay * hourlyRate;

        decimal overtimePay =
            Math.Max(0m, overtimeHours)
            * hourlyRate
            * overtimeMultiplier;

        return regularPay + overtimePay;
    }

    public static string Display(
        bool present,
        decimal overtimeHours)
    {
        if (!present)
            return "Absent";

        return overtimeHours > 0
            ? $"1 Day + {overtimeHours:0.##}h OT"
            : "1 Day";
    }
}