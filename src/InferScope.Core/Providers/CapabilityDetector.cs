using System.Text.Json;
using System.Text.RegularExpressions;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Result of capability detection.</summary>
public readonly record struct DetectionResult(ModelCapability Capabilities, bool FromMetadata);

/// <summary>
/// Derives <see cref="ModelCapability"/> flags from heterogeneous vendor metadata
/// (OpenRouter, MartLLM, CheaperInference, Anthropic, Mistral, Gemini, ...) with name heuristics as fallback.
/// </summary>
public static partial class CapabilityDetector
{
    /// <summary>Capabilities that determine how a model is invoked.</summary>
    public const ModelCapability PrimaryKinds =
        ModelCapability.Chat | ModelCapability.TextCompletion | ModelCapability.ImageGeneration | ModelCapability.ImageEdit |
        ModelCapability.VideoGeneration | ModelCapability.TextToSpeech | ModelCapability.SpeechToText |
        ModelCapability.Embedding | ModelCapability.Rerank | ModelCapability.Moderation | ModelCapability.Realtime;

    public static DetectionResult Detect(JsonElement? metadata, string modelId)
    {
        var caps = ModelCapability.None;
        var sawUnmappedEndpoint = false;

        if (metadata is { ValueKind: JsonValueKind.Object } m)
        {
            caps |= FromTypeFields(m);
            caps |= FromEndpoints(m, ref sawUnmappedEndpoint);
            caps |= FromModalities(m);
            caps |= FromFlags(m);
            caps |= FromFeatures(m);
            caps |= FromSupportedParameters(m);
            caps |= FromCapabilitiesProperty(m);
        }

        var fromMetadata = caps != ModelCapability.None;
        var id = (modelId ?? string.Empty).ToLowerInvariant();

        if ((caps & PrimaryKinds) == ModelCapability.None)
        {
            caps |= PrimaryFromName(id);
        }

        caps |= fromMetadata ? TraitsFromNameWhenMetadataPresent(id) : TraitsFromName(id);

        if ((caps & PrimaryKinds) == ModelCapability.None && !sawUnmappedEndpoint)
        {
            // Unknown models are assumed to be chat models: by far the most common case.
            caps |= ModelCapability.Chat;
        }

        return new DetectionResult(caps, fromMetadata);
    }

    private static ModelCapability FromTypeFields(JsonElement m)
    {
        var caps = ModelCapability.None;
        foreach (var field in new[] { "model_type", "type", "task", "pipeline_tag", "category" })
        {
            if (m.GetString(field) is { } value)
            {
                caps |= MapTypeString(value);
            }
        }

        // OpenRouter-style "text+image->text"
        foreach (var modality in new[] { m.GetString("architecture", "modality"), m.GetString("modality") })
        {
            if (modality is not null && modality.Contains("->", StringComparison.Ordinal))
            {
                var parts = modality.Split("->", 2);
                caps |= MapInputs(parts[0].Split('+', ',', ' '));
                caps |= MapOutputs(parts[1].Split('+', ',', ' '));
            }
        }

        return caps;
    }

    internal static ModelCapability MapTypeString(string value)
    {
        var v = value.Trim().ToLowerInvariant().Replace('_', '-');
        return v switch
        {
            "chat" or "text" or "llm" or "language" or "instruct" or "chat-completion" or "text-generation" or "conversational" or "multimodal" => ModelCapability.Chat,
            "completion" or "completions" or "text-completion" => ModelCapability.TextCompletion,
            "code" => ModelCapability.Chat | ModelCapability.Code,
            "image" or "images" or "image-generation" or "text-to-image" or "image-gen" => ModelCapability.ImageGeneration,
            "image-edit" or "image-to-image" => ModelCapability.ImageEdit,
            "video" or "video-generation" or "text-to-video" or "image-to-video" => ModelCapability.VideoGeneration,
            "embedding" or "embeddings" or "feature-extraction" or "sentence-similarity" => ModelCapability.Embedding,
            "speech" or "tts" or "text-to-speech" or "audio-speech" or "text-to-audio" => ModelCapability.TextToSpeech,
            "transcription" or "transcriptions" or "stt" or "speech-to-text" or "asr" or "automatic-speech-recognition" or "audio-transcription" => ModelCapability.SpeechToText,
            "realtime" => ModelCapability.Realtime,
            "rerank" or "reranker" or "reranking" => ModelCapability.Rerank,
            "moderation" or "moderations" or "safety" => ModelCapability.Moderation,
            _ => ModelCapability.None,
        };
    }

