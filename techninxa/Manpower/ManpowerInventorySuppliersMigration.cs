using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Supplier profiles are backfilled from existing item shop details. Existing
// prices are unknown, so legacy rows intentionally remain unpriced.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261202200000_ManpowerInventorySuppliers")]
public sealed class ManpowerInventorySuppliersMigration : Migration
{
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmInventoryItems',N'U') IS NULL
    THROW 50000, 'Manpower inventory must be installed before supplier migration.', 1;

IF OBJECT_ID(N'dbo.MmInventorySuppliers',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MmInventorySuppliers (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_MmInventorySuppliers PRIMARY KEY,
        Name nvarchar(160) NOT NULL,
        NormalizedName nvarchar(160) NOT NULL,
        Address nvarchar(500) NOT NULL,
        NormalizedAddress nvarchar(500) NOT NULL,
        CreatedAtUtc datetime2 NOT NULL,
        UpdatedAtUtc datetime2 NOT NULL,
        RowVersion rowversion NOT NULL
    );
END;

IF COL_LENGTH(N'dbo.MmInventoryItems',N'SupplierId') IS NULL
    ALTER TABLE dbo.MmInventoryItems ADD SupplierId uniqueidentifier NULL;

IF COL_LENGTH(N'dbo.MmInventoryItems',N'UnitPrice') IS NULL
    ALTER TABLE dbo.MmInventoryItems ADD UnitPrice decimal(18,2) NULL;

;WITH SupplierSource AS (
    SELECT
        MAX(LTRIM(RTRIM(ShopName))) AS Name,
        UPPER(LTRIM(RTRIM(ShopName))) AS NormalizedName,
        MAX(LTRIM(RTRIM(ShopAddress))) AS Address,
        UPPER(LTRIM(RTRIM(ShopAddress))) AS NormalizedAddress,
        MIN(CreatedAtUtc) AS CreatedAtUtc,
        MAX(UpdatedAtUtc) AS UpdatedAtUtc
    FROM dbo.MmInventoryItems
    WHERE NULLIF(LTRIM(RTRIM(ShopName)),N'') IS NOT NULL
      AND NULLIF(LTRIM(RTRIM(ShopAddress)),N'') IS NOT NULL
    GROUP BY UPPER(LTRIM(RTRIM(ShopName))), UPPER(LTRIM(RTRIM(ShopAddress)))
)
INSERT dbo.MmInventorySuppliers
    (Id,Name,NormalizedName,Address,NormalizedAddress,CreatedAtUtc,UpdatedAtUtc)
SELECT NEWID(),src.Name,src.NormalizedName,src.Address,src.NormalizedAddress,
       src.CreatedAtUtc,src.UpdatedAtUtc
FROM SupplierSource src
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.MmInventorySuppliers s
    WHERE s.NormalizedName=src.NormalizedName
      AND s.NormalizedAddress=src.NormalizedAddress
);

UPDATE item
SET item.SupplierId=s.Id,
    item.ShopName=s.Name,
    item.ShopAddress=s.Address
FROM dbo.MmInventoryItems item
JOIN dbo.MmInventorySuppliers s
  ON s.NormalizedName=UPPER(LTRIM(RTRIM(item.ShopName)))
 AND s.NormalizedAddress=UPPER(LTRIM(RTRIM(item.ShopAddress)))
WHERE item.SupplierId IS NULL;

IF NOT EXISTS(SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmInventorySuppliers')
      AND name=N'IX_MmInventorySuppliers_NormalizedName_NormalizedAddress')
    CREATE UNIQUE INDEX IX_MmInventorySuppliers_NormalizedName_NormalizedAddress
        ON dbo.MmInventorySuppliers(NormalizedName,NormalizedAddress);

IF NOT EXISTS(SELECT 1 FROM sys.indexes
    WHERE object_id=OBJECT_ID(N'dbo.MmInventoryItems')
      AND name=N'IX_MmInventoryItems_SupplierId')
    CREATE INDEX IX_MmInventoryItems_SupplierId ON dbo.MmInventoryItems(SupplierId);

IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys
    WHERE parent_object_id=OBJECT_ID(N'dbo.MmInventoryItems')
      AND name=N'FK_MmInventoryItems_MmInventorySuppliers_SupplierId')
    ALTER TABLE dbo.MmInventoryItems WITH CHECK ADD CONSTRAINT
        FK_MmInventoryItems_MmInventorySuppliers_SupplierId
        FOREIGN KEY(SupplierId) REFERENCES dbo.MmInventorySuppliers(Id)
        ON DELETE NO ACTION;
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException(
            "Supplier links and purchase prices are operational inventory data. Restore a database backup instead of dropping them.");
}
