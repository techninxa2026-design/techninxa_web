namespace Techninxa.Services;

public sealed class ManagedUploads(IWebHostEnvironment environment, ILogger<ManagedUploads> logger)
{
    public const long MaxImageBytes = 5 * 1024 * 1024;
    public const long MaxVideoBytes = 50 * 1024 * 1024;
    public const long MaxProjectRequestBytes = 100 * 1024 * 1024;

    public static string? ImageError(IFormFile image)
    {
        if (image.Length > MaxImageBytes)
            return "Images must be 5 MB or smaller.";

        using var stream = image.OpenReadStream();
        Span<byte> header = stackalloc byte[12];
        var length = stream.ReadAtLeast(header, header.Length, false);
        ReadOnlySpan<byte> content = header[..length];
        var valid = image.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" => content.StartsWith<byte>([0xff, 0xd8, 0xff]),
            "image/png" => content.StartsWith<byte>([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
            "image/webp" => length == 12 && content.StartsWith("RIFF"u8) && content[8..].SequenceEqual("WEBP"u8),
            _ => false
        };
        return valid ? null : "Choose a valid JPG, PNG or WEBP image.";
    }

    public async Task<string> SaveAsync(IFormFile file, string folder)
    {
        var path = $"/uploads/{folder}/{Guid.NewGuid():N}{UploadTypes.Extension(file.ContentType)}";
        var physicalPath = PhysicalPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(physicalPath)!);
        try
        {
            await using var stream = new FileStream(physicalPath, FileMode.CreateNew);
            await file.CopyToAsync(stream);
        }
        catch (IOException)
        {
            DeleteFile(path);
            throw;
        }
        return path;
    }

    public void DeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            File.Delete(PhysicalPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not remove upload {Path}", path);
        }
    }

    public void DeleteProjectFolder(int projectId)
    {
        try
        {
            var folder = PhysicalPath($"/uploads/projects/{projectId}");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not remove uploads for project {ProjectId}", projectId);
        }
    }

    private string PhysicalPath(string path) => Path.Combine(environment.WebRootPath, path.TrimStart('/'));
}