    private static ModelCapability FromEndpoints(JsonElement m, ref bool sawUnmapped)
    {
        var endpoints = new List<string>();
        if (m.GetString("endpoint") is { } single)
        {
            endpoints.Add(single);
        }

        endpoints.AddRange(m.GetStrings("endpoints"));
        endpoints.AddRange(m.GetStrings("supported_endpoints"));
        endpoints.AddRange(m.GetStrings("supportedGenerationMethods"));

        var caps = ModelCapability.None;
        foreach (var endpoint in endpoints)
        {
            var mapped = MapEndpoint(endpoint);
            if (mapped == ModelCapability.None)
            {
                sawUnmapped = true;
            }

            caps |= mapped;
        }

        if (caps != ModelCapability.None)
        {
            sawUnmapped = false;
        }

        return caps;
    }

    internal static ModelCapability MapEndpoint(string endpoint)
    {
        var e = endpoint.Trim().ToLowerInvariant();
        if (e.Contains("chat/completions") || e.EndsWith("/messages") || e.EndsWith("/responses") || e is "generatecontent" or "streamgeneratecontent")
        {
            return ModelCapability.Chat;
        }

        if (e.Contains("images/generations"))
        {
            return ModelCapability.ImageGeneration;
        }

        if (e.Contains("images/edits") || e.Contains("images/variations"))
        {
            return ModelCapability.ImageEdit;
        }

        if (e.Contains("video"))
        {
            return ModelCapability.VideoGeneration;
        }

        if (e.Contains("audio/speech"))
        {
            return ModelCapability.TextToSpeech;
        }

        if (e.Contains("audio/transcriptions") || e.Contains("audio/translations"))
        {
            return ModelCapability.SpeechToText;
        }

        if (e.Contains("embeddings") || e is "embedcontent" or "batchembedcontents")
        {
            return ModelCapability.Embedding;
        }

        if (e.Contains("rerank"))
        {
            return ModelCapability.Rerank;
        }

        if (e.Contains("moderations"))
        {
            return ModelCapability.Moderation;
        }

        if (e.Contains("realtime") || e is "bidigeneratecontent")
        {
            return ModelCapability.Realtime;
        }

        if (e.EndsWith("/completions") || e is "completions")
        {
            return ModelCapability.TextCompletion;
        }

        return ModelCapability.None;
    }

    private static ModelCapability FromModalities(JsonElement m)
    {
        var inputs = m.GetStrings("input_modalities").Concat(m.GetStrings("architecture", "input_modalities")).ToList();
        var outputs = m.GetStrings("output_modalities").Concat(m.GetStrings("architecture", "output_modalities")).ToList();
        return MapInputs(inputs) | MapOutputs(outputs);
    }

