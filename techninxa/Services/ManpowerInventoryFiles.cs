using System.Text.RegularExpressions;
using Techninxa.Manpower;

namespace Techninxa.Services;

/// <summary>Private image storage for inventory items and shop business cards.</summary>
public sealed class ManpowerInventoryFiles(
    ManpowerPermitReader reader,
    ILogger<ManpowerInventoryFiles> logger)
{
    private static readonly Regex SafeName = new(@"^[a-f0-9]{32}\.(jpg|png|webp)$", RegexOptions.Compiled);

    private string Root
    {
        get
        {
            // The configured permit folder sits inside the persistent Manpower volume.
            var parent = Directory.GetParent(reader.EvidenceRoot)?.FullName ?? reader.EvidenceRoot;
            var directory = Path.Combine(parent, "Inventory");
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    public async Task<string> SaveAsync(IFormFile upload, CancellationToken ct = default)
    {
        var extension = UploadTypes.Extension(upload.ContentType);
        var fileName = Guid.NewGuid().ToString("N") + extension;
        var path = Path.Combine(Root, fileName);
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await upload.CopyToAsync(output, ct);
            return fileName;
        }
        catch
        {
            try { File.Delete(path); } catch (IOException ex) { logger.LogWarning(ex, "Could not clean an incomplete inventory image."); }
            throw;
        }
    }

    public string Resolve(string fileName)
    {
        if (!SafeName.IsMatch(fileName)) throw new InvalidOperationException("Invalid inventory image reference.");
        return Path.Combine(Root, fileName);
    }

    public static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    public void Delete(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !SafeName.IsMatch(fileName)) return;
        try { File.Delete(Path.Combine(Root, fileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not delete inventory image {InventoryImage}.", fileName);
        }
    }
}
