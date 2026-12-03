using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace techninxa.Controllers;

[Route("download-app")]
public sealed class AppDownloadController(IWebHostEnvironment environment) : Controller
{
    [HttpGet]
    public IActionResult Index()
    {
        var webRoot = environment.WebRootPath
            ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var packagePath = Path.Combine(webRoot, "uploads", "cytech-manpower.apk");

        Response.Headers["Cache-Control"] = "no-store";
        if (!System.IO.File.Exists(packagePath))
            return View("Unavailable");

        return PhysicalFile(
            packagePath,
            "application/vnd.android.package-archive",
            "Cytech-Manpower.apk",
            enableRangeProcessing: true);
    }
}
