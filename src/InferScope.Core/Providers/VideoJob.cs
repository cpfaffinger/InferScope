using System.Text.Json;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Normalised state of an asynchronous video job.</summary>
public enum VideoJobState
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
    Expired,
}

/// <summary>One produced video file: a URL to download or inline base64.</summary>
public sealed record VideoOutput(string? Url, string? Base64, string? ContentType, int? Width, int? Height, double? DurationSeconds);

/// <summary>
/// Parses the job objects of the asynchronous video APIs vendors expose. Understands the OpenRouter dialect
/// (<c>polling_url</c>, <c>unsigned_urls</c>, <c>usage.cost</c>), the MartLLM dialect (<c>poll_url</c>, <c>results[].url</c>,
/// <c>usage.cost_usd</c>, progress 0..1) and the Sora-style dialect many gateways copy (<c>progress</c> 0..100,
/// content served from <c>/videos/{id}/content</c>).
/// </summary>
public sealed class VideoJob
{
    public string? Id { get; private init; }

    /// <summary>The raw status string, lower case.</summary>
    public string? Status { get; private init; }

    public VideoJobState State { get; private init; }

    /// <summary>Progress 0..1, when reported.</summary>
    public double? Progress { get; private init; }

    public string? PollUrl { get; private init; }

    public string? CancelUrl { get; private init; }

    public IReadOnlyList<VideoOutput> Outputs { get; private init; } = [];

    /// <summary>Final cost reported by the vendor.</summary>
    public decimal? CostUsd { get; private init; }

    public string? Error { get; private init; }

    /// <summary>Vendor's estimate of the job duration in seconds (MartLLM <c>expected_seconds</c>).</summary>
    public int? ExpectedSeconds { get; private init; }

    public bool IsTerminal => State is VideoJobState.Completed or VideoJobState.Failed or VideoJobState.Cancelled or VideoJobState.Expired;

    public static VideoJob Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ProviderException("The video job response is not a JSON object.");
        }

        // Some gateways wrap the job: {"data": {...job...}}.
        if (root.GetString("id") is null && root.GetString("status") is null &&
            root.TryGetProperty("data", out var inner) && inner.ValueKind == JsonValueKind.Object)
        {
            root = inner;
        }

        var outputs = ParseOutputs(root);
        var status = (root.GetString("status") ?? root.GetString("state"))?.Trim().ToLowerInvariant();
        var state = MapState(status, outputs.Count > 0);
        return new VideoJob
        {
            Id = root.GetString("id") ?? root.GetString("job_id") ?? root.GetString("request_id"),
            Status = status,
            State = state,
            Progress = ParseProgress(root),
            PollUrl = root.GetString("polling_url") ?? root.GetString("poll_url") ?? root.GetString("status_url"),
            CancelUrl = root.GetString("cancel_url"),
            Outputs = outputs,
            CostUsd = root.GetDecimal("usage", "cost") ?? root.GetDecimal("usage", "cost_usd") ?? root.GetDecimal("cost_usd") ?? root.GetDecimal("cost"),
            ExpectedSeconds = root.GetInt("expected_seconds"),
            Error = state is VideoJobState.Failed or VideoJobState.Cancelled or VideoJobState.Expired ? ParseError(root) : null,
        };
    }

    internal static VideoJobState MapState(string? status, bool hasOutputs) => status switch
    {
        "completed" or "complete" or "succeeded" or "success" or "successful" or "done" or "finished" or "ready" => VideoJobState.Completed,
        "failed" or "failure" or "error" or "errored" => VideoJobState.Failed,
        "cancelled" or "canceled" => VideoJobState.Cancelled,
        "expired" => VideoJobState.Expired,
        "queued" or "pending" or "submitted" or "created" or "waiting" => VideoJobState.Queued,
        null or "" => hasOutputs ? VideoJobState.Completed : VideoJobState.Queued,
        _ => VideoJobState.Running, // in_progress, running, processing, generating, starting, ...
    };

    private static double? ParseProgress(JsonElement root)
    {
        if (root.GetDecimal("progress") is not { } raw || raw < 0)
        {
            return null;
        }

        // MartLLM reports 0..1, Sora-style APIs 0..100.
        var value = raw > 1 ? (double)raw / 100d : (double)raw;
        return Math.Clamp(value, 0d, 1d);
    }

    private static string? ParseError(JsonElement root)
    {
        if (root.TryGetProperty("error", out var error))
        {
            if (error.ValueKind == JsonValueKind.String)
            {
                return error.GetString();
            }

            if (error.ValueKind == JsonValueKind.Object)
            {
                return error.GetString("message") ?? error.GetString("code") ?? error.GetRawText();
            }
        }

        return root.GetString("failure_reason") ?? root.GetString("message");
    }

    private static List<VideoOutput> ParseOutputs(JsonElement root)
    {
        var outputs = new List<VideoOutput>();

        // MartLLM: results[{url, content_type, width, height, duration_seconds}]
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in results.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.GetString("url") is { } url)
                {
                    outputs.Add(new VideoOutput(url, null, item.GetString("content_type"), item.GetInt("width"), item.GetInt("height"), (double?)item.GetDecimal("duration_seconds")));
                }
            }
        }

        // OpenRouter: unsigned_urls (need the key, same origin) and urls (pre-signed).
        var unsigned = root.GetStrings("unsigned_urls").ToList();
        foreach (var url in unsigned.Count > 0 ? unsigned : root.GetStrings("urls").ToList())
        {
            outputs.Add(new VideoOutput(url, null, null, null, null, null));
        }

        // Generic: data[{url | b64_json}]
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var url = item.GetString("url");
                var b64 = item.GetString("b64_json") ?? item.GetString("b64");
                if (url is not null || b64 is not null)
                {
                    outputs.Add(new VideoOutput(url, b64, item.GetString("content_type") ?? item.GetString("mime_type"), null, null, null));
                }
            }
        }

        // Generic: video_url, video{url}, output (string | [string] | {url})
        if (root.GetString("video_url") is { } videoUrl)
        {
            outputs.Add(new VideoOutput(videoUrl, null, null, null, null, null));
        }

        if (root.GetString("video", "url") is { } nestedUrl)
        {
            outputs.Add(new VideoOutput(nestedUrl, null, null, null, null, null));
        }

        if (root.TryGetProperty("output", out var output))
        {
            if (output.ValueKind == JsonValueKind.String && UrlBuilder.IsValidHttpUrl(output.GetString()))
            {
                outputs.Add(new VideoOutput(output.GetString(), null, null, null, null, null));
            }
            else if (output.ValueKind == JsonValueKind.Object && output.GetString("url") is { } outputUrl)
            {
                outputs.Add(new VideoOutput(outputUrl, null, null, null, null, null));
            }
            else if (output.ValueKind == JsonValueKind.Array)
            {
                outputs.AddRange(root.GetStrings("output").Where(UrlBuilder.IsValidHttpUrl).Select(u => new VideoOutput(u, null, null, null, null, null)));
            }
        }

        return outputs;
    }
}
