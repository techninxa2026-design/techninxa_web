using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261226000100_ManpowerTeamLeadsAndWorkplace")]
public sealed class ManpowerTeamLeadsAndWorkplace : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("IsTeamLeader", "MmTeamMembers", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>("Workplace", "MmAttendance", maxLength: 250, nullable: true);
        migrationBuilder.AddColumn<Guid>("CreditedWorkEventId", "MmAttendanceLines", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("CreditedWorkEventId", "MmAttendanceLines");
        migrationBuilder.DropColumn("Workplace", "MmAttendance");
        migrationBuilder.DropColumn("IsTeamLeader", "MmTeamMembers");
    }
}
