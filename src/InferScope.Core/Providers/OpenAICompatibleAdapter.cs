using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Adapter for the OpenAI REST dialect spoken by most vendors.</summary>
public sealed partial class OpenAICompatibleAdapter : IProviderAdapter
{
    private static readonly HashSet<ExecutionKind> Kinds =
    [
        ExecutionKind.Chat, ExecutionKind.TextCompletion, ExecutionKind.ImageGeneration, ExecutionKind.TextToSpeech,
        ExecutionKind.SpeechToText, ExecutionKind.Embedding, ExecutionKind.Rerank, ExecutionKind.Moderation,
        ExecutionKind.VideoGeneration,
    ];

    private readonly HttpClient http;
    private readonly SecretResolver secrets;

    public OpenAICompatibleAdapter(HttpClient http, SecretResolver secrets)
    {
        this.http = http;
        this.secrets = secrets;
    }

    public ApiStyle Style => ApiStyle.OpenAICompatible;

    public IReadOnlySet<ExecutionKind> SupportedKinds => Kinds;

    public async Task<ModelListResult> ListModelsAsync(VendorProfile profile, CancellationToken cancellationToken)
    {
        var result = new ModelListResult();
        try
        {
            using var request = CreateRequest(HttpMethod.Get, profile, string.IsNullOrWhiteSpace(profile.ModelsPath) ? "models" : profile.ModelsPath.Trim());
            var response = await HttpCapture.SendAsync(http, request, null, result.Exchanges, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccess)
            {
                result.Error = ProviderSupport.ExtractError(response);
            }
            else
            {
                result.Models.AddRange(ModelCatalogParser.Parse(response.BodyText, profile));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or ArgumentException or UriFormatException)
        {
            result.Error = $"Model listing failed: {ex.Message}";
        }

        if (!string.IsNullOrWhiteSpace(profile.CatalogUrl))
        {
            await EnrichFromCatalogAsync(profile, result, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private async Task EnrichFromCatalogAsync(VendorProfile profile, ModelListResult result, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, profile.CatalogUrl);
            ProviderSupport.ApplyCustomHeaders(request, profile);
            var response = await HttpCapture.SendAsync(http, request, null, result.Exchanges, ct).ConfigureAwait(false);
            if (!response.IsSuccess)
            {
                result.Warning = $"Catalog enrichment failed: {ProviderSupport.ExtractError(response)}";
                return;
            }

            var catalog = ModelCatalogParser.Parse(response.BodyText, profile);
            if (result.Error is not null && result.Models.Count == 0 && catalog.Count > 0)
            {
                // Listing failed (e.g. missing key) but the public catalog works: show it, flagged.
                result.Models.AddRange(catalog);
                result.Warning = $"Showing the public catalog because the authenticated listing failed ({result.Error}).";
                result.Error = null;
                return;
            }

            ModelCatalogParser.MergeCatalog(result.Models, catalog);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or UriFormatException)
        {
            result.Warning = $"Catalog enrichment failed: {ex.Message}";
        }
    }

    public Task ExecuteAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionKind kind, ExecutionResult result, CancellationToken cancellationToken) =>
        kind switch
        {
            ExecutionKind.Chat => ChatAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.TextCompletion => CompletionAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.ImageGeneration => ImageAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.TextToSpeech => SpeechAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.SpeechToText => TranscriptionAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.Embedding => EmbeddingAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.Rerank => RerankAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.Moderation => ModerationAsync(profile, model, prompt, result, cancellationToken),
            ExecutionKind.VideoGeneration => VideoAsync(profile, model, prompt, result, cancellationToken),
            _ => throw new ProviderException($"Execution kind '{kind}' is not supported for OpenAI-compatible endpoints."),
        };

    private HttpRequestMessage CreateRequest(HttpMethod method, VendorProfile profile, string path, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, UrlBuilder.Combine(profile.BaseUrl, path)) { Content = content };
        ProviderSupport.SetBearer(request, secrets.Resolve(profile.ApiKey));
        ProviderSupport.ApplyCustomHeaders(request, profile);
        return request;
    }

