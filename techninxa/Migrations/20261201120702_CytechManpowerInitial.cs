using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace techninxa.Migrations
{
    /// <inheritdoc />
    public partial class CytechManpowerInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MmGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(700)", maxLength: 700, nullable: false),
                    ImagePath = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Archived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MmSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OvertimeMultiplier = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MmTeams",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(700)", maxLength: 700, nullable: false),
                    Archived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmTeams", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MmUsers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Username = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, collation: "SQL_Latin1_General_CP1_CI_AS"),
                    PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsAdmin = table.Column<bool>(type: "bit", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MmAttendances",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    GroupNameSnapshot = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    AuthorId = table.Column<int>(type: "int", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PermitCode = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    PermitPhoto = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ScannedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OvertimeMultiplier = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmAttendances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmAttendances_MmGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "MmGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MmAttendances_MmUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmAudits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    SubjectId = table.Column<long>(type: "bigint", nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(800)", maxLength: 800, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmAudits_MmUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmComplaints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    AuthorId = table.Column<int>(type: "int", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmComplaints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmComplaints_MmGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "MmGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MmComplaints_MmUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmGroupUsers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AssignedOn = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmGroupUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmGroupUsers_MmGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "MmGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MmGroupUsers_MmUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    AuthorId = table.Column<int>(type: "int", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmMessages_MmGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "MmGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MmMessages_MmUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmTeamUsers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeamId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmTeamUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmTeamUsers_MmTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "MmTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MmTeamUsers_MmUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmWorkNotices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AuthorId = table.Column<int>(type: "int", nullable: false),
                    Company = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReportingTime = table.Column<TimeOnly>(type: "time", nullable: false),
                    Instructions = table.Column<string>(type: "nvarchar(1200)", maxLength: 1200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmWorkNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmWorkNotices_MmUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmApprovals",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttendanceId = table.Column<long>(type: "bigint", nullable: false),
                    EngineerId = table.Column<int>(type: "int", nullable: false),
                    EngineerNameSnapshot = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmApprovals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmApprovals_MmAttendances_AttendanceId",
                        column: x => x.AttendanceId,
                        principalTable: "MmAttendances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MmApprovals_MmUsers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmAttendanceItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttendanceId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    NameSnapshot = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Present = table.Column<bool>(type: "bit", nullable: false),
                    Hours = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    HourlyRateSnapshot = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmAttendanceItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmAttendanceItems_MmAttendances_AttendanceId",
                        column: x => x.AttendanceId,
                        principalTable: "MmAttendances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MmAttendanceItems_MmUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MmNoticeUsers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NoticeId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmNoticeUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MmNoticeUsers_MmUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MmUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MmNoticeUsers_MmWorkNotices_NoticeId",
                        column: x => x.NoticeId,
                        principalTable: "MmWorkNotices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MmApprovals_AttendanceId_EngineerId",
                table: "MmApprovals",
                columns: new[] { "AttendanceId", "EngineerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmApprovals_EngineerId",
                table: "MmApprovals",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_MmAttendanceItems_AttendanceId_UserId",
                table: "MmAttendanceItems",
                columns: new[] { "AttendanceId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmAttendanceItems_UserId",
                table: "MmAttendanceItems",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MmAttendances_AuthorId",
                table: "MmAttendances",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_MmAttendances_GroupId_WorkDate_PublishedAt",
                table: "MmAttendances",
                columns: new[] { "GroupId", "WorkDate", "PublishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MmAudits_ActorId",
                table: "MmAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_MmAudits_OccurredAt",
                table: "MmAudits",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_MmComplaints_AuthorId",
                table: "MmComplaints",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_MmComplaints_GroupId",
                table: "MmComplaints",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_MmGroupUsers_GroupId_UserId",
                table: "MmGroupUsers",
                columns: new[] { "GroupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmGroupUsers_UserId",
                table: "MmGroupUsers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MmMessages_AuthorId",
                table: "MmMessages",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_MmMessages_GroupId_CreatedAt",
                table: "MmMessages",
                columns: new[] { "GroupId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MmNoticeUsers_NoticeId_UserId",
                table: "MmNoticeUsers",
                columns: new[] { "NoticeId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmNoticeUsers_UserId",
                table: "MmNoticeUsers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MmTeamUsers_TeamId_UserId",
                table: "MmTeamUsers",
                columns: new[] { "TeamId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmTeamUsers_UserId",
                table: "MmTeamUsers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MmUsers_Username",
                table: "MmUsers",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MmWorkNotices_AuthorId",
                table: "MmWorkNotices",
                column: "AuthorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MmApprovals");

            migrationBuilder.DropTable(
                name: "MmAttendanceItems");

            migrationBuilder.DropTable(
                name: "MmAudits");

            migrationBuilder.DropTable(
                name: "MmComplaints");

            migrationBuilder.DropTable(
                name: "MmGroupUsers");

            migrationBuilder.DropTable(
                name: "MmMessages");

            migrationBuilder.DropTable(
                name: "MmNoticeUsers");

            migrationBuilder.DropTable(
                name: "MmSettings");

            migrationBuilder.DropTable(
                name: "MmTeamUsers");

            migrationBuilder.DropTable(
                name: "MmAttendances");

            migrationBuilder.DropTable(
                name: "MmWorkNotices");

            migrationBuilder.DropTable(
                name: "MmTeams");

            migrationBuilder.DropTable(
                name: "MmGroups");

            migrationBuilder.DropTable(
                name: "MmUsers");
        }
    }
}
