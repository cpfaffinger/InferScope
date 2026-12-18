using System.Text.Json;
using InferScope.Core.Persistence;

namespace InferScope.Core.Models;

/// <summary>A prompt plus all parameters needed to run it against any kind of model.</summary>
public sealed class PromptDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "Untitled prompt";

    public string? SystemPrompt { get; set; }

    /// <summary>User prompt; doubles as TTS input, image prompt, embedding input, rerank query.</summary>
    public string UserPrompt { get; set; } = string.Empty;

    public double? Temperature { get; set; }

    public double? TopP { get; set; }

    public int? MaxTokens { get; set; }

    /// <summary>Reasoning effort (low/medium/high/...); mapped to <c>reasoning_effort</c> or <c>output_config.effort</c>.</summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>Forces a specific execution kind; null resolves it from the model's capabilities.</summary>
    public ExecutionKind? KindOverride { get; set; }

    /// <summary>Optional image attached to chat requests (vision).</summary>
    public string? ImagePath { get; set; }

    /// <summary>Audio file used for speech-to-text.</summary>
    public string? AudioPath { get; set; }

    /// <summary>TTS voice (default "alloy").</summary>
    public string? Voice { get; set; }

    /// <summary>TTS output format (default "mp3").</summary>
    public string? AudioFormat { get; set; }

    /// <summary>Image size for generation, e.g. 1024x1024.</summary>
    public string? ImageSize { get; set; }

    /// <summary>Requested video length in seconds (video generation).</summary>
    public int? VideoDurationSeconds { get; set; }

    /// <summary>Video resolution, e.g. 720p or 1080p.</summary>
    public string? VideoResolution { get; set; }

    /// <summary>Video aspect ratio, e.g. 16:9 or 9:16.</summary>
    public string? VideoAspectRatio { get; set; }

    /// <summary>Ask the model to generate a soundtrack; null leaves the vendor default.</summary>
    public bool? VideoGenerateAudio { get; set; }

    /// <summary>Upper cost bound sent as <c>max_cost</c> (honoured by MartLLM).</summary>
    public decimal? VideoMaxCostUsd { get; set; }

    /// <summary>How long to wait for a video job before giving up (default 900 s).</summary>
    public int? VideoTimeoutSeconds { get; set; }

    /// <summary>Documents for rerank requests, one per line.</summary>
    public string? RerankDocuments { get; set; }

    /// <summary>Raw JSON object deep-merged into every request body (advanced).</summary>
    public string? ExtraBodyJson { get; set; }

    public PromptDefinition Clone() =>
        JsonSerializer.Deserialize<PromptDefinition>(JsonSerializer.Serialize(this, JsonDefaults.Options), JsonDefaults.Options)!;

    public override string ToString() => Name;
}
