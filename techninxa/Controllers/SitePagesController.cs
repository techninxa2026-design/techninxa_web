using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using techninxa.Models;
using Techninxa;
using Techninxa.Models;
using Techninxa.Services;

namespace techninxa.Controllers
{
    /// <summary>
    /// Cytech Engineering corporate pages and inquiries. The original IT & IoT
    /// controller and its data flows remain independent.
    /// </summary>
    public class SitePagesController : Controller
    {
        private static readonly string[] Divisions =
        {
            "Electrical Supply & Installation",
            "Manpower Services",
            "Networking Services",
            "IT & IoT Services",
            "Supply of Industrial Products",
            "System Integration",
            "Installation & Commissioning",
            "Maintenance & Support",
            "Technical Consultation"
        };

        private readonly ApplicationDbContext _db;
        private readonly ILogger<SitePagesController> _logger;
        private readonly ProductCatalogue _catalogue;
        private readonly IWebHostEnvironment _environment;

        public SitePagesController(ApplicationDbContext db, ILogger<SitePagesController> logger, ProductCatalogue catalogue, IWebHostEnvironment environment)
        {
            _db = db;
            _logger = logger;
            _catalogue = catalogue;
            _environment = environment;
        }

        public async Task<IActionResult> Home(CancellationToken ct)
        {
            SetPage("Engineering, Technology & Manpower Services",
                "Cytech Engineering in Dhaka supplies industrial and electrical equipment and provides integration, installation, maintenance, networking, IT & IoT and manpower services.");
            var webRoot = _environment.WebRootPath
                ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var appPath = Path.Combine(webRoot, "uploads", "cytech-manpower.apk");
            ViewData["AndroidAppAvailable"] =
                System.IO.File.Exists(appPath) && new FileInfo(appPath).Length > 0;
            var desktopPath = Path.Combine(webRoot, "uploads", "cytech-manpower-desktop.exe");
            ViewData["DesktopAppAvailable"] =
                System.IO.File.Exists(desktopPath) && new FileInfo(desktopPath).Length > 0;
            return View("Home", await _catalogue.ListAsync(ct));
        }

        [HttpGet("/about")]
        public async Task<IActionResult> About(CancellationToken ct)
        {
            SetPage("About", "Learn about Cytech Engineering and its four technical service divisions.");
            return View("About", await _catalogue.ListAsync(ct));
        }

        [HttpGet("/contact")]
        public async Task<IActionResult> Contact(CancellationToken ct)
        {
            SetPage("Contact", "Contact Cytech Engineering about electrical, manpower, networking or IT & IoT requirements.");
            var requestedDivision = Request.Query["service"].ToString();
            var requestedProduct = await _catalogue.FindForInquiryAsync(Request.Query["productSlug"].ToString(), Request.Query["product"].ToString(), ct);
            var model = new CorporateInquiryViewModel
            {
                ServiceDivision = Divisions.Contains(requestedDivision, StringComparer.Ordinal)
                    ? requestedDivision
                    : requestedProduct != null ? "Supply of Industrial Products" : string.Empty,
                InquiryType = requestedDivision == "Manpower Services" ? "Manpower request" : "Request a quotation",
                Details = requestedProduct != null
                    ? $"Please provide a quotation and availability for {requestedProduct.Title}."
                    : string.Empty
            };
            return View("Contact", model);
        }

        [HttpPost("/contact")]
        [EnableRateLimiting("public-write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SubmitInquiry(CorporateInquiryViewModel model)
        {
            SetPage("Contact", "Submit a corporate inquiry to Cytech Engineering.");

            if (!Divisions.Contains(model.ServiceDivision, StringComparer.Ordinal))
                ModelState.AddModelError(nameof(model.ServiceDivision), "Select a valid service division.");

            // Honeypot: silently ignore automated submissions.
            if (!string.IsNullOrWhiteSpace(model.Website))
                return RedirectToAction(nameof(Contact));

            if (!ModelState.IsValid)
                return View("Contact", model);

            var details = model.Details.Trim();
            var message =
                "[CYTECH CORPORATE INQUIRY]\n" +
                $"Division: {model.ServiceDivision}\n" +
                $"Inquiry: {model.InquiryType}\n" +
                $"Company: {model.Company?.Trim() ?? "Not specified"}\n" +
                $"Phone: {model.Phone.Trim()}\n\n" +
                details;

            if (message.Length > 2000)
            {
                ModelState.AddModelError(nameof(model.Details), "Please shorten your requirement details.");
                return View("Contact", model);
            }

            try
            {
                _db.ContactMessages.Add(new ContactMessage
                {
                    Name = model.Name.Trim(),
                    Email = model.Email.Trim(),
                    // Division details are kept in Message; do not mislabel web/software as IoT.
                    ProjectType = ProjectType.Other,
                    Message = message,
                    CreatedAt = DateTime.UtcNow
                });
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Unable to save Cytech corporate inquiry.");
                ModelState.AddModelError(string.Empty,
                    "The inquiry could not be saved right now. Please try again later.");
                return View("Contact", model);
            }

            TempData["CorporateInquirySuccess"] =
                "Thank you. Your inquiry has been received for review.";
            return RedirectToAction(nameof(Contact));
        }

        [HttpGet("/blog")]
        public IActionResult Blog()
        {
            SetPage("Blog", "Cytech Engineering blog.");
            return View("Placeholder");
        }

        [HttpGet("/products")]
        public async Task<IActionResult> Products(CancellationToken ct)
        {
            SetPage("Products", "Explore the Cytech Engineering industrial product catalogue.");
            return View("Products", await _catalogue.ListAsync(ct));
        }

        [HttpGet("/products/{slug}")]
        public async Task<IActionResult> ProductDetails(string slug, CancellationToken ct)
        {
            var products = await _catalogue.ListAsync(ct);
            var item = products.FirstOrDefault(product => string.Equals(product.Slug, slug, StringComparison.OrdinalIgnoreCase));
            if (item == null) return NotFound();
            SetPage(item.Title, item.Description);
            ViewData["ActiveProductSection"] = item.Family;
            var related = products.Where(product => product.Family == item.Family && product.Slug != item.Slug).Take(4).ToArray();
            return View("ProductDetails", new CatalogueProductDetails(item, related));
        }

        [HttpGet("/services")]
        public async Task<IActionResult> Services(CancellationToken ct)
        {
            SetPage("Services", "Cytech Engineering supplies industrial products and provides system integration, installation, commissioning, maintenance, support and technical consultation.");
            return View("Services", await _catalogue.ListAsync(ct));
        }

        private void SetPage(string title, string description)
        {
            ViewData["Title"] = title;
            ViewData["Description"] = description;
            ViewData["ActiveDivision"] = "none";
            ViewData["IsCorporatePage"] =
                title != "Blog";
            ViewData["CanonicalUrl"] = $"{Request.Scheme}://{Request.Host}{Request.Path}";
        }
    }
}
