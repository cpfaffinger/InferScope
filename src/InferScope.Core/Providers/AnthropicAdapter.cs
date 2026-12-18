using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Adapter for the Anthropic Messages API (raw HTTP so requests stay fully inspectable).</summary>
public sealed class AnthropicAdapter : IProviderAdapter
{
    public const int DefaultMaxTokens = 4096;

    private static readonly HashSet<ExecutionKind> Kinds = [ExecutionKind.Chat];

    private readonly HttpClient http;
    private readonly SecretResolver secrets;

    public AnthropicAdapter(HttpClient http, SecretResolver secrets)
    {
        this.http = http;
        this.secrets = secrets;
    }

    public ApiStyle Style => ApiStyle.Anthropic;

    public IReadOnlySet<ExecutionKind> SupportedKinds => Kinds;

    private HttpRequestMessage CreateRequest(HttpMethod method, VendorProfile profile, string path, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, UrlBuilder.Combine(profile.BaseUrl, path)) { Content = content };
        var key = secrets.Resolve(profile.ApiKey);
        if (!string.IsNullOrWhiteSpace(key))
        {
            request.Headers.TryAddWithoutValidation("x-api-key", key);
        }

        ProviderSupport.ApplyCustomHeaders(request, profile);
        if (!request.Headers.Contains("anthropic-version"))
        {
            request.Headers.TryAddWithoutValidation("anthropic-version", VendorPresets.AnthropicVersion);
        }

        return request;
    }

    public async Task<ModelListResult> ListModelsAsync(VendorProfile profile, CancellationToken cancellationToken)
    {
        var result = new ModelListResult();
        string? afterId = null;
        try
        {
            for (var page = 0; page < 50; page++)
            {
                var path = afterId is null ? "models?limit=1000" : $"models?limit=1000&after_id={Uri.EscapeDataString(afterId)}";
                using var request = CreateRequest(HttpMethod.Get, profile, path);
                var response = await HttpCapture.SendAsync(http, request, null, result.Exchanges, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccess)
                {
                    result.Error = ProviderSupport.ExtractError(response);
                    break;
                }

                var models = ModelCatalogParser.Parse(response.BodyText, profile);
                foreach (var model in models)
                {
                    // Every model behind the Messages API is a chat model with tool use.
                    model.Capabilities |= ModelCapability.Chat | ModelCapability.ToolCalling;
                    if (!model.CapabilitiesFromMetadata)
                    {
                        model.Capabilities |= ModelCapability.Vision;
                    }

                    if (result.Models.All(m => m.Id != model.Id))
                    {
                        result.Models.Add(model);
                    }
                }

                using var doc = JsonDocument.Parse(response.BodyText);
                var hasMore = doc.RootElement.GetBool("has_more") == true;
                afterId = doc.RootElement.GetString("last_id");
                if (!hasMore || string.IsNullOrEmpty(afterId) || models.Count == 0)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or ArgumentException or UriFormatException)
        {
            result.Error = $"Model listing failed: {ex.Message}";
        }

        return result;
    }

    public async Task ExecuteAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionKind kind, ExecutionResult result, CancellationToken cancellationToken)
    {
        if (kind != ExecutionKind.Chat)
        {
            throw new ProviderException($"The Anthropic Messages API does not support '{kind}'.");
        }

        var body = BuildMessagesBody(model, prompt);
        var json = body.ToJsonString();
        using var request = CreateRequest(HttpMethod.Post, profile, "messages", new StringContent(json, Encoding.UTF8, "application/json"));
        var response = await HttpCapture.SendAsync(http, request, JsonTools.Elide(json), result.Exchanges, cancellationToken).ConfigureAwait(false);
        result.HeadersLatencyMs ??= response.Exchange.HeadersMs;
        if (!response.IsSuccess)
        {
            throw new ProviderException(ProviderSupport.ExtractError(response), response.Exchange.StatusCode);
        }

        ParseMessagesResponse(response.BodyText, result);
    }

    internal static JsonObject BuildMessagesBody(ModelInfo model, PromptDefinition prompt)
    {
        var content = new JsonArray();
        if (!string.IsNullOrWhiteSpace(prompt.ImagePath))
        {
            var bytes = File.ReadAllBytes(prompt.ImagePath);
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject
                {
                    ["type"] = "base64",
                    ["media_type"] = ProviderSupport.GuessImageMime(prompt.ImagePath),
                    ["data"] = Convert.ToBase64String(bytes),
                },
            });
        }

        content.Add(new JsonObject { ["type"] = "text", ["text"] = prompt.UserPrompt });

        var body = new JsonObject
        {
            ["model"] = model.Id,
            ["max_tokens"] = prompt.MaxTokens ?? DefaultMaxTokens,
            ["messages"] = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = content } },
        };

        if (!string.IsNullOrWhiteSpace(prompt.SystemPrompt))
        {
            body["system"] = prompt.SystemPrompt;
        }

        // Sampling parameters are only sent when explicitly set: several current models reject them.
        if (prompt.Temperature is { } t)
        {
            body["temperature"] = t;
        }

        if (prompt.TopP is { } p)
        {
            body["top_p"] = p;
        }

        if (!string.IsNullOrWhiteSpace(prompt.ReasoningEffort))
        {
            body["output_config"] = new JsonObject { ["effort"] = prompt.ReasoningEffort.Trim().ToLowerInvariant() };
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        return body;
    }

    internal static void ParseMessagesResponse(string json, ExecutionResult result)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var text = new StringBuilder();
        var thinking = new StringBuilder();

        if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                switch (block.GetString("type"))
                {
                    case "text":
                        text.Append(block.GetString("text"));
                        break;
                    case "thinking":
                        if (block.GetString("thinking") is { Length: > 0 } t)
                        {
                            thinking.AppendLine(t);
                        }

                        break;
                    case "redacted_thinking":
                        thinking.AppendLine("[redacted thinking]");
                        break;
                    case "tool_use":
                        text.AppendLine().Append("Tool use: ").Append(JsonTools.Pretty(block.GetRawText()));
                        break;
                }
            }
        }

        result.Text = text.ToString();
        result.ReasoningText = thinking.Length == 0 ? null : thinking.ToString().TrimEnd();
        result.FinishReason = root.GetString("stop_reason");
        if (result.FinishReason == "refusal")
        {
            var category = root.GetString("stop_details", "category");
            var explanation = root.GetString("stop_details", "explanation");
            result.Text = $"{result.Text}\n[Refused{(category is null ? string.Empty : $": {category}")}{(explanation is null ? string.Empty : $" - {explanation}")}]".Trim();
        }

        if (root.TryGetProperty("usage", out var usage))
        {
            result.Usage.InputTokens = usage.GetInt("input_tokens");
            result.Usage.OutputTokens = usage.GetInt("output_tokens");
            result.Usage.CachedInputTokens = usage.GetInt("cache_read_input_tokens");
            result.Usage.TotalTokens = (result.Usage.InputTokens ?? 0) + (result.Usage.OutputTokens ?? 0);
        }
    }
}
