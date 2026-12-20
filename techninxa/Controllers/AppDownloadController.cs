using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace techninxa.Controllers;

[Route("download-app")]
public sealed class AppDownloadController(IWebHostEnvironment environment) : Controller
{
    [HttpGet]
    public IActionResult Index() => ServeInstaller(false);

    [HttpHead]
    public IActionResult Head() => ServeInstaller(false);

    [HttpGet("/download-desktop")]
    [HttpHead("/download-desktop")]
    public IActionResult Desktop() => ServeInstaller(true);

    private IActionResult ServeInstaller(bool desktop)
    {
        var webRoot = environment.WebRootPath
            ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var packagePath = Path.Combine(webRoot, "uploads", desktop ? "cytech-manpower-desktop.exe" : "cytech-manpower.apk");

        Response.Headers["Cache-Control"] = "no-store";
        if (!System.IO.File.Exists(packagePath) || new FileInfo(packagePath).Length == 0)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ViewData["DesktopDownload"] = desktop;
            return View("Unavailable");
        }

        return PhysicalFile(
            packagePath,
            desktop ? "application/octet-stream" : "application/vnd.android.package-archive",
            desktop ? "CytechManpower-Setup-win-x64.exe" : "Cytech-Manpower.apk",
            enableRangeProcessing: true);
    }
}
