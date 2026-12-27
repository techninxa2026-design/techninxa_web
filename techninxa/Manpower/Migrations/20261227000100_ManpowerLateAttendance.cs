using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

[DbContext(typeof(ManpowerDbContext))]
[Migration("20261227000100_ManpowerLateAttendance")]
public sealed class ManpowerLateAttendance : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE [MmLateAttendanceRequests] (
                [Id] uniqueidentifier NOT NULL CONSTRAINT [PK_MmLateAttendanceRequests] PRIMARY KEY,
                [GroupId] uniqueidentifier NOT NULL REFERENCES [MmGroups]([Id]) ON DELETE CASCADE,
                [TeamId] uniqueidentifier NULL REFERENCES [MmTeams]([Id]) ON DELETE CASCADE,
                [RequesterId] uniqueidentifier NOT NULL REFERENCES [MmPeople]([Id]) ON DELETE CASCADE,
                [WorkDate] date NOT NULL,
                [State] nvarchar(12) NOT NULL,
                [RequestedAtUtc] datetime2 NOT NULL,
                [DecidedAtUtc] datetime2 NULL,
                [DecidedById] uniqueidentifier NULL,
                [DecidedByName] nvarchar(120) NULL,
                [ClosedAtUtc] datetime2 NULL
            );
            CREATE UNIQUE INDEX [UX_MmLateAttendance_Active]
                ON [MmLateAttendanceRequests]([GroupId],[TeamId],[WorkDate],[RequesterId])
                WHERE [ClosedAtUtc] IS NULL;
            CREATE INDEX [IX_MmLateAttendance_Queue]
                ON [MmLateAttendanceRequests]([State],[RequestedAtUtc]) WHERE [ClosedAtUtc] IS NULL;
            CREATE INDEX [IX_MmLateAttendanceRequests_TeamId] ON [MmLateAttendanceRequests]([TeamId]);
            CREATE INDEX [IX_MmLateAttendanceRequests_RequesterId] ON [MmLateAttendanceRequests]([RequesterId]);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("MmLateAttendanceRequests");
}
