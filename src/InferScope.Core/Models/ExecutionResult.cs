using System.Text.Json.Serialization;
using InferScope.Core.Testing;

namespace InferScope.Core.Models;

/// <summary>A captured HTTP request/response pair (secrets redacted).</summary>
public sealed class HttpExchange
{
    public string Method { get; set; } = "GET";

    public string Url { get; set; } = string.Empty;

    public Dictionary<string, string> RequestHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? RequestContentType { get; set; }

    public string? RequestBody { get; set; }

    public int? StatusCode { get; set; }

    public string? ReasonPhrase { get; set; }

    public Dictionary<string, string> ResponseHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? ResponseContentType { get; set; }

    public string? ResponseBody { get; set; }

    public long ResponseBytes { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Milliseconds until the response headers arrived.</summary>
    public double? HeadersMs { get; set; }

    /// <summary>Milliseconds until the response body was fully read.</summary>
    public double DurationMs { get; set; }

    public string? Error { get; set; }

    [JsonIgnore]
    public bool IsSuccess => StatusCode is >= 200 and < 300 && Error is null;

    public override string ToString() => $"{Method} {Url} -> {StatusCode?.ToString() ?? Error}";
}

/// <summary>Binary media produced by a model (image or audio).</summary>
public sealed class MediaArtifact
{
    public string MimeType { get; set; } = "application/octet-stream";

    /// <summary>Base64 payload; null when only a URL is known.</summary>
    public string? Base64Data { get; set; }

    public string? Url { get; set; }

    /// <summary>Pixel width, when the vendor reports it.</summary>
    public int? Width { get; set; }

    /// <summary>Pixel height, when the vendor reports it.</summary>
    public int? Height { get; set; }

    /// <summary>Playback length in seconds (video/audio), when the vendor reports it.</summary>
    public double? DurationSeconds { get; set; }

    public byte[]? GetBytes() => Base64Data is null ? null : Convert.FromBase64String(Base64Data);

    [JsonIgnore]
    public int ByteLength => Base64Data is null ? 0 : (Base64Data.Length * 3 / 4) - Base64Data.TakeLast(2).Count(c => c == '=');

    [JsonIgnore]
    public string FileExtension => MimeType.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        "audio/mpeg" or "audio/mp3" => ".mp3",
        "audio/wav" or "audio/x-wav" or "audio/wave" => ".wav",
        "audio/ogg" or "audio/opus" => ".ogg",
        "audio/flac" => ".flac",
        "audio/aac" => ".aac",
        "audio/pcm" or "audio/l16" => ".pcm",
        "video/mp4" => ".mp4",
        "video/webm" => ".webm",
        "video/quicktime" => ".mov",
        _ => ".bin",
    };

    public static MediaArtifact FromBytes(byte[] bytes, string mimeType) => new() { MimeType = mimeType, Base64Data = Convert.ToBase64String(bytes) };
}

/// <summary>Token usage reported by the vendor.</summary>
public sealed class TokenUsage
{
    public int? InputTokens { get; set; }

    public int? OutputTokens { get; set; }

    public int? ReasoningTokens { get; set; }

    public int? CachedInputTokens { get; set; }

    public int? TotalTokens { get; set; }
}

/// <summary>A ranked document from a rerank call.</summary>
public sealed record RerankItem(int Index, double Score, string? Document);

/// <summary>Outcome of running one prompt against one model.</summary>
public sealed class ExecutionResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string ProfileId { get; set; } = string.Empty;

    public string ProfileName { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public string? ModelDisplayName { get; set; }

    public ExecutionKind Kind { get; set; }

    public ResultStatus Status { get; set; } = ResultStatus.Pending;

    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>Total wall-clock latency in milliseconds.</summary>
    public double? LatencyMs { get; set; }

    /// <summary>Time until the response headers arrived (approximates time-to-first-byte).</summary>
    public double? HeadersLatencyMs { get; set; }

    public string? Text { get; set; }

    public string? ReasoningText { get; set; }

    public List<MediaArtifact> Images { get; set; } = [];

    public MediaArtifact? Audio { get; set; }

    public MediaArtifact? Video { get; set; }

    /// <summary>Vendor job id for asynchronous executions (video generation).</summary>
    public string? JobId { get; set; }

    /// <summary>Last vendor job status (queued, running, completed, ...), normalised to lower case.</summary>
    public string? JobStatus { get; set; }

    /// <summary>Job progress 0..1, when the vendor reports it.</summary>
    public double? JobProgress { get; set; }

    /// <summary>Vendor's estimate of the job duration in seconds, when reported.</summary>
    public int? JobExpectedSeconds { get; set; }

    /// <summary>Called by adapters while an asynchronous job advances, so a UI can refresh.</summary>
    [JsonIgnore]
    public Action? JobUpdated { get; set; }

    public int? EmbeddingDimensions { get; set; }

    public float[]? EmbeddingPreview { get; set; }

    public double? EmbeddingNorm { get; set; }

    public List<RerankItem>? RerankResults { get; set; }

    public TokenUsage Usage { get; set; } = new();

    /// <summary>Cost reported by the vendor (e.g. OpenRouter's usage.cost).</summary>
    public decimal? ReportedCostUsd { get; set; }

    /// <summary>Best known cost: reported, else estimated from catalog prices.</summary>
    public decimal? CostUsd { get; set; }

    public string? FinishReason { get; set; }

    public string? Error { get; set; }

    public List<HttpExchange> Exchanges { get; set; } = [];

    public List<AssertionResult> Assertions { get; set; } = [];

    [JsonIgnore]
    public string ModelKey => ModelReference.MakeKey(ProfileId, ModelId);

    [JsonIgnore]
    public string ModelName => string.IsNullOrWhiteSpace(ModelDisplayName) ? ModelId : ModelDisplayName!;

    [JsonIgnore]
    public bool IsFinished => Status is ResultStatus.Succeeded or ResultStatus.Failed or ResultStatus.Cancelled;

    [JsonIgnore]
    public int OutputLength => Text?.Length ?? 0;

    [JsonIgnore]
    public double? TokensPerSecond =>
        Usage.OutputTokens is > 0 && LatencyMs is > 0 ? Usage.OutputTokens.Value / (LatencyMs.Value / 1000d) : null;

    [JsonIgnore]
    public int AssertionsPassed => Assertions.Count(a => a.Passed);

    [JsonIgnore]
    public bool AllAssertionsPassed => Assertions.All(a => a.Passed);

    [JsonIgnore]
    public HttpExchange? LastExchange => Exchanges.Count == 0 ? null : Exchanges[^1];
}

/// <summary>A prompt fanned out over several models.</summary>
public sealed class RunSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;

    public double? DurationMs { get; set; }

    public PromptDefinition Prompt { get; set; } = new();

    public List<AssertionDefinition> Expectations { get; set; } = [];

    public List<ExecutionResult> Results { get; set; } = [];

    public override string ToString() => Name;
}
