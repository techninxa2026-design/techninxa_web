using Microsoft.EntityFrameworkCore;
using Techninxa.Models;

namespace Techninxa.Services;

public sealed class ProductCatalogue(ApplicationDbContext db)
{
    public async Task<IReadOnlyList<CatalogueCategory>> ListAsync(CancellationToken ct)
    {
        var products = await db.CatalogueProducts.AsNoTracking()
            .OrderBy(product => product.SourceNumber == null)
            .ThenBy(product => product.SourceNumber)
            .ThenBy(product => product.Title)
            .ThenBy(product => product.Id)
            .ToListAsync(ct);
        return products.Select(ToCategory).ToArray();
    }

    public async Task<CatalogueCategory?> FindForInquiryAsync(string slug, string title, CancellationToken ct)
    {
        var query = db.CatalogueProducts.AsNoTracking();
        CatalogueProduct? product;
        if (!string.IsNullOrEmpty(slug))
            product = await query.FirstOrDefaultAsync(item => item.Slug == slug, ct);
        else if (!string.IsNullOrEmpty(title))
            product = await query.OrderBy(item => item.Id).FirstOrDefaultAsync(item => item.Title == title, ct);
        else
            return null;

        return product is null ? null : ToCategory(product);
    }

    public static string[] SplitList(string? lines) =>
        lines?.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];

    private static CatalogueCategory ToCategory(CatalogueProduct product) => new(
        product.SourceNumber, product.Slug, product.Title, product.Family, product.Description,
        SplitList(product.ProductTypes), SplitList(product.BrandNames), product.ImageUrl);
}
