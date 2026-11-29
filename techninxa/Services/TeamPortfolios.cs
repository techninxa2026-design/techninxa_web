namespace Techninxa.Services;

public static class TeamPortfolios
{
    public static readonly IReadOnlyDictionary<string, string> LocalViews = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["/ashik"] = "Ashik",
        ["/mehadi"] = "Mehadi",
        ["/amrin"] = "Amrin",
        ["/labib"] = "Labib",
        ["/anik"] = "Anik",
        ["/billal"] = "Billal",
        ["/murad"] = "Murad",
        ["/nazmul"] = "Nazmul"
    };

    public static bool TryNormalize(string? link, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(link))
            return true;

        link = link.Trim();
        var localPath = link.TrimEnd('/');
        if (LocalViews.ContainsKey(localPath))
        {
            normalized = localPath.ToLowerInvariant();
            return true;
        }

        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            return false;

        if (uri.Host is "cytechbd.com" or "www.cytechbd.com")
        {
            localPath = uri.AbsolutePath.TrimEnd('/');
            if (uri.Query.Length != 0 || uri.Fragment.Length != 0 || !LocalViews.ContainsKey(localPath))
                return false;
            normalized = localPath.ToLowerInvariant();
        }
        else
        {
            normalized = link;
        }
        return true;
    }
}
