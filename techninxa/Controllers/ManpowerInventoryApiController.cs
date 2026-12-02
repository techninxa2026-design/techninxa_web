using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;
using Techninxa.Services;

namespace techninxa.Controllers;

public sealed partial class ManpowerApiController
{
    private Task<int> PublishInventoryActivityAsync(MmPerson actor,string title,string message,
        string priority="normal",CancellationToken ct=default) =>
        notifications.PublishToAdminsAsync(title,message,"operations",priority,
            actor.Id,actor.Name,ct:ct);

    public sealed class InventoryItemInput
    {
        public string Name { get; set; } = "";
        public Guid? SupplierId { get; set; }
        public string ShopName { get; set; } = "";
        public string ShopAddress { get; set; } = "";
        public decimal? UnitPrice { get; set; }
        public int InitialQuantity { get; set; }
        public IFormFile? Photo { get; set; }
        public IFormFile? BusinessCard { get; set; }
        public bool RemoveBusinessCard { get; set; }
        public string? RowVersion { get; set; }
    }

    public sealed class InventorySupplierInput
    {
        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public string? RowVersion { get; set; }
    }

    public sealed record InventoryReceiptInput(int Quantity, string? Reason, Guid RequestId);
    public sealed record InventoryIssueInput(int Quantity, string RecipientName, string? Reason, Guid RequestId);
    public sealed record InventoryCorrectionInput(int TargetQuantity, string Reason, Guid RequestId);
    public sealed record InventorySettlementInput(int UsedQuantity, int ReturnedQuantity, string? Reason, Guid RequestId);

    private static object InventoryItemDto(MmInventoryItem item) => new
    {
        id = item.Id,
        name = item.Name,
        photoUrl = $"/api/v1/manpower/inventory/items/{item.Id}/photo",
        supplierId = item.SupplierId,
        supplierName = item.ShopName,
        supplierAddress = item.ShopAddress,
        unitPrice = item.UnitPrice,
        // Keep these aliases while existing Flutter clients still send shop fields.
        shopName = item.ShopName,
        shopAddress = item.ShopAddress,
        businessCardUrl = item.BusinessCardFileName is null
            ? null : $"/api/v1/manpower/inventory/items/{item.Id}/business-card",
        quantityOnHand = item.QuantityOnHand,
        isArchived = item.IsArchived,
        createdAtUtc = item.CreatedAtUtc,
        updatedAtUtc = item.UpdatedAtUtc,
        rowVersion = Convert.ToBase64String(item.RowVersion)
    };

    private static object InventorySupplierDto(MmInventorySupplierSummary summary) => new
    {
        id = summary.Supplier.Id,
        name = summary.Supplier.Name,
        address = summary.Supplier.Address,
        productCount = summary.ProductCount,
        activeProductCount = summary.ActiveProductCount,
        inStockProductCount = summary.InStockProductCount,
        outOfStockProductCount = summary.OutOfStockProductCount,
        archivedProductCount = summary.ArchivedProductCount,
        unpricedProductCount = summary.UnpricedProductCount,
        unitsOnHand = summary.UnitsOnHand,
        estimatedStockValue = summary.InventoryValue,
        // Keep the initial supplier API field as an alias for early clients.
        inventoryValue = summary.InventoryValue,
        updatedAtUtc = summary.Supplier.UpdatedAtUtc,
        rowVersion = Convert.ToBase64String(summary.Supplier.RowVersion)
    };

    private static object InventorySupplierProfileDto(MmInventorySupplier supplier) => new
    {
        id = supplier.Id,
        name = supplier.Name,
        address = supplier.Address,
        createdAtUtc = supplier.CreatedAtUtc,
        updatedAtUtc = supplier.UpdatedAtUtc,
        rowVersion = Convert.ToBase64String(supplier.RowVersion)
    };

