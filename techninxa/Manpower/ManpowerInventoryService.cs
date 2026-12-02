using System.Data;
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
            q = q.Where(item => item.Name.Contains(term) || item.ShopName.Contains(term));
        }
        return await q.OrderBy(item => item.IsArchived).ThenBy(item => item.Name).ToListAsync(ct);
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
        CancellationToken ct = default)
    {
        name = Required(name, "Product name", 2, 160);
        shopName = Required(shopName, "Shop name", 2, 160);
        shopAddress = Required(shopAddress, "Shop address", 3, 500);
        ValidateQuantity(initialQuantity, allowZero: true, "Initial quantity");
        if (string.IsNullOrWhiteSpace(photoFileName))
            throw new InventoryRuleException("A product photo is required.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var now = DateTime.UtcNow;
        var item = new MmInventoryItem
        {
            Name = name, ShopName = shopName, ShopAddress = shopAddress,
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
                ShopNameSnapshot = shopName, ShopAddressSnapshot = shopAddress,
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
        byte[]? expectedVersion, CancellationToken ct = default)
    {
        name = Required(name, "Product name", 2, 160);
        shopName = Required(shopName, "Shop name", 2, 160);
        shopAddress = Required(shopAddress, "Shop address", 3, 500);
        var item = await db.InventoryItems.SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new InventoryRuleException("Inventory item not found.", InventoryProblemKind.NotFound);
        if (item.IsArchived) throw new InventoryRuleException("Restore this item before editing it.", InventoryProblemKind.Conflict);
        if (expectedVersion is not { Length: > 0 })
            throw new InventoryRuleException("Refresh the item before saving changes.", InventoryProblemKind.Conflict);

        db.Entry(item).Property(row => row.RowVersion).OriginalValue = expectedVersion;
        item.Name = name;
        item.ShopName = shopName;
        item.ShopAddress = shopAddress;
        if (!string.IsNullOrWhiteSpace(photoFileName)) item.PhotoFileName = photoFileName;
        if (removeBusinessCard) item.BusinessCardFileName = null;
        else if (!string.IsNullOrWhiteSpace(businessCardFileName)) item.BusinessCardFileName = businessCardFileName;
        item.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(ct);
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
