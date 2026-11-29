namespace Techninxa.Services;

public sealed record CatalogueCategory(
    int? Number,
    string Slug,
    string Title,
    string Family,
    string Description,
    string[] Products,
    string[] Brands,
    string? ImageUrl)
{
    public int? SourcePage => Number + 1;
}

public sealed record CytechService(string Slug, string Name, string Summary);

public static class CytechCatalogue
{
    public const string BusinessName = "Cytech Engineering";
    public const string Email = "info@cytechbd.com";
    public const string Website = "www.cytechbd.com";
    public const string PhonePrimary = "+8801711015660";
    public const string PhoneSecondary = "+8801790379729";
    public const string Address = "BSCIC Electronic Complex, Level 6, Avenue 4, Road 3, Section 7, Mirpur, Dhaka, Bangladesh";

    public static readonly IReadOnlyList<CytechService> Services = new[]
    {
        new CytechService("industrial-products", "Supply of Industrial Products", "Industrial automation, instrumentation, electrical, networking, safety, security and power products."),
        new CytechService("system-integration", "System Integration", "Integration of industrial control, connectivity and related technical systems."),
        new CytechService("installation-commissioning", "Installation & Commissioning", "Installation and commissioning for industrial and technical systems."),
        new CytechService("maintenance-support", "Maintenance & Support", "Technical maintenance, product support and after-sales assistance."),
        new CytechService("technical-consultation", "Technical Consultation", "Consultation to identify suitable equipment and engineering approaches.")
    };

    public static readonly IReadOnlyList<string> Industries = new[]
    {
        "Manufacturing", "Food & Beverage", "Pharmaceuticals", "Oil & Gas",
        "Power & Energy", "Water & Wastewater", "Building & Infrastructure"
    };

    public static readonly IReadOnlyList<string> Families = new[]
    {
        "Networking & Connectivity",
        "Automation & Instrumentation",
        "Electrical & Power",
        "Safety & Security",
        "Industrial Infrastructure"
    };
}
