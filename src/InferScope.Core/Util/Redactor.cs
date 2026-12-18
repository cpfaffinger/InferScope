using System.Text.RegularExpressions;

namespace InferScope.Core.Util;

/// <summary>Masks secrets in headers and URLs before they are captured or displayed.</summary>
public static partial class Redactor
{
    private static readonly HashSet<string> SensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization",
        "proxy-authorization",
        "x-api-key",
        "api-key",
        "x-goog-api-key",
        "cookie",
        "set-cookie",
        "x-auth-token",
        "openai-organization",
    };

    public static bool IsSensitiveHeader(string name) =>
        SensitiveHeaders.Contains(name) ||
        name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("-token", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("api-key", StringComparison.OrdinalIgnoreCase);

    /// <summary>Masks a secret, keeping an auth scheme and a short prefix/suffix for recognisability.</summary>
    public static string MaskSecret(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var scheme = string.Empty;
        var secret = value;
        var space = value.IndexOf(' ');
        if (space > 0 && space < 16)
        {
            scheme = value[..(space + 1)];
            secret = value[(space + 1)..];
        }

        if (secret.Length <= 12)
        {
            return scheme + new string('•', 4);
        }

        return $"{scheme}{secret[..4]}…{secret[^4..]}";
    }

    public static Dictionary<string, string> RedactHeaders(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            result[name] = IsSensitiveHeader(name) ? MaskSecret(value) : value;
        }

        return result;
    }

    /// <summary>Masks api keys passed as query parameters (key=, api_key=, apikey=, token=).</summary>
    public static string RedactUrl(string url) =>
        QueryKeyRegex().Replace(url, m => $"{m.Groups[1].Value}={MaskSecret(m.Groups[2].Value)}");

    [GeneratedRegex(@"(?<=[?&])(key|api_key|apikey|api-key|token|access_token)=([^&#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex QueryKeyRegex();
}
