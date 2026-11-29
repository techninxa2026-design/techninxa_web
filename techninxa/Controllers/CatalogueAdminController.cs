using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Techninxa;
using Techninxa.Models;
using Techninxa.Services;

namespace techninxa.Controllers;

[Route("/admin/products")]
[AutoValidateAntiforgeryToken]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class CatalogueAdminController(ApplicationDbContext db, ILogger<CatalogueAdminController> logger) : Controller
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            context.Result = RedirectToAction(nameof(HomeController.AdminAccess), "Home");
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var products = await db.CatalogueProducts.AsNoTracking()
            .OrderBy(item => item.Family).ThenBy(item => item.Title).ToListAsync(ct);
        return View(products);
    }

    [HttpGet("add")]
    public IActionResult Create() => View("Edit", new CatalogueProductForm());

    [HttpPost("add")]
    public async Task<IActionResult> Create(CatalogueProductForm form, CancellationToken ct)
    {
        ValidateForm(form);
        if (!ModelState.IsValid)
            return View("Edit", form);

        var slug = Regex.Replace(form.Title.Trim().ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
        if (slug.Length == 0)
            slug = Guid.NewGuid().ToString("N");
        if (await db.CatalogueProducts.AnyAsync(item => item.Slug == slug, ct))
        {
            ModelState.AddModelError(nameof(form.Title), "A product already uses this URL. Choose a different title.");
            return View("Edit", form);
        }

        var product = new CatalogueProduct { Slug = slug };
        ApplyForm(product, form);
        db.CatalogueProducts.Add(product);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Could not add catalogue product {Slug}", slug);
            ModelState.AddModelError(string.Empty, "The product could not be saved. Check the title and try again.");
            return View("Edit", form);
        }

        TempData["ProductStatus"] = "Product added and published.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{id:int}/edit")]
    public async Task<IActionResult> Edit([FromRoute] int id, CancellationToken ct)
    {
        var product = await db.CatalogueProducts.FindAsync([id], ct);
        if (product is null)
            return NotFound();

        return EditView(product, new CatalogueProductForm
        {
            Title = product.Title,
            Family = product.Family,
            Description = product.Description,
            ProductTypes = product.ProductTypes,
            BrandNames = product.BrandNames,
            ImageUrl = product.ImageUrl,
            Version = product.Version
        });
    }

    [HttpPost("{id:int}/edit")]
    public async Task<IActionResult> Edit([FromRoute] int id, CatalogueProductForm form, CancellationToken ct)
    {
        var product = await db.CatalogueProducts.FindAsync([id], ct);
        if (product is null)
            return NotFound();

        ValidateForm(form);
        if (form.Version is not { Length: 8 })
            ModelState.AddModelError(string.Empty, "Reload the edit page before saving this product.");
        if (!ModelState.IsValid)
            return EditView(product, form);

        db.Entry(product).Property(item => item.Version).OriginalValue = form.Version!;
        ApplyForm(product, form);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["ProductStatus"] = "This product changed while you were editing it. Open it again to review the latest version.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Could not update catalogue product {ProductId}", id);
            ModelState.AddModelError(string.Empty, "The product could not be saved. Try again.");
            return EditView(product, form);
        }

        TempData["ProductStatus"] = "Product updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete([FromRoute] int id, byte[]? version, CancellationToken ct)
    {
        if (version is not { Length: 8 })
            return BadRequest();

        var product = await db.CatalogueProducts.FindAsync([id], ct);
        if (product is null)
            return NotFound();

        db.Entry(product).Property(item => item.Version).OriginalValue = version;
        db.CatalogueProducts.Remove(product);
        try
        {
            await db.SaveChangesAsync(ct);
            TempData["ProductStatus"] = "Product removed from the catalogue.";
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["ProductStatus"] = "This product changed. Review the latest version before deleting it.";
        }
        return RedirectToAction(nameof(Index));
    }

    private IActionResult EditView(CatalogueProduct product, CatalogueProductForm form)
    {
        ViewData["ProductId"] = product.Id;
        ViewData["ProductSlug"] = product.Slug;
        return View("Edit", form);
    }

    private void ValidateForm(CatalogueProductForm form)
    {
        if (!CytechCatalogue.Families.Contains(form.Family))
            ModelState.AddModelError(nameof(form.Family), "Choose a product family.");
        if (ProductCatalogue.SplitList(form.ProductTypes).Length == 0)
            ModelState.AddModelError(nameof(form.ProductTypes), "Enter at least one product type.");
        if (!string.IsNullOrWhiteSpace(form.ImageUrl) &&
            (!Uri.TryCreate(form.ImageUrl.Trim(), UriKind.Absolute, out var image) || image.Scheme != Uri.UriSchemeHttps || image.UserInfo.Length != 0))
            ModelState.AddModelError(nameof(form.ImageUrl), "Enter an HTTPS image URL.");
    }

    private static void ApplyForm(CatalogueProduct product, CatalogueProductForm form)
    {
        product.Title = form.Title.Trim();
        product.Family = form.Family;
        product.Description = form.Description.Trim();
        product.ProductTypes = string.Join('\n', ProductCatalogue.SplitList(form.ProductTypes));
        product.BrandNames = form.BrandNames?.Trim();
        product.ImageUrl = form.ImageUrl?.Trim();
    }
}
