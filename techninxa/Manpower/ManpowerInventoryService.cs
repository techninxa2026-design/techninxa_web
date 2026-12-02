using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public static class MmInventoryMovementTypes
{
    public const string Opening = "opening";
    public const string Receipt = "receipt";
    public const string Issue = "issue";
    public const string Correction = "correction";
    public const string Settlement = "settlement";
}

public enum InventoryProblemKind { Invalid, NotFound, Conflict }

public sealed class InventoryRuleException(string message, InventoryProblemKind kind = InventoryProblemKind.Invalid)
    : Exception(message)
{
    public InventoryProblemKind Kind { get; } = kind;
}

public sealed record InventoryCommandResult(MmInventoryItem Item, MmInventoryMovement Movement, bool Replayed);
public sealed record InventoryDeleteResult(MmInventoryItem Item, bool Archived);
public sealed record MmInventoryIssueSummary(
    MmInventoryMovement Issue,
    MmInventoryItem Item,
    int EffectiveQuantity,
    int UsedQuantity,
    int ReturnedQuantity,
    int RemainingQuantity);
public sealed record MmInventorySupplierSummary(
    MmInventorySupplier Supplier,
    int ProductCount,
    int ActiveProductCount,
    int InStockProductCount,
    int OutOfStockProductCount,
    int ArchivedProductCount,
    int UnpricedProductCount,
    long UnitsOnHand,
    decimal InventoryValue);

/// <summary>
/// Keeps the stock balance and the audit ledger in one serializable transaction.
/// Issues are never erased: corrections and returns are compensating ledger rows.
/// </summary>
public sealed class ManpowerInventoryService(ManpowerDbContext db)
{
    private const int MaxQuantity = 1_000_000;

