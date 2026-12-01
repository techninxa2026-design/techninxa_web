using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Additive, no data removal. First corporate administrator must explicitly promote a
// worker account before mobile admin access is possible.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261201190000_ManpowerProductionAccess")]
public sealed class ManpowerProductionAccess : Migration {
    protected override void Up(MigrationBuilder builder) {
        builder.Sql("""
IF COL_LENGTH(N'dbo.MmPeople',N'IsManpowerAdmin') IS NULL
    ALTER TABLE dbo.MmPeople ADD IsManpowerAdmin bit NOT NULL
        CONSTRAINT DF_MmPeople_IsManpowerAdmin DEFAULT(0);
IF OBJECT_ID(N'dbo.MmApiSessions',N'U') IS NULL
    CREATE TABLE dbo.MmApiSessions (
        Id uniqueidentifier NOT NULL PRIMARY KEY,
        PersonId uniqueidentifier NOT NULL,
        TokenHash nvarchar(64) NOT NULL,
        CreatedAtUtc datetime2 NOT NULL,
        ExpiresAtUtc datetime2 NOT NULL,
        RevokedAtUtc datetime2 NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.MmApiSessions') AND name = N'IX_MmApiSessions_TokenHash')
    CREATE UNIQUE INDEX IX_MmApiSessions_TokenHash ON dbo.MmApiSessions(TokenHash);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=N'FK_MmApiSessions_Person')
    ALTER TABLE dbo.MmApiSessions ADD CONSTRAINT FK_MmApiSessions_Person
        FOREIGN KEY (PersonId) REFERENCES dbo.MmPeople(Id);
""");
    }
    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Never drop live workforce access records. Restore a verified backup.");
}
