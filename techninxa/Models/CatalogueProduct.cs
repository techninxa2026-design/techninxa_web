using System.ComponentModel.DataAnnotations;
using Techninxa.Services;

namespace Techninxa.Models;

public sealed class CatalogueProduct
{
    public int Id { get; set; }
    public int? SourceNumber { get; set; }

    [MaxLength(160)]
    public string Slug { get; set; } = string.Empty;

    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(80)]
    public string Family { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(4000)]
    public string ProductTypes { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? BrandNames { get; set; }

    [MaxLength(500)]
    public string? ImageUrl { get; set; }

    [Timestamp]
    public byte[] Version { get; set; } = [];
}

public sealed class CatalogueProductForm
{
    [Required, StringLength(150)]
    public string Title { get; set; } = string.Empty;

    [Required, StringLength(80)]
    public string Family { get; set; } = string.Empty;

    [Required, StringLength(1000)]
    public string Description { get; set; } = string.Empty;

    [Required, StringLength(4000)]
    [Display(Name = "Product types")]
    public string ProductTypes { get; set; } = string.Empty;

    [StringLength(2000)]
    [Display(Name = "Brands")]
    public string? BrandNames { get; set; }

    [StringLength(500)]
    [Display(Name = "Product image URL")]
    public string? ImageUrl { get; set; }

    public byte[]? Version { get; set; }
}

public sealed record CatalogueProductDetails(CatalogueCategory Product, IReadOnlyList<CatalogueCategory> RelatedProducts);
