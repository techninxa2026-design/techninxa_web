using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Registration alerts use the internal "system" audience; public announcements
// remain limited to all/group/people in the API validation.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261203000100_ManpowerSystemNotificationAudience")]
public sealed class ManpowerSystemAudienceMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmNotifications',N'U') IS NOT NULL
BEGIN
    IF EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE parent_object_id=OBJECT_ID(N'dbo.MmNotifications')
          AND name=N'CK_MmNotifications_Audience')
        ALTER TABLE dbo.MmNotifications DROP CONSTRAINT CK_MmNotifications_Audience;

    ALTER TABLE dbo.MmNotifications WITH CHECK ADD CONSTRAINT CK_MmNotifications_Audience
        CHECK (AudienceType IN (N'all',N'group',N'people',N'system'));
    ALTER TABLE dbo.MmNotifications CHECK CONSTRAINT CK_MmNotifications_Audience;
END;
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("System notification history is retained; restore a database backup instead of removing its audience type.");
}