    private static object InventoryMovementDto(MmInventoryMovement movement, string? itemName = null) => new
    {
        id = movement.Id,
        itemId = movement.ItemId,
        itemName,
        type = movement.Type,
        quantity = movement.Quantity,
        stockDelta = movement.StockDelta,
        usedQuantity = movement.UsedQuantity,
        returnedQuantity = movement.ReturnedQuantity,
        relatedMovementId = movement.RelatedMovementId,
        targetIssueQuantity = movement.TargetIssueQuantity,
        recipientName = movement.RecipientName,
        reason = movement.Reason,
        shopNameSnapshot = movement.ShopNameSnapshot,
        shopAddressSnapshot = movement.ShopAddressSnapshot,
        actorId = movement.ActorId,
        actorName = movement.ActorName,
        createdAtUtc = movement.CreatedAtUtc
    };

    private IActionResult InventoryApiError(InventoryRuleException exception) => exception.Kind switch
    {
        InventoryProblemKind.NotFound => NotFound(new { error = exception.Message }),
        InventoryProblemKind.Conflict => Conflict(new { error = exception.Message }),
        _ => BadRequest(new { error = exception.Message })
    };

    private static string? ValidateInventoryUpload(IFormFile? file, string label)
    {
        if (file is null || file.Length == 0) return null;
        var error = ManagedUploads.ImageError(file);
        return error is null ? null : $"{label}: {error}";
    }