    private static ModelCapability MapInputs(IEnumerable<string> inputs)
    {
        var caps = ModelCapability.None;
        foreach (var raw in inputs)
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "image": case "images": caps |= ModelCapability.Vision; break;
                case "audio": caps |= ModelCapability.AudioInput; break;
                case "file": case "pdf": case "document": caps |= ModelCapability.FileInput; break;
                case "video": caps |= ModelCapability.VideoInput; break;
            }
        }

        return caps;
    }

    private static ModelCapability MapOutputs(IEnumerable<string> outputs)
    {
        var caps = ModelCapability.None;
        foreach (var raw in outputs)
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "text": caps |= ModelCapability.Chat; break;
                case "image": case "images": caps |= ModelCapability.ImageGeneration; break;
                case "audio": caps |= ModelCapability.AudioOutput; break;
                case "video": caps |= ModelCapability.VideoGeneration; break;
                case "speech": caps |= ModelCapability.TextToSpeech; break;
                case "transcription": caps |= ModelCapability.SpeechToText; break;
                case "rerank": caps |= ModelCapability.Rerank; break;
                case "embedding": case "embeddings": case "vector": caps |= ModelCapability.Embedding; break;
            }
        }

        return caps;
    }

    private static ModelCapability FromFlags(JsonElement m)
    {
        var caps = ModelCapability.None;
        (string Field, ModelCapability Cap)[] flags =
        [
            ("supports_vision", ModelCapability.Vision),
            ("supports_reasoning", ModelCapability.Reasoning),
            ("supports_tools", ModelCapability.ToolCalling),
            ("supports_function_calling", ModelCapability.ToolCalling),
            ("function_calling", ModelCapability.ToolCalling),
            ("supports_image_edit", ModelCapability.ImageEdit),
            ("supports_video", ModelCapability.VideoInput),
            ("supports_audio", ModelCapability.AudioInput),
            ("supports_web_search", ModelCapability.WebSearch),
            ("supports_structured_output", ModelCapability.StructuredOutput),
            ("supports_structured_outputs", ModelCapability.StructuredOutput),
            ("supports_json_mode", ModelCapability.StructuredOutput),
            ("supports_pdf", ModelCapability.FileInput),
            ("vision", ModelCapability.Vision),
            ("reasoning", ModelCapability.Reasoning),
        ];

        foreach (var (field, cap) in flags)
        {
            if (m.GetBool(field) == true)
            {
                caps |= cap;
            }
        }

        return caps;
    }

    private static ModelCapability FromFeatures(JsonElement m)
    {
        var caps = ModelCapability.None;
        foreach (var feature in m.GetStrings("features").Concat(m.GetStrings("tags")))
        {
            caps |= MapToken(feature);
        }

        return caps;
    }

    private static ModelCapability FromSupportedParameters(JsonElement m)
    {
        var caps = ModelCapability.None;
        foreach (var p in m.GetStrings("supported_parameters"))
        {
            switch (p.ToLowerInvariant())
            {
                case "tools":
                case "tool_choice":
                case "functions":
                    caps |= ModelCapability.ToolCalling;
                    break;
                case "reasoning":
                case "reasoning_effort":
                case "include_reasoning":
                case "thinking":
                    caps |= ModelCapability.Reasoning;
                    break;
                case "response_format":
                case "structured_outputs":
                case "json_schema":
                    caps |= ModelCapability.StructuredOutput;
                    break;
                case "web_search_options":
                    caps |= ModelCapability.WebSearch;
                    break;
            }
        }

        return caps;
    }

    private static ModelCapability FromCapabilitiesProperty(JsonElement m)
    {
        if (!m.TryGetProperty("capabilities", out var c))
        {
            return ModelCapability.None;
        }

        var caps = ModelCapability.None;
        switch (c.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in c.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        caps |= MapToken(item.GetString()!);
                    }
                }

                break;
            case JsonValueKind.Object:
                foreach (var prop in c.EnumerateObject())
                {
                    var supported = prop.Value.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.Object => prop.Value.GetBool("supported") == true,
                        _ => false,
                    };
                    if (supported)
                    {
                        caps |= MapToken(prop.Name);
                    }
                }

                break;
        }

        return caps;
    }

    /// <summary>Maps a free-form capability/feature token (e.g. "tool-use", "image_input", "completion_chat").</summary>
    internal static ModelCapability MapToken(string token)
    {
        var t = token.Trim().ToLowerInvariant().Replace('_', '-');
        return t switch
        {
            "chat" or "completion-chat" or "chat-completion" or "text" => ModelCapability.Chat,
            "completion-fim" or "fim" or "code" or "coding" => ModelCapability.Code,
            "image-input" or "vision" or "image" or "images" or "ocr" => ModelCapability.Vision,
            "reasoning" or "thinking" or "extended-thinking" or "effort" => ModelCapability.Reasoning,
            "tool-use" or "tools" or "function-calling" or "tool-calling" or "functions" => ModelCapability.ToolCalling,
            "structured-output" or "structured-outputs" or "json-mode" or "json" => ModelCapability.StructuredOutput,
            "web-search" or "search" or "grounding" or "web-fetch" => ModelCapability.WebSearch,
            "video-input" => ModelCapability.VideoInput,
            "audio-input" or "audio" => ModelCapability.AudioInput,
            "file-input" or "pdf-input" or "pdf" or "document" or "documents" or "files" => ModelCapability.FileInput,
            "image-edit" => ModelCapability.ImageEdit,
            "image-generation" or "image-output" => ModelCapability.ImageGeneration,
            "audio-output" => ModelCapability.AudioOutput,
            "realtime" or "websockets" => ModelCapability.Realtime,
            "embedding" or "embeddings" => ModelCapability.Embedding,
            "moderation" or "classification" => ModelCapability.Moderation,
            "rerank" => ModelCapability.Rerank,
            _ => ModelCapability.None,
        };
    }

    internal static ModelCapability PrimaryFromName(string id)
    {
        if (SttRegex().IsMatch(id))
        {
            return ModelCapability.SpeechToText | ModelCapability.AudioInput;
        }

        if (TtsRegex().IsMatch(id))
        {
            return ModelCapability.TextToSpeech | ModelCapability.AudioOutput;
        }

        if (id.Contains("embed"))
        {
            return ModelCapability.Embedding;
        }

        if (id.Contains("rerank"))
        {
            return ModelCapability.Rerank;
        }

        if (id.Contains("moderation"))
        {
            return ModelCapability.Moderation;
        }

        if (id.Contains("realtime"))
        {
            return ModelCapability.Realtime;
        }

        if (ImageRegex().IsMatch(id))
        {
            return ModelCapability.ImageGeneration;
        }

        if (VideoRegex().IsMatch(id))
        {
            return ModelCapability.VideoGeneration;
        }

        if (id.EndsWith("-instruct", StringComparison.Ordinal) && id.StartsWith("gpt-3.5", StringComparison.Ordinal) || id is "babbage-002" or "davinci-002")
        {
            return ModelCapability.TextCompletion;
        }

        return ModelCapability.None;
    }

    internal static ModelCapability TraitsFromName(string id)
    {
        var caps = TraitsFromNameWhenMetadataPresent(id);

        if (ReasoningRegex().IsMatch(id))
        {
            caps |= ModelCapability.Reasoning;
        }

        if (VisionRegex().IsMatch(id))
        {
            caps |= ModelCapability.Vision;
        }

        if (id.Contains("search") || id.Contains("sonar") || id.Contains("online"))
        {
            caps |= ModelCapability.WebSearch;
        }

        if (id.Contains("audio"))
        {
            caps |= ModelCapability.AudioInput | ModelCapability.AudioOutput;
        }

        return caps;
    }

    internal static ModelCapability TraitsFromNameWhenMetadataPresent(string id) =>
        CodeRegex().IsMatch(id) ? ModelCapability.Code : ModelCapability.None;

    [GeneratedRegex(@"whisper|transcri|(^|[-_/])stt([-_/]|$)|speech-to-text|(^|[-_/])asr([-_/]|$)|scribe|wizper|parakeet")]
    private static partial Regex SttRegex();

    [GeneratedRegex(@"(^|[-_/])tts|text-to-speech|(^|[-_/])speech([-_/]|$)|eleven|kokoro|orpheus|sonic-")]
    private static partial Regex TtsRegex();

    [GeneratedRegex(@"dall-?e|gpt-image|imagen|(^|[-_/])flux|stable-diffusion|sdxl|(^|[-_/])sd3|midjourney|recraft|ideogram|seedream|hidream|image-gen|-image-\d|playground-v")]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"(^|[-_/])sora|(^|[-_/])veo|kling|hailuo|(^|[-_/])wan-?2|seedance|-video|video-")]
    private static partial Regex VideoRegex();

    [GeneratedRegex(@"(^|[-_/])o[1-9]([-_]|$)|reason|thinking|(^|[-_/])r1([-_]|$)|-r1|qwq|magistral|gpt-5|claude-(opus|sonnet)-[4-9]|claude-(fable|mythos|haiku-5)|grok-[3-9]|gemini-[2-9]\.?[5-9]?-?pro|deepseek-v[3-9]")]
    private static partial Regex ReasoningRegex();

    [GeneratedRegex(@"vision|(^|[-_/])vl([-_/]|$)|-vl-|pixtral|llava|gpt-4o|gpt-4\.1|gpt-5|gemini|claude|llama-?4|qwen[\d.]*-?vl|grok-[2-9]-?vision|molmo|internvl")]
    private static partial Regex VisionRegex();

    [GeneratedRegex(@"code|coder|codestral|devstral|starcoder|codex")]
    private static partial Regex CodeRegex();
}
