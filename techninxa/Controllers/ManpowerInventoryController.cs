using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Techninxa.Manpower;
using Techninxa.Services;

namespace techninxa.Controllers;

public sealed partial class ManpowerController
{
    [HttpPost("inventory/items/save")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> SaveInventoryItem(Guid? id, string name, string shopName,
        string shopAddress, int? initialQuantity, IFormFile? photo, IFormFile? businessCard,
        bool removeBusinessCard, string? rowVersion, decimal? unitPrice = null, Guid? supplierId = null)
    {
        if (!Admin) return Denied();
        string? newPhoto = null;
        string? newCard = null;
        try
        {
            if (id is null && unitPrice is null)
                throw new InventoryRuleException("Enter the product unit price in BDT.");
            if (removeBusinessCard && businessCard is { Length: > 0 })
                throw new InventoryRuleException("Choose either a replacement business card or removal, not both.");
            if (photo is { Length: > 0 })
            {
                if (ManagedUploads.ImageError(photo) is { } error)
                    throw new InventoryRuleException(error);
                newPhoto = await inventoryFiles.SaveAsync(photo, HttpContext.RequestAborted);
            }
            if (businessCard is { Length: > 0 })
            {
                if (ManagedUploads.ImageError(businessCard) is { } error)
                    throw new InventoryRuleException("Shop business card: " + error);
                newCard = await inventoryFiles.SaveAsync(businessCard, HttpContext.RequestAborted);
            }

            if (id is null)
            {
                if (newPhoto is null)
                    throw new InventoryRuleException("Add a product photo to create this inventory item.");
                var created = await inventory.CreateItemAsync(name, shopName, shopAddress, initialQuantity ?? 0,
                    newPhoto, newCard, UserId, ActorName, HttpContext.RequestAborted, unitPrice, supplierId);
                await notifications.PublishToAdminsAsync("Inventory item added",
                    $"{ActorName} added {created.Name} to the inventory.","operations","normal",
                    UserId,ActorName,ct:HttpContext.RequestAborted);
                newPhoto = null;
                newCard = null;
                TempData["Success"] = "Inventory item added with its opening stock recorded.";
            }
            else
            {
                var existing = await db.InventoryItems.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == id.Value, HttpContext.RequestAborted);
                if (existing is null) throw new InventoryRuleException("Inventory item not found.", InventoryProblemKind.NotFound);
                byte[]? version = null;
                if (!string.IsNullOrWhiteSpace(rowVersion))
                {
                    try { version = Convert.FromBase64String(rowVersion); }
                    catch (FormatException) { throw new InventoryRuleException("Refresh the item before saving changes.", InventoryProblemKind.Conflict); }
                }
                var updated = await inventory.UpdateItemAsync(id.Value, name, shopName, shopAddress,
                    newPhoto, newCard, removeBusinessCard, version, HttpContext.RequestAborted,
                    unitPrice, supplierId);
                await notifications.PublishToAdminsAsync("Inventory item updated",
                    $"{ActorName} updated {updated.Name} in the inventory.","operations","normal",
                    UserId,ActorName,ct:HttpContext.RequestAborted);
                if (newPhoto is not null && newPhoto != existing.PhotoFileName) inventoryFiles.Delete(existing.PhotoFileName);
                if ((removeBusinessCard || newCard is not null) && existing.BusinessCardFileName != updated.BusinessCardFileName)
                    inventoryFiles.Delete(existing.BusinessCardFileName);
                newPhoto = null;
                newCard = null;
                TempData["Success"] = "Inventory item details updated. Stock history is unchanged.";
            }
        }
        catch (InventoryRuleException ex)
        {
            inventoryFiles.Delete(newPhoto);
            inventoryFiles.Delete(newCard);
            TempData["Error"] = ex.Message;
            return Back("inventory-items");
        }
        catch
        {
            inventoryFiles.Delete(newPhoto);
            inventoryFiles.Delete(newCard);
            throw;
        }
        return Back("inventory-items");
    }