    [HttpGet("inventory/items")]
    public async Task<IActionResult> InventoryItems([FromQuery] bool includeArchived = false,
        [FromQuery] string? q = null, CancellationToken ct = default)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var items = await inventory.GetItemsAsync(includeArchived, q, ct);
        return Ok(new { items = items.Select(InventoryItemDto) });
    }

    [HttpGet("inventory/suppliers")]
    public async Task<IActionResult> InventorySuppliers([FromQuery] string? q = null,
        [FromQuery] string? stock = "all", [FromQuery] int take = 300, CancellationToken ct = default)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var suppliers = await inventory.GetSuppliersAsync(q, stock, take, ct);
        return Ok(new { suppliers = suppliers.Select(InventorySupplierDto) });
    }

    [HttpGet("inventory/suppliers/{id:guid}")]
    public async Task<IActionResult> InventorySupplier(Guid id, [FromQuery] string? q = null,
        [FromQuery] string? filter = "active", [FromQuery] int take = 500, CancellationToken ct = default)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var summary = await inventory.GetSupplierSummaryAsync(id, ct);
        if (summary is null) return NotFound();
        var items = await inventory.GetSupplierItemsAsync(id, q, filter, take, ct);
        return Ok(new
        {
            supplier = InventorySupplierDto(summary),
            profile = InventorySupplierProfileDto(summary.Supplier),
            items = items.Select(InventoryItemDto)
        });
    }

    [HttpPost("inventory/suppliers")]
    public async Task<IActionResult> CreateInventorySupplier([FromBody] InventorySupplierInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        try
        {
            var supplier = await inventory.CreateSupplierAsync(input.Name, input.Address, ct);
            await PublishInventoryActivityAsync(actor,"Supplier added",
                $"{actor.Name} added {supplier.Name} to the supplier directory.",ct:ct);
            return Created($"/api/v1/manpower/inventory/suppliers/{supplier.Id}", InventorySupplierProfileDto(supplier));
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPut("inventory/suppliers/{id:guid}")]
    public async Task<IActionResult> UpdateInventorySupplier(Guid id,
        [FromBody] InventorySupplierInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (string.IsNullOrWhiteSpace(input.RowVersion))
            return Conflict(new { error = "Refresh this supplier before saving changes." });
        byte[] version;
        try { version = Convert.FromBase64String(input.RowVersion); }
        catch (FormatException) { return Conflict(new { error = "Supplier version is invalid. Refresh and try again." }); }
        try
        {
            var supplier=await inventory.UpdateSupplierAsync(id,input.Name,input.Address,version,ct);
            await PublishInventoryActivityAsync(actor,"Supplier details updated",
                $"{actor.Name} updated supplier {supplier.Name}.",ct:ct);
            return Ok(InventorySupplierProfileDto(supplier));
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpDelete("inventory/suppliers/{id:guid}")]
    public async Task<IActionResult> DeleteInventorySupplier(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        try
        {
            var supplierName=await db.InventorySuppliers.AsNoTracking().Where(row=>row.Id==id)
                .Select(row=>row.Name).FirstOrDefaultAsync(ct)??"Supplier";
            await inventory.DeleteSupplierAsync(id, ct);
            await PublishInventoryActivityAsync(actor,"Supplier removed",
                $"{actor.Name} removed supplier {supplierName} from the directory.","important",ct);
            return NoContent();
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpGet("inventory/items/{id:guid}")]
    public async Task<IActionResult> InventoryItem(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var item = await db.InventoryItems.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        return item is null ? NotFound() : Ok(InventoryItemDto(item));
    }

    [HttpGet("inventory/movements")]
    public async Task<IActionResult> InventoryMovements([FromQuery] Guid? itemId = null,
        [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var movements = await inventory.GetRecentMovementsAsync(itemId, take, ct);
        var ids = movements.Select(row => row.ItemId).Distinct().ToArray();
        var names = await db.InventoryItems.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.Name, ct);
        return Ok(new { movements = movements.Select(row => InventoryMovementDto(row,
            names.GetValueOrDefault(row.ItemId))) });
    }

    [HttpGet("inventory/issues/open")]
    public async Task<IActionResult> OpenInventoryIssues([FromQuery] int take = 100, CancellationToken ct = default)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var issues = await inventory.GetOpenIssuesAsync(take, ct);
        return Ok(new
        {
            issues = issues.Select(row => new
            {
                issue = InventoryMovementDto(row.Issue, row.Item.Name),
                item = InventoryItemDto(row.Item),
                effectiveQuantity = row.EffectiveQuantity,
                usedQuantity = row.UsedQuantity,
                returnedQuantity = row.ReturnedQuantity,
                remainingQuantity = row.RemainingQuantity
            })
        });
    }

    [HttpPost("inventory/items")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> CreateInventoryItem([FromForm] InventoryItemInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.Photo is null || input.Photo.Length == 0)
            return BadRequest(new { error = "A product photo is required." });
        if (ValidateInventoryUpload(input.Photo, "Product photo") is { } photoError)
            return BadRequest(new { error = photoError });
        if (ValidateInventoryUpload(input.BusinessCard, "Shop business card") is { } cardError)
            return BadRequest(new { error = cardError });

        string? photoName = null;
        string? cardName = null;
        try
        {
            photoName = await inventoryFiles.SaveAsync(input.Photo, ct);
            if (input.BusinessCard is { Length: > 0 }) cardName = await inventoryFiles.SaveAsync(input.BusinessCard, ct);
            var item = await inventory.CreateItemAsync(input.Name, input.ShopName, input.ShopAddress,
                input.InitialQuantity, photoName, cardName, actor.Id, actor.Name, ct,
                input.UnitPrice, input.SupplierId);
            await PublishInventoryActivityAsync(actor,"Inventory item added",
                $"{actor.Name} added {item.Name} to the inventory.",ct:ct);
            photoName = null;
            cardName = null;
            return Created($"/api/v1/manpower/inventory/items/{item.Id}", InventoryItemDto(item));
        }
        catch (InventoryRuleException ex)
        {
            inventoryFiles.Delete(photoName);
            inventoryFiles.Delete(cardName);
            return InventoryApiError(ex);
        }
        catch
        {
            inventoryFiles.Delete(photoName);
            inventoryFiles.Delete(cardName);
            throw;
        }
    }

    [HttpPut("inventory/items/{id:guid}")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> UpdateInventoryItem(Guid id, [FromForm] InventoryItemInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var existing = await db.InventoryItems.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (existing is null) return NotFound();
        if (input.RemoveBusinessCard && input.BusinessCard is { Length: > 0 })
            return BadRequest(new { error = "Choose either a replacement business card or removal, not both." });
        if (ValidateInventoryUpload(input.Photo, "Product photo") is { } photoError)
            return BadRequest(new { error = photoError });
        if (ValidateInventoryUpload(input.BusinessCard, "Shop business card") is { } cardError)
            return BadRequest(new { error = cardError });
        if (string.IsNullOrWhiteSpace(input.RowVersion))
            return Conflict(new { error = "Refresh the item before saving changes." });
        byte[] version;
        try { version = Convert.FromBase64String(input.RowVersion); }
        catch (FormatException) { return Conflict(new { error = "The item version is invalid. Refresh and try again." }); }

        string? photoName = null;
        string? cardName = null;
        try
        {
            if (input.Photo is { Length: > 0 }) photoName = await inventoryFiles.SaveAsync(input.Photo, ct);
            if (input.BusinessCard is { Length: > 0 }) cardName = await inventoryFiles.SaveAsync(input.BusinessCard, ct);
            var updated = await inventory.UpdateItemAsync(id, input.Name, input.ShopName, input.ShopAddress,
                photoName, cardName, input.RemoveBusinessCard, version, ct,
                input.UnitPrice, input.SupplierId);
            await PublishInventoryActivityAsync(actor,"Inventory item updated",
                $"{actor.Name} updated {updated.Name} in the inventory.",ct:ct);
            if (photoName is not null && photoName != existing.PhotoFileName) inventoryFiles.Delete(existing.PhotoFileName);
            if ((input.RemoveBusinessCard || cardName is not null) && existing.BusinessCardFileName != updated.BusinessCardFileName)
                inventoryFiles.Delete(existing.BusinessCardFileName);
            photoName = null;
            cardName = null;
            return Ok(InventoryItemDto(updated));
        }
        catch (InventoryRuleException ex)
        {
            inventoryFiles.Delete(photoName);
            inventoryFiles.Delete(cardName);
            return InventoryApiError(ex);
        }
        catch
        {
            inventoryFiles.Delete(photoName);
            inventoryFiles.Delete(cardName);
            throw;
        }
    }

    [HttpDelete("inventory/items/{id:guid}")]
    public async Task<IActionResult> DeleteOrArchiveInventoryItem(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        try
        {
            var result = await inventory.DeleteOrArchiveAsync(id, ct);
            if (!result.Archived)
            {
                inventoryFiles.Delete(result.Item.PhotoFileName);
                inventoryFiles.Delete(result.Item.BusinessCardFileName);
            }
            await PublishInventoryActivityAsync(actor,result.Archived?"Inventory item archived":"Inventory item deleted",
                $"{actor.Name} {(result.Archived?"archived":"deleted")} {result.Item.Name}.","important",ct);
            return Ok(new { id, archived = result.Archived, deleted = !result.Archived,
                message = result.Archived ? "Item archived; movement history was preserved." : "Item permanently deleted." });
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPost("inventory/items/{id:guid}/restore")]
    public async Task<IActionResult> RestoreInventoryItem(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        try {
            var restored=await inventory.SetArchivedAsync(id,false,ct);
            await PublishInventoryActivityAsync(actor,"Inventory item restored",
                $"{actor.Name} restored {restored.Name} to the active inventory.",ct:ct);
            return Ok(InventoryItemDto(restored));
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPost("inventory/items/{id:guid}/stock/receive")]
    public async Task<IActionResult> ReceiveInventoryStock(Guid id, [FromBody] InventoryReceiptInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.RequestId == Guid.Empty) return BadRequest(new { error = "requestId is required for safe retries." });
        try
        {
            var result = await inventory.ReceiveAsync(id, input.Quantity, input.Reason, input.RequestId,
                actor.Id, actor.Name, ct);
            if(!result.Replayed)
                await PublishInventoryActivityAsync(actor,"Stock received",
                    $"{actor.Name} received {input.Quantity} unit(s) of {result.Item.Name} into inventory.",ct:ct);
            return Ok(new { item = InventoryItemDto(result.Item), movement = InventoryMovementDto(result.Movement), replayed = result.Replayed });
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPost("inventory/items/{id:guid}/stock/issues")]
    public async Task<IActionResult> IssueInventoryStock(Guid id, [FromBody] InventoryIssueInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.RequestId == Guid.Empty) return BadRequest(new { error = "requestId is required for safe retries." });
        try
        {
            var result = await inventory.IssueAsync(id, input.Quantity, input.RecipientName, input.Reason,
                input.RequestId, actor.Id, actor.Name, ct);
            if(!result.Replayed)
                await PublishInventoryActivityAsync(actor,"Inventory stock issued",
                    $"{actor.Name} issued {input.Quantity} unit(s) of {result.Item.Name} to {input.RecipientName.Trim()}.","important",ct);
            return Ok(new { item = InventoryItemDto(result.Item), movement = InventoryMovementDto(result.Movement), replayed = result.Replayed });
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPost("inventory/issues/{issueId:guid}/correct")]
    public async Task<IActionResult> CorrectInventoryIssue(Guid issueId, [FromBody] InventoryCorrectionInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.RequestId == Guid.Empty) return BadRequest(new { error = "requestId is required for safe retries." });
        try
        {
            var result = await inventory.CorrectIssueAsync(issueId, input.TargetQuantity, input.Reason,
                input.RequestId, actor.Id, actor.Name, ct);
            if(!result.Replayed)
                await PublishInventoryActivityAsync(actor,"Inventory issue corrected",
                    $"{actor.Name} corrected the issued quantity for {result.Item.Name} to {input.TargetQuantity} unit(s).","important",ct);
            return Ok(new { item = InventoryItemDto(result.Item), movement = InventoryMovementDto(result.Movement), replayed = result.Replayed });
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpPost("inventory/issues/{issueId:guid}/settle")]
    public async Task<IActionResult> SettleInventoryIssue(Guid issueId, [FromBody] InventorySettlementInput input, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        if (input.RequestId == Guid.Empty) return BadRequest(new { error = "requestId is required for safe retries." });
        try
        {
            var result = await inventory.SettleIssueAsync(issueId, input.UsedQuantity, input.ReturnedQuantity,
                input.Reason, input.RequestId, actor.Id, actor.Name, ct);
            if(!result.Replayed)
                await PublishInventoryActivityAsync(actor,"Inventory issue settled",
                    $"{actor.Name} recorded {input.UsedQuantity} used and {input.ReturnedQuantity} returned unit(s) of {result.Item.Name}.",ct:ct);
            return Ok(new { item = InventoryItemDto(result.Item), movement = InventoryMovementDto(result.Movement), replayed = result.Replayed });
        }
        catch (InventoryRuleException ex) { return InventoryApiError(ex); }
    }

    [HttpGet("inventory/items/{id:guid}/photo")]
    public async Task<IActionResult> InventoryPhoto(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var item = await db.InventoryItems.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (item is null) return NotFound();
        return PrivateInventoryFile(item.PhotoFileName);
    }

    [HttpGet("inventory/items/{id:guid}/business-card")]
    public async Task<IActionResult> InventoryBusinessCard(Guid id, CancellationToken ct)
    {
        var actor = await Current(ct);
        if (actor is null) return Unauthorized();
        if (!actor.IsManpowerAdmin) return Forbid();
        var item = await db.InventoryItems.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (item?.BusinessCardFileName is not { } fileName) return NotFound();
        return PrivateInventoryFile(fileName);
    }

    private IActionResult PrivateInventoryFile(string fileName)
    {
        var path = inventoryFiles.Resolve(fileName);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(path, ManpowerInventoryFiles.ContentType(fileName));
    }
}
