using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Helpers shared by the adapters.</summary>
internal static class ProviderSupport
{
    public static HttpRequestMessage JsonRequest(HttpMethod method, string url, JsonObject body, out string bodyForLog)
    {
        var json = body.ToJsonString();
        bodyForLog = JsonTools.Elide(json);
        return new HttpRequestMessage(method, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    public static void ApplyCustomHeaders(HttpRequestMessage request, VendorProfile profile)
    {
        foreach (var (name, value) in profile.Headers)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!request.Headers.TryAddWithoutValidation(name, value) && request.Content is not null)
            {
                request.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }
    }

    public static void ApplyExtraBody(JsonObject body, PromptDefinition prompt)
    {
        var extra = JsonTools.ParseObjectOrNull(prompt.ExtraBodyJson);
        if (extra is not null)
        {
            JsonTools.DeepMerge(body, extra);
        }
    }

    /// <summary>Extracts a human readable error message from a vendor error payload.</summary>
    public static string ExtractError(CapturedResponse response)
    {
        var status = response.Exchange.StatusCode;
        var text = response.BodyText;
        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                message = root.GetString("error", "message") ?? root.GetString("message") ?? root.GetString("detail") ??
                          root.GetString("error") ?? root.GetString("detail", "message");
                if (message is null && root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.Array)
                {
                    message = string.Join("; ", detail.EnumerateArray().Select(d => d.GetString("msg") ?? d.GetRawText()));
                }
            }
        }
        catch (JsonException)
        {
            message = text.Length > 300 ? text[..300] + "…" : text;
        }

        return $"HTTP {status} {response.Exchange.ReasonPhrase}: {(string.IsNullOrWhiteSpace(message) ? "(no error message)" : message)}".Trim();
    }

    public static string GuessImageMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream",
    };

    public static string GuessAudioMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" or ".oga" => "audio/ogg",
        ".flac" => "audio/flac",
        ".m4a" => "audio/mp4",
        ".webm" => "audio/webm",
        ".aac" => "audio/aac",
        _ => "application/octet-stream",
    };

    public static string AudioMimeForFormat(string? format) => (format ?? "mp3").ToLowerInvariant() switch
    {
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "opus" => "audio/ogg",
        "ogg" => "audio/ogg",
        "flac" => "audio/flac",
        "aac" => "audio/aac",
        "pcm" => "audio/pcm",
        _ => "application/octet-stream",
    };

    /// <summary>Splits a data URI into mime type and base64 payload.</summary>
    public static MediaArtifact? FromDataUriOrUrl(string? value, string fallbackMime)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = value.IndexOf(',');
            if (comma < 0)
            {
                return null;
            }

            var header = value[5..comma];
            var mime = header.Split(';')[0];
            return new MediaArtifact { MimeType = string.IsNullOrEmpty(mime) ? fallbackMime : mime, Base64Data = value[(comma + 1)..] };
        }

        return new MediaArtifact { MimeType = fallbackMime, Url = value };
    }

    public static async Task DownloadMediaAsync(HttpClient http, MediaArtifact artifact, ICollection<HttpExchange> sink, CancellationToken ct)
    {
        if (artifact.Base64Data is not null || artifact.Url is null || !UrlBuilder.IsValidHttpUrl(artifact.Url))
        {
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, artifact.Url);
        var response = await HttpCapture.SendAsync(http, request, null, sink, ct).ConfigureAwait(false);
        if (response.IsSuccess)
        {
            artifact.Base64Data = Convert.ToBase64String(response.Body);
            if (response.MediaType is { } mt && !mt.Contains("octet", StringComparison.OrdinalIgnoreCase))
            {
                artifact.MimeType = mt;
            }
        }
    }

    public static void SetBearer(HttpRequestMessage request, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }
    }

    public static JsonSerializerOptions Options => JsonDefaults.Options;
}
