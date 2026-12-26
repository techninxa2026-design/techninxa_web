using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261226000100_ManpowerAttendanceWorkplace")]
public sealed class ManpowerAttendanceWorkplace : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("AutoCreditWorkEvents", "MmAttendance", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>("Workplace", "MmAttendance", maxLength: 250, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("Workplace", "MmAttendance");
        migrationBuilder.DropColumn("AutoCreditWorkEvents", "MmAttendance");
    }
}