    private async Task<CapturedResponse> PostJsonAsync(VendorProfile profile, string path, JsonObject body, ExecutionResult result, CancellationToken ct)
    {
        var json = body.ToJsonString();
        using var request = CreateRequest(HttpMethod.Post, profile, path, new StringContent(json, Encoding.UTF8, "application/json"));
        var response = await HttpCapture.SendAsync(http, request, JsonTools.Elide(json), result.Exchanges, ct).ConfigureAwait(false);
        result.HeadersLatencyMs ??= response.Exchange.HeadersMs;
        if (!response.IsSuccess)
        {
            throw new ProviderException(ProviderSupport.ExtractError(response), response.Exchange.StatusCode);
        }

        return response;
    }

    internal static JsonObject BuildChatBody(VendorProfile profile, ModelInfo model, PromptDefinition prompt)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(prompt.SystemPrompt))
        {
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = prompt.SystemPrompt });
        }

        if (!string.IsNullOrWhiteSpace(prompt.ImagePath))
        {
            var bytes = File.ReadAllBytes(prompt.ImagePath);
            var dataUri = $"data:{ProviderSupport.GuessImageMime(prompt.ImagePath)};base64,{Convert.ToBase64String(bytes)}";
            messages.Add(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = prompt.UserPrompt },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUri } },
                },
            });
        }
        else
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt.UserPrompt });
        }

        var body = new JsonObject { ["model"] = model.Id, ["messages"] = messages };
        if (prompt.Temperature is { } t)
        {
            body["temperature"] = t;
        }

        if (prompt.TopP is { } p)
        {
            body["top_p"] = p;
        }

        if (prompt.MaxTokens is { } max)
        {
            body[profile.UseMaxCompletionTokens ? "max_completion_tokens" : "max_tokens"] = max;
        }

        if (!string.IsNullOrWhiteSpace(prompt.ReasoningEffort))
        {
            body["reasoning_effort"] = prompt.ReasoningEffort.Trim().ToLowerInvariant();
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        return body;
    }

    private async Task ChatAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var body = BuildChatBody(profile, model, prompt);
        var response = await PostJsonAsync(profile, "chat/completions", body, result, ct).ConfigureAwait(false);
        ParseChatResponse(response.BodyText, result);
        foreach (var image in result.Images)
        {
            await ProviderSupport.DownloadMediaAsync(http, image, result.Exchanges, ct).ConfigureAwait(false);
        }
    }

    internal static void ParseChatResponse(string json, ExecutionResult result)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            throw new ProviderException("Response contains no choices.");
        }

        var choice = choices[0];
        result.FinishReason = choice.GetString("finish_reason");
        if (choice.TryGetProperty("message", out var message))
        {
            result.Text = ReadContent(message, result);
            result.ReasoningText = message.GetString("reasoning_content") ?? message.GetString("reasoning") ?? ReadReasoningDetails(message);
            if (message.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            {
                foreach (var image in images.EnumerateArray())
                {
                    var url = image.GetString("image_url", "url") ?? image.GetString("url");
                    if (ProviderSupport.FromDataUriOrUrl(url, "image/png") is { } artifact)
                    {
                        result.Images.Add(artifact);
                    }
                }
            }

            if (message.TryGetProperty("audio", out var audio) && audio.GetString("data") is { } audioData)
            {
                result.Audio = new MediaArtifact { MimeType = "audio/wav", Base64Data = audioData };
                result.Text ??= audio.GetString("transcript");
            }

            if (message.TryGetProperty("tool_calls", out var tools) && tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0)
            {
                var toolText = "Tool calls:\n" + JsonTools.Pretty(tools.GetRawText());
                result.Text = string.IsNullOrEmpty(result.Text) ? toolText : $"{result.Text}\n\n{toolText}";
            }

            if (string.IsNullOrEmpty(result.Text) && message.GetString("refusal") is { } refusal)
            {
                result.Text = refusal;
                result.FinishReason ??= "refusal";
            }
        }
        else
        {
            result.Text = choice.GetString("text");
        }

        ParseUsage(root, result);
    }

    private static string? ReadContent(JsonElement message, ExecutionResult result)
    {
        if (!message.TryGetProperty("content", out var content))
        {
            return null;
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            return content.GetString();
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            var type = part.GetString("type");
            if (type is "text" or "output_text" && part.GetString("text") is { } text)
            {
                sb.Append(text);
            }
            else if (type is "image_url" or "image" or "output_image")
            {
                var url = part.GetString("image_url", "url") ?? part.GetString("image_url") ?? part.GetString("url");
                if (ProviderSupport.FromDataUriOrUrl(url, "image/png") is { } artifact)
                {
                    result.Images.Add(artifact);
                }
            }
        }

        return sb.ToString();
    }

    private static string? ReadReasoningDetails(JsonElement message)
    {
        if (!message.TryGetProperty("reasoning_details", out var details) || details.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var parts = details.EnumerateArray().Select(d => d.GetString("text") ?? d.GetString("summary")).Where(s => !string.IsNullOrEmpty(s)).ToList();
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    internal static void ParseUsage(JsonElement root, ExecutionResult result)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        result.Usage.InputTokens = usage.GetInt("prompt_tokens") ?? usage.GetInt("input_tokens");
        result.Usage.OutputTokens = usage.GetInt("completion_tokens") ?? usage.GetInt("output_tokens");
        result.Usage.TotalTokens = usage.GetInt("total_tokens");
        result.Usage.ReasoningTokens = usage.GetInt("completion_tokens_details", "reasoning_tokens") ?? usage.GetInt("output_tokens_details", "reasoning_tokens");
        result.Usage.CachedInputTokens = usage.GetInt("prompt_tokens_details", "cached_tokens") ?? usage.GetInt("input_tokens_details", "cached_tokens");
        result.ReportedCostUsd = usage.GetDecimal("cost") ?? usage.GetDecimal("total_cost") ?? result.ReportedCostUsd;
    }

    private async Task CompletionAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var text = string.IsNullOrWhiteSpace(prompt.SystemPrompt) ? prompt.UserPrompt : $"{prompt.SystemPrompt}\n\n{prompt.UserPrompt}";
        var body = new JsonObject { ["model"] = model.Id, ["prompt"] = text };
        if (prompt.MaxTokens is { } max)
        {
            body["max_tokens"] = max;
        }

        if (prompt.Temperature is { } t)
        {
            body["temperature"] = t;
        }

        if (prompt.TopP is { } p)
        {
            body["top_p"] = p;
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "completions", body, result, ct).ConfigureAwait(false);
        ParseChatResponse(response.BodyText, result);
    }

    private async Task ImageAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model.Id, ["prompt"] = prompt.UserPrompt, ["n"] = 1 };
        if (!string.IsNullOrWhiteSpace(prompt.ImageSize))
        {
            body["size"] = prompt.ImageSize.Trim();
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "images/generations", body, result, ct).ConfigureAwait(false);
        ParseImageResponse(response.BodyText, result);
        foreach (var image in result.Images)
        {
            await ProviderSupport.DownloadMediaAsync(http, image, result.Exchanges, ct).ConfigureAwait(false);
        }

        if (result.Images.Count == 0)
        {
            throw new ProviderException("The response did not contain an image.");
        }
    }

    internal static void ParseImageResponse(string json, ExecutionResult result)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var outputFormat = root.GetString("output_format");
        var mime = outputFormat is null ? "image/png" : $"image/{(outputFormat == "jpg" ? "jpeg" : outputFormat)}";
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.GetString("b64_json") is { } b64)
                {
                    result.Images.Add(new MediaArtifact { MimeType = mime, Base64Data = b64 });
                }
                else if (ProviderSupport.FromDataUriOrUrl(item.GetString("url"), mime) is { } artifact)
                {
                    result.Images.Add(artifact);
                }

                if (item.GetString("revised_prompt") is { } revised)
                {
                    result.Text = $"Revised prompt: {revised}";
                }
            }
        }

        ParseUsage(root, result);
    }

    private async Task SpeechAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(prompt.AudioFormat) ? "mp3" : prompt.AudioFormat.Trim().ToLowerInvariant();
        var body = new JsonObject
        {
            ["model"] = model.Id,
            ["input"] = prompt.UserPrompt,
            ["voice"] = string.IsNullOrWhiteSpace(prompt.Voice) ? "alloy" : prompt.Voice.Trim(),
            ["response_format"] = format,
        };
        if (!string.IsNullOrWhiteSpace(prompt.SystemPrompt))
        {
            body["instructions"] = prompt.SystemPrompt;
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "audio/speech", body, result, ct).ConfigureAwait(false);

        if (response.MediaType is { } mt && (mt.Contains("json", StringComparison.OrdinalIgnoreCase)))
        {
            // Some gateways wrap audio in JSON.
            using var doc = JsonDocument.Parse(response.BodyText);
            var root = doc.RootElement;
            var data = root.GetString("audio") ?? root.GetString("data") ?? root.GetString("audio_base64") ?? root.GetString("url");
            result.Audio = ProviderSupport.FromDataUriOrUrl(data, ProviderSupport.AudioMimeForFormat(format));
            if (result.Audio is { Url: { } raw } && !UrlBuilder.IsValidHttpUrl(raw))
            {
                // Plain base64 payload (e.g. {"audio":"SUQz..."}), not a URL.
                result.Audio = new MediaArtifact { MimeType = result.Audio.MimeType, Base64Data = raw };
            }

            if (result.Audio is { Url: null, Base64Data: null } || result.Audio is null)
            {
                throw new ProviderException("The JSON response did not contain audio data.");
            }

            await ProviderSupport.DownloadMediaAsync(http, result.Audio, result.Exchanges, ct).ConfigureAwait(false);
        }
        else
        {
            var mime = response.MediaType is { } m && m.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? m : ProviderSupport.AudioMimeForFormat(format);
            result.Audio = MediaArtifact.FromBytes(response.Body, mime);
        }

        result.Text = $"Synthesised {result.Audio.ByteLength:N0} bytes of {result.Audio.MimeType} audio.";
    }

    private async Task TranscriptionAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt.AudioPath) || !File.Exists(prompt.AudioPath))
        {
            throw new ProviderException("Speech-to-text needs an audio file. Attach one in the prompt editor.");
        }

        var bytes = await File.ReadAllBytesAsync(prompt.AudioPath, ct).ConfigureAwait(false);
        var fileName = Path.GetFileName(prompt.AudioPath);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(ProviderSupport.GuessAudioMime(prompt.AudioPath));
        form.Add(file, "file", fileName);
        form.Add(new StringContent(model.Id), "model");
        form.Add(new StringContent("json"), "response_format");
        var log = new StringBuilder()
            .AppendLine("multipart/form-data")
            .AppendLine(CultureInfo.InvariantCulture, $"  file = {fileName} ({bytes.Length:N0} bytes)")
            .AppendLine(CultureInfo.InvariantCulture, $"  model = {model.Id}")
            .AppendLine("  response_format = json");
        if (!string.IsNullOrWhiteSpace(prompt.UserPrompt))
        {
            form.Add(new StringContent(prompt.UserPrompt), "prompt");
            log.AppendLine(CultureInfo.InvariantCulture, $"  prompt = {prompt.UserPrompt}");
        }

        if (prompt.Temperature is { } t)
        {
            form.Add(new StringContent(t.ToString(CultureInfo.InvariantCulture)), "temperature");
            log.AppendLine(CultureInfo.InvariantCulture, $"  temperature = {t.ToString(CultureInfo.InvariantCulture)}");
        }

        using var request = CreateRequest(HttpMethod.Post, profile, "audio/transcriptions", form);
        var response = await HttpCapture.SendAsync(http, request, log.ToString(), result.Exchanges, ct).ConfigureAwait(false);
        result.HeadersLatencyMs ??= response.Exchange.HeadersMs;
        if (!response.IsSuccess)
        {
            throw new ProviderException(ProviderSupport.ExtractError(response), response.Exchange.StatusCode);
        }

        var text = response.BodyText;
        if (JsonTools.IsValidJson(text))
        {
            using var doc = JsonDocument.Parse(text);
            result.Text = doc.RootElement.GetString("text") ?? text;
            ParseUsage(doc.RootElement, result);
        }
        else
        {
            result.Text = text;
        }
    }

    private async Task EmbeddingAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model.Id, ["input"] = prompt.UserPrompt };
        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "embeddings", body, result, ct).ConfigureAwait(false);
        ParseEmbeddingResponse(response.BodyText, result);
    }

    internal static void ParseEmbeddingResponse(string json, ExecutionResult result)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0)
        {
            throw new ProviderException("Response contains no embedding data.");
        }

        var embedding = data[0].GetProperty("embedding");
        float[] vector;
        if (embedding.ValueKind == JsonValueKind.Array)
        {
            vector = embedding.EnumerateArray().Select(e => (float)e.GetDouble()).ToArray();
        }
        else if (embedding.ValueKind == JsonValueKind.String)
        {
            var bytes = Convert.FromBase64String(embedding.GetString()!);
            vector = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, vector, 0, vector.Length * 4);
        }
        else
        {
            throw new ProviderException("Unrecognised embedding format.");
        }

        result.EmbeddingDimensions = vector.Length;
        result.EmbeddingPreview = vector.Take(16).ToArray();
        result.EmbeddingNorm = Math.Sqrt(vector.Sum(v => (double)v * v));
        var preview = string.Join(", ", result.EmbeddingPreview.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)));
        result.Text = $"{vector.Length}-dimensional vector, L2 norm {result.EmbeddingNorm:0.####}\n[{preview}{(vector.Length > 16 ? ", …" : string.Empty)}]";
        ParseUsage(root, result);
    }

    private async Task RerankAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var documents = (prompt.RerankDocuments ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (documents.Count == 0)
        {
            throw new ProviderException("Rerank needs documents (one per line) in the prompt editor.");
        }

        var body = new JsonObject
        {
            ["model"] = model.Id,
            ["query"] = prompt.UserPrompt,
            ["documents"] = new JsonArray(documents.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray()),
        };
        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "rerank", body, result, ct).ConfigureAwait(false);
        ParseRerankResponse(response.BodyText, documents, result);
    }

    internal static void ParseRerankResponse(string json, IReadOnlyList<string> documents, ExecutionResult result)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var items = root.TryGetProperty("results", out var r) ? r : root.TryGetProperty("data", out var d) ? d : default;
        if (items.ValueKind != JsonValueKind.Array)
        {
            throw new ProviderException("Response contains no rerank results.");
        }

        result.RerankResults = items.EnumerateArray()
            .Select(i =>
            {
                var index = i.GetInt("index") ?? 0;
                var score = (double?)i.GetDecimal("relevance_score") ?? (double?)i.GetDecimal("score") ?? 0d;
                return new RerankItem(index, score, index >= 0 && index < documents.Count ? documents[index] : null);
            })
            .OrderByDescending(i => i.Score)
            .ToList();
        result.Text = string.Join("\n", result.RerankResults.Select((item, rank) =>
            string.Create(CultureInfo.InvariantCulture, $"{rank + 1}. [{item.Score:0.0000}] #{item.Index}: {item.Document}")));
        ParseUsage(root, result);
    }

    private async Task ModerationAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model.Id, ["input"] = prompt.UserPrompt };
        ProviderSupport.ApplyExtraBody(body, prompt);
        var response = await PostJsonAsync(profile, "moderations", body, result, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(response.BodyText);
        var first = doc.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array && results.GetArrayLength() > 0
            ? results[0]
            : throw new ProviderException("Response contains no moderation results.");
        var flagged = first.GetBool("flagged") == true;
        var categories = first.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Object
            ? cats.EnumerateObject().Where(c => c.Value.ValueKind == JsonValueKind.True).Select(c => c.Name).ToList()
            : [];
        result.Text = flagged ? $"FLAGGED: {string.Join(", ", categories)}" : "Not flagged";
        result.FinishReason = flagged ? "flagged" : "ok";
    }
}
