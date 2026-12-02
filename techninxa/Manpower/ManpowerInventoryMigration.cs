using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Techninxa.Manpower;

// Inventory balances are backed by an append-only movement ledger.
[DbContext(typeof(ManpowerDbContext))]
[Migration("20261202180000_ManpowerInventory")]
public sealed class ManpowerInventoryMigration : Migration {
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
IF OBJECT_ID(N'dbo.MmInventoryItems',N'U') IS NULL CREATE TABLE dbo.MmInventoryItems (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmInventoryItems PRIMARY KEY,
 Name nvarchar(160) NOT NULL,
 PhotoFileName nvarchar(40) NOT NULL,
 ShopName nvarchar(160) NOT NULL,
 ShopAddress nvarchar(500) NOT NULL,
 BusinessCardFileName nvarchar(40) NULL,
 QuantityOnHand int NOT NULL CONSTRAINT DF_MmInventoryItems_QuantityOnHand DEFAULT(0),
 IsArchived bit NOT NULL CONSTRAINT DF_MmInventoryItems_IsArchived DEFAULT(0),
 CreatedAtUtc datetime2 NOT NULL,
 UpdatedAtUtc datetime2 NOT NULL,
 RowVersion rowversion NOT NULL,
 CONSTRAINT CK_MmInventoryItems_QuantityOnHand CHECK(QuantityOnHand>=0)
);
IF OBJECT_ID(N'dbo.MmInventoryMovements',N'U') IS NULL CREATE TABLE dbo.MmInventoryMovements (
 Id uniqueidentifier NOT NULL CONSTRAINT PK_MmInventoryMovements PRIMARY KEY,
 ItemId uniqueidentifier NOT NULL,
 Type nvarchar(20) NOT NULL,
 Quantity int NOT NULL,
 StockDelta int NOT NULL,
 UsedQuantity int NULL,
 ReturnedQuantity int NULL,
 RelatedMovementId uniqueidentifier NULL,
 RecipientName nvarchar(160) NULL,
 Reason nvarchar(500) NULL,
 ShopNameSnapshot nvarchar(160) NULL,
 ShopAddressSnapshot nvarchar(500) NULL,
 IdempotencyKey uniqueidentifier NULL,
 TargetIssueQuantity int NULL,
 ActorId uniqueidentifier NULL,
 ActorName nvarchar(120) NOT NULL,
 CreatedAtUtc datetime2 NOT NULL,
 CONSTRAINT FK_MmInventoryMovements_Item FOREIGN KEY(ItemId)
   REFERENCES dbo.MmInventoryItems(Id) ON DELETE NO ACTION,
 CONSTRAINT FK_MmInventoryMovements_Related FOREIGN KEY(RelatedMovementId)
   REFERENCES dbo.MmInventoryMovements(Id) ON DELETE NO ACTION,
 CONSTRAINT CK_MmInventoryMovements_Quantity CHECK(Quantity>0),
 CONSTRAINT CK_MmInventoryMovements_Type CHECK(Type IN
   (N'opening',N'receipt',N'issue',N'correction',N'settlement')),
 CONSTRAINT CK_MmInventoryMovements_StockDelta CHECK(
   (Type IN (N'opening',N'receipt') AND StockDelta=Quantity) OR
   (Type=N'issue' AND StockDelta=-Quantity) OR
   (Type=N'correction' AND ABS(StockDelta)=Quantity) OR
   (Type=N'settlement' AND StockDelta=ISNULL(ReturnedQuantity,0) AND
     Quantity=ISNULL(UsedQuantity,0)+ISNULL(ReturnedQuantity,0)))
 ,CONSTRAINT CK_MmInventoryMovements_References CHECK(
   (Type IN (N'opening',N'receipt',N'issue') AND RelatedMovementId IS NULL AND TargetIssueQuantity IS NULL AND UsedQuantity IS NULL AND ReturnedQuantity IS NULL) OR
   (Type=N'correction' AND RelatedMovementId IS NOT NULL AND TargetIssueQuantity IS NOT NULL AND TargetIssueQuantity>=0 AND UsedQuantity IS NULL AND ReturnedQuantity IS NULL) OR
   (Type=N'settlement' AND RelatedMovementId IS NOT NULL AND UsedQuantity IS NOT NULL AND UsedQuantity>=0 AND ReturnedQuantity IS NOT NULL AND ReturnedQuantity>=0 AND TargetIssueQuantity IS NULL))
 );
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmInventoryItems') AND name='IX_MmInventoryItems_IsArchived_Name')
 CREATE INDEX IX_MmInventoryItems_IsArchived_Name ON dbo.MmInventoryItems(IsArchived,Name);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmInventoryMovements') AND name='IX_MmInventoryMovements_ItemId_CreatedAtUtc')
 CREATE INDEX IX_MmInventoryMovements_ItemId_CreatedAtUtc ON dbo.MmInventoryMovements(ItemId,CreatedAtUtc DESC);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmInventoryMovements') AND name='IX_MmInventoryMovements_RelatedMovementId')
 CREATE INDEX IX_MmInventoryMovements_RelatedMovementId ON dbo.MmInventoryMovements(RelatedMovementId);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.MmInventoryMovements') AND name='IX_MmInventoryMovements_IdempotencyKey')
 CREATE UNIQUE INDEX IX_MmInventoryMovements_IdempotencyKey ON dbo.MmInventoryMovements(IdempotencyKey)
 WHERE IdempotencyKey IS NOT NULL;
""");

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Inventory movement history is an audit record. Restore a database backup instead of dropping it.");
}
