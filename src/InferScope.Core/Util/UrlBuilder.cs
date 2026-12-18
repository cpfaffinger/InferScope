namespace InferScope.Core.Util;

/// <summary>Combines base URLs and relative paths without double or missing slashes.</summary>
public static class UrlBuilder
{
    public static string Combine(string baseUrl, string path)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ArgumentException("Base URL is empty.", nameof(baseUrl));
        }

        var b = baseUrl.Trim().TrimEnd('/');
        var p = (path ?? string.Empty).Trim().TrimStart('/');
        return p.Length == 0 ? b : $"{b}/{p}";
    }

    public static bool IsValidHttpUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        !string.IsNullOrEmpty(uri.Host);
}