    public async Task<List<MmInventoryItem>> GetItemsAsync(
        bool includeArchived, string? search, CancellationToken ct = default)
    {
        var q = db.InventoryItems.AsNoTracking().AsQueryable();
        if (!includeArchived) q = q.Where(item => !item.IsArchived);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(item => item.Name.Contains(term) || item.ShopName.Contains(term) ||
                item.ShopAddress.Contains(term));
        }
        return await q.OrderBy(item => item.IsArchived).ThenBy(item => item.Name).ToListAsync(ct);
    }

    public async Task<List<MmInventorySupplierSummary>> GetSuppliersAsync(
        string? search, string? stockFilter = null, int take = 300, CancellationToken ct = default)
    {
        var q = db.InventorySuppliers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var hasPrice = decimal.TryParse(term, NumberStyles.Number, CultureInfo.InvariantCulture, out var price);
            var hasQuantity = int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out var quantity);
            q = q.Where(supplier => supplier.Name.Contains(term) || supplier.Address.Contains(term) ||
                db.InventoryItems.Any(item => item.SupplierId == supplier.Id &&
                    (item.Name.Contains(term) || item.ShopName.Contains(term) || item.ShopAddress.Contains(term) ||
                     hasPrice && item.UnitPrice == price || hasQuantity && item.QuantityOnHand == quantity)));
        }

        switch ((stockFilter ?? "all").Trim().ToLowerInvariant())
        {
            case "in-stock":
                q = q.Where(supplier => db.InventoryItems.Any(item => item.SupplierId == supplier.Id &&
                    !item.IsArchived && item.QuantityOnHand > 0));
                break;
            case "out-of-stock":
                q = q.Where(supplier => db.InventoryItems.Any(item => item.SupplierId == supplier.Id &&
                    !item.IsArchived && item.QuantityOnHand == 0));
                break;
            case "archived":
                q = q.Where(supplier => db.InventoryItems.Any(item => item.SupplierId == supplier.Id && item.IsArchived));
                break;
            case "no-active-products":
                q = q.Where(supplier => !db.InventoryItems.Any(item => item.SupplierId == supplier.Id && !item.IsArchived));
                break;
        }

        take = Math.Clamp(take, 1, 500);
        return await q.OrderBy(supplier => supplier.Name).ThenBy(supplier => supplier.Address)
            .Select(supplier => new MmInventorySupplierSummary(
                supplier,
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id),
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id && !item.IsArchived),
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id && !item.IsArchived && item.QuantityOnHand > 0),
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id && !item.IsArchived && item.QuantityOnHand == 0),
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id && item.IsArchived),
                db.InventoryItems.Count(item => item.SupplierId == supplier.Id && !item.IsArchived && item.UnitPrice == null),
                db.InventoryItems.Where(item => item.SupplierId == supplier.Id && !item.IsArchived)
                    .Sum(item => (long?)item.QuantityOnHand) ?? 0,
                db.InventoryItems.Where(item => item.SupplierId == supplier.Id && !item.IsArchived)
                    .Sum(item => (decimal?)(item.UnitPrice * item.QuantityOnHand)) ?? 0m))
            .Take(take).ToListAsync(ct);
    }

    public Task<MmInventorySupplier?> GetSupplierAsync(Guid id, CancellationToken ct = default) =>
        db.InventorySuppliers.AsNoTracking().SingleOrDefaultAsync(supplier => supplier.Id == id, ct);

    public Task<MmInventorySupplierSummary?> GetSupplierSummaryAsync(Guid id, CancellationToken ct = default) =>
        db.InventorySuppliers.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new MmInventorySupplierSummary(
                row,
                db.InventoryItems.Count(item => item.SupplierId == row.Id),
                db.InventoryItems.Count(item => item.SupplierId == row.Id && !item.IsArchived),
                db.InventoryItems.Count(item => item.SupplierId == row.Id && !item.IsArchived && item.QuantityOnHand > 0),
                db.InventoryItems.Count(item => item.SupplierId == row.Id && !item.IsArchived && item.QuantityOnHand == 0),
                db.InventoryItems.Count(item => item.SupplierId == row.Id && item.IsArchived),
                db.InventoryItems.Count(item => item.SupplierId == row.Id && !item.IsArchived && item.UnitPrice == null),
                db.InventoryItems.Where(item => item.SupplierId == row.Id && !item.IsArchived)
                    .Sum(item => (long?)item.QuantityOnHand) ?? 0,
                db.InventoryItems.Where(item => item.SupplierId == row.Id && !item.IsArchived)
                    .Sum(item => (decimal?)(item.UnitPrice * item.QuantityOnHand)) ?? 0m))
            .SingleOrDefaultAsync(ct);

    public async Task<List<MmInventoryItem>> GetSupplierItemsAsync(
        Guid supplierId, string? search, string? filter = "active", int take = 500,
        CancellationToken ct = default)
    {
        var q = db.InventoryItems.AsNoTracking().Where(item => item.SupplierId == supplierId);
        switch ((filter ?? "active").Trim().ToLowerInvariant())
        {
            case "archived": q = q.Where(item => item.IsArchived); break;
            case "in-stock": q = q.Where(item => !item.IsArchived && item.QuantityOnHand > 0); break;
            case "out-of-stock": q = q.Where(item => !item.IsArchived && item.QuantityOnHand == 0); break;
            case "all": break;
            default: q = q.Where(item => !item.IsArchived); break;
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var hasPrice = decimal.TryParse(term, NumberStyles.Number, CultureInfo.InvariantCulture, out var price);
            var hasQuantity = int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out var quantity);
            q = q.Where(item => item.Name.Contains(term) || item.ShopName.Contains(term) ||
                item.ShopAddress.Contains(term) || hasPrice && item.UnitPrice == price ||
                hasQuantity && item.QuantityOnHand == quantity);
        }
        return await q.OrderBy(item => item.IsArchived).ThenBy(item => item.Name)
            .Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }

    public async Task<MmInventorySupplier> CreateSupplierAsync(
        string name, string address, CancellationToken ct = default)
    {
        name = Required(name, "Supplier name", 2, 160);
        address = Required(address, "Supplier address", 3, 500);
        var (normalizedName, normalizedAddress) = NormalizeSupplier(name, address);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.InventorySuppliers.AnyAsync(supplier => supplier.NormalizedName == normalizedName &&
                supplier.NormalizedAddress == normalizedAddress, ct))
            throw new InventoryRuleException("This supplier and address are already registered.", InventoryProblemKind.Conflict);

        var now = DateTime.UtcNow;
        var supplier = new MmInventorySupplier
        {
            Name = name, NormalizedName = normalizedName,
            Address = address, NormalizedAddress = normalizedAddress,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.InventorySuppliers.Add(supplier);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return supplier;
    }

    public async Task<MmInventorySupplier> UpdateSupplierAsync(
        Guid id, string name, string address, byte[]? expectedVersion, CancellationToken ct = default)
    {
        name = Required(name, "Supplier name", 2, 160);
        address = Required(address, "Supplier address", 3, 500);
        if (expectedVersion is not { Length: > 0 })
            throw new InventoryRuleException("Refresh this supplier before saving changes.", InventoryProblemKind.Conflict);

        var (normalizedName, normalizedAddress) = NormalizeSupplier(name, address);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var supplier = await db.InventorySuppliers.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Supplier not found.", InventoryProblemKind.NotFound);
        if (await db.InventorySuppliers.AnyAsync(row => row.Id != id &&
                row.NormalizedName == normalizedName && row.NormalizedAddress == normalizedAddress, ct))
            throw new InventoryRuleException("Another supplier already uses this name and address.", InventoryProblemKind.Conflict);

        db.Entry(supplier).Property(row => row.RowVersion).OriginalValue = expectedVersion;
        supplier.Name = name;
        supplier.NormalizedName = normalizedName;
        supplier.Address = address;
        supplier.NormalizedAddress = normalizedAddress;
        supplier.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(ct);

        // Keep the legacy item columns current for already released Flutter clients.
        var updatedAt = supplier.UpdatedAtUtc;
        await db.InventoryItems.Where(item => item.SupplierId == id)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.ShopName, name)
                .SetProperty(item => item.ShopAddress, address)
                .SetProperty(item => item.UpdatedAtUtc, updatedAt), ct);
        await tx.CommitAsync(ct);
        return supplier;
    }

    public async Task DeleteSupplierAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var supplier = await db.InventorySuppliers.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Supplier not found.", InventoryProblemKind.NotFound);
        if (await db.InventoryItems.AnyAsync(item => item.SupplierId == id, ct))
            throw new InventoryRuleException("This supplier has inventory history. Keep the supplier profile and remove or archive its products first.", InventoryProblemKind.Conflict);
        db.InventorySuppliers.Remove(supplier);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<List<MmInventoryMovement>> GetRecentMovementsAsync(
        Guid? itemId = null, int take = 100, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 500);
        var q = db.InventoryMovements.AsNoTracking().AsQueryable();
        if (itemId.HasValue) q = q.Where(row => row.ItemId == itemId.Value);
        return q.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
            .Take(take).ToListAsync(ct);
    }

    public async Task<List<MmInventoryIssueSummary>> GetOpenIssuesAsync(int take = 100, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 500);
        var open = await db.InventoryMovements.AsNoTracking()
            .Where(issue => issue.Type == MmInventoryMovementTypes.Issue)
            .Select(issue => new
            {
                Issue = issue,
                Effective = issue.Quantity - (db.InventoryMovements
                    .Where(change => change.Type == MmInventoryMovementTypes.Correction && change.RelatedMovementId == issue.Id)
                    .Sum(change => (int?)change.StockDelta) ?? 0),
                Used = db.InventoryMovements
                    .Where(change => change.Type == MmInventoryMovementTypes.Settlement && change.RelatedMovementId == issue.Id)
                    .Sum(change => (int?)change.UsedQuantity) ?? 0,
                Returned = db.InventoryMovements
                    .Where(change => change.Type == MmInventoryMovementTypes.Settlement && change.RelatedMovementId == issue.Id)
                    .Sum(change => (int?)change.ReturnedQuantity) ?? 0
            })
            .Where(row => row.Effective > row.Used + row.Returned)
            .OrderByDescending(row => row.Issue.CreatedAtUtc).ThenByDescending(row => row.Issue.Id)
            .Take(take).ToListAsync(ct);

        if (open.Count == 0) return [];
        var ids = open.Select(row => row.Issue.ItemId).Distinct().ToArray();
        var items = await db.InventoryItems.AsNoTracking().Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, ct);
        return open.Where(row => items.ContainsKey(row.Issue.ItemId))
            .Select(row => new MmInventoryIssueSummary(row.Issue, items[row.Issue.ItemId], row.Effective,
                row.Used, row.Returned, row.Effective - row.Used - row.Returned))
            .ToList();
    }

    public async Task<MmInventoryItem> CreateItemAsync(
        string name, string shopName, string shopAddress, int initialQuantity,
        string photoFileName, string? businessCardFileName, Guid? actorId, string actorName,
        CancellationToken ct = default, decimal? unitPrice = null, Guid? supplierId = null)
    {
        name = Required(name, "Product name", 2, 160);
        unitPrice = ValidateUnitPrice(unitPrice);
        ValidateQuantity(initialQuantity, allowZero: true, "Initial quantity");
        if (string.IsNullOrWhiteSpace(photoFileName))
            throw new InventoryRuleException("A product photo is required.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var supplier = await ResolveSupplierAsync(supplierId, shopName, shopAddress, ct);
        var now = DateTime.UtcNow;
        var item = new MmInventoryItem
        {
            Name = name, SupplierId = supplier.Id, Supplier = supplier,
            ShopName = supplier.Name, ShopAddress = supplier.Address, UnitPrice = unitPrice,
            PhotoFileName = photoFileName, BusinessCardFileName = businessCardFileName,
            QuantityOnHand = initialQuantity, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.InventoryItems.Add(item);
        if (initialQuantity > 0)
        {
            db.InventoryMovements.Add(new MmInventoryMovement
            {
                ItemId = item.Id, Type = MmInventoryMovementTypes.Opening,
                Quantity = initialQuantity, StockDelta = initialQuantity,
                ShopNameSnapshot = supplier.Name, ShopAddressSnapshot = supplier.Address,
                IdempotencyKey = Guid.NewGuid(), ActorId = actorId, ActorName = Actor(actorName),
                Reason = "Opening balance"
            });
        }
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return item;
    }

    public async Task<MmInventoryItem> UpdateItemAsync(
        Guid id, string name, string shopName, string shopAddress,
        string? photoFileName, string? businessCardFileName, bool removeBusinessCard,
        byte[]? expectedVersion, CancellationToken ct = default,
        decimal? unitPrice = null, Guid? supplierId = null)
    {
        name = Required(name, "Product name", 2, 160);
        var price = unitPrice is null ? (decimal?)null : ValidateUnitPrice(unitPrice.Value);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var item = await db.InventoryItems.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Inventory item not found.", InventoryProblemKind.NotFound);
        if (item.IsArchived) throw new InventoryRuleException("Restore this item before editing it.", InventoryProblemKind.Conflict);
        if (expectedVersion is not { Length: > 0 })
            throw new InventoryRuleException("Refresh the item before saving changes.", InventoryProblemKind.Conflict);

        db.Entry(item).Property(row => row.RowVersion).OriginalValue = expectedVersion;
        var supplier = await ResolveSupplierAsync(supplierId, shopName, shopAddress, ct);
        item.Name = name;
        item.SupplierId = supplier.Id;
        item.ShopName = supplier.Name;
        item.ShopAddress = supplier.Address;
        if (price is not null) item.UnitPrice = price.Value;
        if (!string.IsNullOrWhiteSpace(photoFileName)) item.PhotoFileName = photoFileName;
        if (removeBusinessCard) item.BusinessCardFileName = null;
        else if (!string.IsNullOrWhiteSpace(businessCardFileName)) item.BusinessCardFileName = businessCardFileName;
        item.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return item;
    }

    public async Task<InventoryDeleteResult> DeleteOrArchiveAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var item = await db.InventoryItems.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Inventory item not found.", InventoryProblemKind.NotFound);
        if (item.QuantityOnHand != 0)
            throw new InventoryRuleException("An item with stock cannot be removed. Record the appropriate issue or return before archiving it.", InventoryProblemKind.Conflict);
        if (await HasOpenIssuesForItemAsync(id, ct))
            throw new InventoryRuleException("Reconcile all outstanding issues before archiving this item.", InventoryProblemKind.Conflict);

        var hasHistory = await db.InventoryMovements.AnyAsync(row => row.ItemId == id, ct);
        if (hasHistory)
        {
            item.IsArchived = true;
            item.UpdatedAtUtc = DateTime.UtcNow;
            await SaveAsync(ct);
            await tx.CommitAsync(ct);
            return new InventoryDeleteResult(item, Archived: true);
        }

        db.InventoryItems.Remove(item);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new InventoryDeleteResult(item, Archived: false);
    }

    public async Task<MmInventoryItem> SetArchivedAsync(Guid id, bool archived, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var item = await db.InventoryItems.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Inventory item not found.", InventoryProblemKind.NotFound);
        if (archived && item.QuantityOnHand != 0)
            throw new InventoryRuleException("Move or correct the remaining stock before archiving this item.", InventoryProblemKind.Conflict);
        if (archived && await HasOpenIssuesForItemAsync(id, ct))
            throw new InventoryRuleException("Reconcile all outstanding issues before archiving this item.", InventoryProblemKind.Conflict);
        item.IsArchived = archived;
        item.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return item;
    }

    public async Task<InventoryCommandResult> ReceiveAsync(
        Guid itemId, int quantity, string? reason, Guid? requestId, Guid? actorId, string actorName,
        CancellationToken ct = default)
    {
        ValidateQuantity(quantity, allowZero: false, "Received quantity");
        reason = Optional(reason, 500);
        var key = requestId.GetValueOrDefault(Guid.NewGuid());
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var replay = await FindReplayAsync(key, itemId, MmInventoryMovementTypes.Receipt, quantity,
            quantity, null, null, null, null, reason, ct);
        if (replay is not null)
        {
            var existingItem = await db.InventoryItems.AsNoTracking().SingleAsync(row => row.Id == itemId, ct);
            await tx.CommitAsync(ct);
            return new InventoryCommandResult(existingItem, replay, Replayed: true);
        }

        var item = await ActiveItemAsync(itemId, ct);
        EnsureBalance(item.QuantityOnHand, quantity);
        item.QuantityOnHand += quantity;
        item.UpdatedAtUtc = DateTime.UtcNow;
        var movement = NewMovement(item, MmInventoryMovementTypes.Receipt, quantity, quantity,
            null, key, actorId, actorName, reason);
        db.InventoryMovements.Add(movement);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new InventoryCommandResult(item, movement, Replayed: false);
    }

    public async Task<InventoryCommandResult> IssueAsync(
        Guid itemId, int quantity, string recipientName, string? reason, Guid? requestId,
        Guid? actorId, string actorName, CancellationToken ct = default)
    {
        ValidateQuantity(quantity, allowZero: false, "Issued quantity");
        recipientName = Required(recipientName, "Recipient", 2, 160);
        reason = Optional(reason, 500);
        var key = requestId.GetValueOrDefault(Guid.NewGuid());
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var replay = await FindReplayAsync(key, itemId, MmInventoryMovementTypes.Issue, quantity,
            -quantity, null, null, null, recipientName, reason, ct);
        if (replay is not null)
        {
            var existingItem = await db.InventoryItems.AsNoTracking().SingleAsync(row => row.Id == itemId, ct);
            await tx.CommitAsync(ct);
            return new InventoryCommandResult(existingItem, replay, Replayed: true);
        }

        var item = await ActiveItemAsync(itemId, ct);
        if (item.QuantityOnHand < quantity)
            throw new InventoryRuleException($"Only {item.QuantityOnHand} unit(s) are currently available.", InventoryProblemKind.Conflict);
        item.QuantityOnHand -= quantity;
        item.UpdatedAtUtc = DateTime.UtcNow;
        var movement = NewMovement(item, MmInventoryMovementTypes.Issue, quantity, -quantity,
            null, key, actorId, actorName, reason);
        movement.RecipientName = recipientName;
        db.InventoryMovements.Add(movement);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new InventoryCommandResult(item, movement, Replayed: false);
    }

    public async Task<InventoryCommandResult> CorrectIssueAsync(
        Guid issueId, int targetQuantity, string reason, Guid? requestId,
        Guid? actorId, string actorName, CancellationToken ct = default)
    {
        ValidateQuantity(targetQuantity, allowZero: true, "Corrected issued quantity");
        reason = Required(reason, "Correction reason", 3, 500);
        var key = requestId.GetValueOrDefault(Guid.NewGuid());
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var duplicate = await db.InventoryMovements.SingleOrDefaultAsync(row => row.IdempotencyKey == key, ct);
        if (duplicate is not null)
        {
            if (duplicate.Type != MmInventoryMovementTypes.Correction || duplicate.RelatedMovementId != issueId ||
                duplicate.TargetIssueQuantity != targetQuantity || duplicate.Reason != reason)
                throw new InventoryRuleException("This request ID was already used for a different stock change.", InventoryProblemKind.Conflict);
            var duplicateItem = await db.InventoryItems.AsNoTracking().SingleAsync(row => row.Id == duplicate.ItemId, ct);
            await tx.CommitAsync(ct);
            return new InventoryCommandResult(duplicateItem, duplicate, Replayed: true);
        }

        var issue = await db.InventoryMovements.SingleOrDefaultAsync(row => row.Id == issueId &&
            row.Type == MmInventoryMovementTypes.Issue, ct)
            ?? throw new InventoryRuleException("Issue record not found.", InventoryProblemKind.NotFound);
        var item = await ActiveItemAsync(issue.ItemId, ct);
        var effective = await EffectiveIssueQuantityAsync(issue, ct);
        var accounted = await AccountedIssueQuantityAsync(issue.Id, ct);
        if (targetQuantity < accounted)
            throw new InventoryRuleException($"The issue already has {accounted} unit(s) recorded as used or returned; the corrected quantity cannot be lower.", InventoryProblemKind.Conflict);
        if (targetQuantity == effective)
            throw new InventoryRuleException("Enter a different quantity to record a correction.");
        var stockDelta = effective - targetQuantity;
        if (item.QuantityOnHand + stockDelta < 0)
            throw new InventoryRuleException("There is not enough stock to increase the corrected issued quantity.", InventoryProblemKind.Conflict);

        item.QuantityOnHand += stockDelta;
        item.UpdatedAtUtc = DateTime.UtcNow;
        var movement = NewMovement(item, MmInventoryMovementTypes.Correction, Math.Abs(stockDelta), stockDelta,
            issue.Id, key, actorId, actorName, reason);
        movement.TargetIssueQuantity = targetQuantity;
        db.InventoryMovements.Add(movement);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new InventoryCommandResult(item, movement, Replayed: false);
    }

    public async Task<InventoryCommandResult> SettleIssueAsync(
        Guid issueId, int usedQuantity, int returnedQuantity, string? reason, Guid? requestId,
        Guid? actorId, string actorName, CancellationToken ct = default)
    {
        ValidateQuantity(usedQuantity, allowZero: true, "Used quantity");
        ValidateQuantity(returnedQuantity, allowZero: true, "Returned quantity");
        var totalQuantity = (long)usedQuantity + returnedQuantity;
        if (totalQuantity is < 1 or > MaxQuantity)
            throw new InventoryRuleException("Record at least one used or returned unit.");
        reason = Optional(reason, 500);
        var key = requestId.GetValueOrDefault(Guid.NewGuid());
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var duplicate = await db.InventoryMovements.SingleOrDefaultAsync(row => row.IdempotencyKey == key, ct);
        if (duplicate is not null)
        {
            if (duplicate.Type != MmInventoryMovementTypes.Settlement || duplicate.RelatedMovementId != issueId ||
                duplicate.UsedQuantity != usedQuantity || duplicate.ReturnedQuantity != returnedQuantity || duplicate.Reason != reason)
                throw new InventoryRuleException("This request ID was already used for a different stock change.", InventoryProblemKind.Conflict);
            var duplicateItem = await db.InventoryItems.AsNoTracking().SingleAsync(row => row.Id == duplicate.ItemId, ct);
            await tx.CommitAsync(ct);
            return new InventoryCommandResult(duplicateItem, duplicate, Replayed: true);
        }

        var issue = await db.InventoryMovements.SingleOrDefaultAsync(row => row.Id == issueId &&
            row.Type == MmInventoryMovementTypes.Issue, ct)
            ?? throw new InventoryRuleException("Issue record not found.", InventoryProblemKind.NotFound);
        var item = await ActiveItemAsync(issue.ItemId, ct);
        var effective = await EffectiveIssueQuantityAsync(issue, ct);
        var accounted = await AccountedIssueQuantityAsync(issue.Id, ct);
        var remaining = effective - accounted;
        var requested = (int)totalQuantity;
        if (remaining <= 0 || requested > remaining)
            throw new InventoryRuleException($"Only {Math.Max(0, remaining)} unit(s) remain to reconcile for this issue.", InventoryProblemKind.Conflict);
        EnsureBalance(item.QuantityOnHand, returnedQuantity);
        item.QuantityOnHand += returnedQuantity;
        item.UpdatedAtUtc = DateTime.UtcNow;
        var movement = NewMovement(item, MmInventoryMovementTypes.Settlement, requested, returnedQuantity,
            issue.Id, key, actorId, actorName, reason);
        movement.UsedQuantity = usedQuantity;
        movement.ReturnedQuantity = returnedQuantity;
        db.InventoryMovements.Add(movement);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new InventoryCommandResult(item, movement, Replayed: false);
    }

    private async Task<MmInventoryItem> ActiveItemAsync(Guid id, CancellationToken ct) =>
        await db.InventoryItems.SingleOrDefaultAsync(row => row.Id == id && !row.IsArchived, ct)
        ?? throw new InventoryRuleException("Active inventory item not found.", InventoryProblemKind.NotFound);

    private async Task<int> EffectiveIssueQuantityAsync(MmInventoryMovement issue, CancellationToken ct)
    {
        var corrections = await db.InventoryMovements.Where(row => row.Type == MmInventoryMovementTypes.Correction &&
                row.RelatedMovementId == issue.Id)
            .SumAsync(row => (int?)row.StockDelta, ct) ?? 0;
        return issue.Quantity - corrections;
    }

    private async Task<int> AccountedIssueQuantityAsync(Guid issueId, CancellationToken ct) =>
        await db.InventoryMovements.Where(row => row.Type == MmInventoryMovementTypes.Settlement &&
                row.RelatedMovementId == issueId)
            .SumAsync(row => (int?)row.Quantity, ct) ?? 0;

    private async Task<bool> HasOpenIssuesForItemAsync(Guid itemId, CancellationToken ct)
    {
        return await db.InventoryMovements.AsNoTracking()
            .Where(issue => issue.ItemId == itemId && issue.Type == MmInventoryMovementTypes.Issue)
            .Select(issue => new
            {
                Effective = issue.Quantity - (db.InventoryMovements
                    .Where(change => change.Type == MmInventoryMovementTypes.Correction && change.RelatedMovementId == issue.Id)
                    .Sum(change => (int?)change.StockDelta) ?? 0),
                Accounted = db.InventoryMovements
                    .Where(change => change.Type == MmInventoryMovementTypes.Settlement && change.RelatedMovementId == issue.Id)
                    .Sum(change => (int?)change.Quantity) ?? 0
            })
            .AnyAsync(row => row.Effective > row.Accounted, ct);
    }

    private async Task<MmInventoryMovement?> FindReplayAsync(
        Guid key, Guid itemId, string type, int quantity, int stockDelta, Guid? relatedId,
        int? usedQuantity, int? returnedQuantity, string? recipient, string? reason, CancellationToken ct)
    {
        var existing = await db.InventoryMovements.SingleOrDefaultAsync(row => row.IdempotencyKey == key, ct);
        if (existing is null) return null;
        if (existing.ItemId != itemId || existing.Type != type || existing.Quantity != quantity ||
            existing.StockDelta != stockDelta || existing.RelatedMovementId != relatedId ||
            existing.UsedQuantity != usedQuantity || existing.ReturnedQuantity != returnedQuantity ||
            existing.RecipientName != recipient || existing.Reason != reason)
            throw new InventoryRuleException("This request ID was already used for a different stock change.", InventoryProblemKind.Conflict);
        return existing;
    }

    private static MmInventoryMovement NewMovement(
        MmInventoryItem item, string type, int quantity, int stockDelta,
        Guid? relatedId = null, Guid? requestId = null, Guid? actorId = null,
        string? actorName = null, string? reason = null) => new()
    {
        ItemId = item.Id, Type = type, Quantity = quantity, StockDelta = stockDelta,
        RelatedMovementId = relatedId, IdempotencyKey = requestId ?? Guid.NewGuid(),
        ActorId = actorId, ActorName = Actor(actorName), Reason = reason,
        ShopNameSnapshot = type is MmInventoryMovementTypes.Opening or MmInventoryMovementTypes.Receipt ? item.ShopName : null,
        ShopAddressSnapshot = type is MmInventoryMovementTypes.Opening or MmInventoryMovementTypes.Receipt ? item.ShopAddress : null
    };

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new InventoryRuleException("Another admin updated this stock at the same time. Refresh and try again.", InventoryProblemKind.Conflict);
        }
    }

    private static void EnsureBalance(int current, int addition)
    {
        if (addition > MaxQuantity - current)
            throw new InventoryRuleException("The resulting stock exceeds the supported quantity limit.", InventoryProblemKind.Conflict);
    }

    private static void ValidateQuantity(int value, bool allowZero, string label)
    {
        if (value < (allowZero ? 0 : 1) || value > MaxQuantity)
            throw new InventoryRuleException($"{label} must be {(allowZero ? "0" : "1")}–{MaxQuantity:N0}.");
    }

    private async Task<MmInventorySupplier> ResolveSupplierAsync(
        Guid? supplierId, string? name, string? address, CancellationToken ct)
    {
        if (supplierId is Guid id)
            return await db.InventorySuppliers.SingleOrDefaultAsync(supplier => supplier.Id == id, ct)
                ?? throw new InventoryRuleException("Choose a registered supplier.", InventoryProblemKind.NotFound);

        var supplierName = Required(name, "Supplier name", 2, 160);
        var supplierAddress = Required(address, "Supplier address", 3, 500);
        var (normalizedName, normalizedAddress) = NormalizeSupplier(supplierName, supplierAddress);
        var existing = await db.InventorySuppliers.SingleOrDefaultAsync(supplier =>
            supplier.NormalizedName == normalizedName && supplier.NormalizedAddress == normalizedAddress, ct);
        if (existing is not null) return existing;

        var now = DateTime.UtcNow;
        var created = new MmInventorySupplier
        {
            Name = supplierName, NormalizedName = normalizedName,
            Address = supplierAddress, NormalizedAddress = normalizedAddress,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.InventorySuppliers.Add(created);
        return created;
    }

    private static string NormalizeSupplierValue(string value) =>
        value.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();

    private static (string Name, string Address) NormalizeSupplier(string name, string address)
    {
        var normalizedName = NormalizeSupplierValue(name);
        var normalizedAddress = NormalizeSupplierValue(address);
        if (normalizedName.Length > 160 || normalizedAddress.Length > 500)
            throw new InventoryRuleException("Supplier name or address contains characters that expand beyond the supported length.");
        return (normalizedName, normalizedAddress);
    }

    private static decimal? ValidateUnitPrice(decimal? value)
    {
        if (value is decimal price && (price < 0m || price > 9999999999999999.99m || decimal.Round(price, 2) != price))
            throw new InventoryRuleException("Unit price must be a non-negative amount with up to two decimal places.");
        return value;
    }

    private static string Required(string? value, string label, int min, int max)
    {
        var text = value?.Trim() ?? "";
        if (text.Length < min || text.Length > max)
            throw new InventoryRuleException($"{label} must be {min}–{max} characters.");
        return text;
    }

    private static string? Optional(string? value, int max)
    {
        var text = value?.Trim();
        if (text?.Length > max) throw new InventoryRuleException($"Notes must be {max} characters or fewer.");
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string Actor(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrWhiteSpace(name) ? "Cytech Administrator" : name[..Math.Min(name.Length, 120)];
    }
}
