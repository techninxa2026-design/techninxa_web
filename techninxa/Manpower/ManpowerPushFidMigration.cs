using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Add the Firebase Installation ID target used by firebase_messaging 17+.
// Keep Token for existing installations that still use legacy FCM tokens.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261203000300_ManpowerPushFid")]
public sealed class ManpowerPushFidMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmPushDevices',N'U') IS NULL
    THROW 51000, 'Manpower push devices migration must run before FID registration.', 1;
IF COL_LENGTH(N'dbo.MmPushDevices',N'Fid') IS NULL
    ALTER TABLE dbo.MmPushDevices ADD Fid nvarchar(128) NULL;
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Push registration data is retained; restore a database backup instead of dropping FID support.");
}