    [HttpPost("inventory/suppliers/save")]
    public async Task<IActionResult> SaveInventorySupplier(Guid? id, string name, string address, string? rowVersion)
    {
        if (!Admin) return Denied();
        try
        {
            if (id is null)
            {
                var created = await inventory.CreateSupplierAsync(name, address, HttpContext.RequestAborted);
                await notifications.PublishToAdminsAsync("Supplier added",
                    $"{ActorName} added {created.Name} to the supplier directory.","operations","normal",
                    UserId,ActorName,ct:HttpContext.RequestAborted);
                TempData["Success"] = "Supplier added to the company directory.";
                return RedirectToAction("Index", new { tab = "suppliers", supplierId = created.Id });
            }

            byte[]? version = null;
            if (!string.IsNullOrWhiteSpace(rowVersion))
            {
                try { version = Convert.FromBase64String(rowVersion); }
                catch (FormatException) { throw new InventoryRuleException("Refresh this supplier before saving changes.", InventoryProblemKind.Conflict); }
            }
            var updated = await inventory.UpdateSupplierAsync(id.Value, name, address, version, HttpContext.RequestAborted);
            await notifications.PublishToAdminsAsync("Supplier details updated",
                $"{ActorName} updated supplier {updated.Name}.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Supplier details updated for all linked products.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction("Index", new { tab = "suppliers", supplierId = id });
    }

    [HttpPost("inventory/suppliers/delete")]
    public async Task<IActionResult> DeleteInventorySupplier(Guid id)
    {
        if (!Admin) return Denied();
        try
        {
            var supplierName=await db.InventorySuppliers.Where(row=>row.Id==id)
                .Select(row=>row.Name).FirstOrDefaultAsync(HttpContext.RequestAborted)??"Supplier";
            await inventory.DeleteSupplierAsync(id, HttpContext.RequestAborted);
            await notifications.PublishToAdminsAsync("Supplier removed",
                $"{ActorName} removed supplier {supplierName} from the directory.","operations","important",
                UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Supplier removed from the directory.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("suppliers");
    }

    [HttpPost("inventory/items/delete")]
    public async Task<IActionResult> DeleteInventoryItem(Guid id)
    {
        if (!Admin) return Denied();
        try
        {
            var result = await inventory.DeleteOrArchiveAsync(id, HttpContext.RequestAborted);
            if (!result.Archived)
            {
                inventoryFiles.Delete(result.Item.PhotoFileName);
                inventoryFiles.Delete(result.Item.BusinessCardFileName);
            }
            await notifications.PublishToAdminsAsync(result.Archived?"Inventory item archived":"Inventory item deleted",
                $"{ActorName} {(result.Archived?"archived":"deleted")} {result.Item.Name}.","operations","important",
                UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = result.Archived
                ? "Item archived. Its movement history remains available."
                : "Item deleted. It had no stock or movement history.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory-items");
    }

    [HttpPost("inventory/items/restore")]
    public async Task<IActionResult> RestoreInventoryItem(Guid id)
    {
        if (!Admin) return Denied();
        try
        {
            var restored=await inventory.SetArchivedAsync(id, false, HttpContext.RequestAborted);
            await notifications.PublishToAdminsAsync("Inventory item restored",
                $"{ActorName} restored {restored.Name} to the active inventory.","operations","normal",
                UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Inventory item restored.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory-items");
    }

    [HttpPost("inventory/stock/receive")]
    public async Task<IActionResult> ReceiveInventoryStock(Guid itemId, int quantity, string? reason, Guid requestId)
    {
        if (!Admin) return Denied();
        try
        {
            var result=await inventory.ReceiveAsync(itemId, quantity, reason, requestId, UserId, ActorName, HttpContext.RequestAborted);
            if(!result.Replayed)
                await notifications.PublishToAdminsAsync("Stock received",
                    $"{ActorName} received {quantity} unit(s) of {result.Item.Name} into inventory.","operations","normal",
                    UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Stock receipt recorded.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory");
    }

    [HttpPost("inventory/stock/issue")]
    public async Task<IActionResult> IssueInventoryStock(Guid itemId, int quantity, string recipientName,
        string? reason, Guid requestId)
    {
        if (!Admin) return Denied();
        try
        {
            var result=await inventory.IssueAsync(itemId, quantity, recipientName, reason, requestId,
                UserId, ActorName, HttpContext.RequestAborted);
            if(!result.Replayed)
                await notifications.PublishToAdminsAsync("Inventory stock issued",
                    $"{ActorName} issued {quantity} unit(s) of {result.Item.Name} to {recipientName.Trim()}.","operations","important",
                    UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Stock issue recorded. Reconcile unused units when they return.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory");
    }

    [HttpPost("inventory/stock/correct")]
    public async Task<IActionResult> CorrectInventoryIssue(Guid issueId, int targetQuantity,
        string reason, Guid requestId)
    {
        if (!Admin) return Denied();
        try
        {
            var result=await inventory.CorrectIssueAsync(issueId, targetQuantity, reason, requestId,
                UserId, ActorName, HttpContext.RequestAborted);
            if(!result.Replayed)
                await notifications.PublishToAdminsAsync("Inventory issue corrected",
                    $"{ActorName} corrected the issued quantity for {result.Item.Name} to {targetQuantity} unit(s).",
                    "operations","important",UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Issue correction recorded; the stock balance and audit trail were updated.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory");
    }

    [HttpPost("inventory/stock/settle")]
    public async Task<IActionResult> SettleInventoryIssue(Guid issueId, int usedQuantity,
        int returnedQuantity, string? reason, Guid requestId)
    {
        if (!Admin) return Denied();
        try
        {
            var result=await inventory.SettleIssueAsync(issueId, usedQuantity, returnedQuantity, reason,
                requestId, UserId, ActorName, HttpContext.RequestAborted);
            if(!result.Replayed)
                await notifications.PublishToAdminsAsync("Inventory issue settled",
                    $"{ActorName} recorded {usedQuantity} used and {returnedQuantity} returned unit(s) of {result.Item.Name}.",
                    "operations","normal",UserId,ActorName,ct:HttpContext.RequestAborted);
            TempData["Success"] = "Issue usage recorded; returned units were added back to available stock.";
        }
        catch (InventoryRuleException ex) { TempData["Error"] = ex.Message; }
        return Back("inventory");
    }

    [HttpGet("inventory/items/{id:guid}/photo")]
    public async Task<IActionResult> InventoryItemPhoto(Guid id)
    {
        if (!Admin) return Denied();
        var item = await db.InventoryItems.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id, HttpContext.RequestAborted);
        if (item is null) return NotFound();
        return PrivateInventoryImage(item.PhotoFileName);
    }

    [HttpGet("inventory/items/{id:guid}/business-card")]
    public async Task<IActionResult> InventoryShopBusinessCard(Guid id)
    {
        if (!Admin) return Denied();
        var item = await db.InventoryItems.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id, HttpContext.RequestAborted);
        if (item?.BusinessCardFileName is not { } fileName) return NotFound();
        return PrivateInventoryImage(fileName);
    }

    private IActionResult PrivateInventoryImage(string fileName)
    {
        var path = inventoryFiles.Resolve(fileName);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(path, ManpowerInventoryFiles.ContentType(fileName));
    }
}
