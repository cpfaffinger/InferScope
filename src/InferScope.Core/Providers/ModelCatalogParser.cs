using System.Globalization;
using System.Text.Json;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Parses model list payloads in the various shapes vendors use and merges catalog metadata.</summary>
public static class ModelCatalogParser
{
    /// <summary>
    /// Parses <c>{"data":[...]}</c>, <c>{"models":[...]}</c>, a bare array, or an array of strings.
    /// </summary>
    public static List<ModelInfo> Parse(string json, VendorProfile profile)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var items = FindItems(doc.RootElement);
        var result = new List<ModelInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var model = ParseItem(item, profile);
            if (model is not null && seen.Add(model.Id))
            {
                result.Add(model);
            }
        }

        return result;
    }

    private static IEnumerable<JsonElement> FindItems(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root.EnumerateArray();
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "data", "models", "items", "results" })
            {
                if (root.TryGetProperty(name, out var arr))
                {
                    if (arr.ValueKind == JsonValueKind.Array)
                    {
                        return arr.EnumerateArray();
                    }

                    if (arr.ValueKind == JsonValueKind.Object && arr.TryGetProperty("models", out var nested) && nested.ValueKind == JsonValueKind.Array)
                    {
                        return nested.EnumerateArray();
                    }
                }
            }
        }

        return [];
    }

    internal static ModelInfo? ParseItem(JsonElement item, VendorProfile profile)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            var bareId = item.GetString();
            if (string.IsNullOrWhiteSpace(bareId))
            {
                return null;
            }

            var bare = CapabilityDetector.Detect(null, bareId);
            return new ModelInfo
            {
                ProfileId = profile.Id,
                ProfileName = profile.Name,
                Id = bareId,
                Capabilities = bare.Capabilities,
                RawJson = item.GetRawText(),
            };
        }

        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = item.GetString("id") ?? item.GetString("model") ?? item.GetString("slug") ?? item.GetString("name");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        // Gemini native lists use "models/gemini-..." names.
        if (id.StartsWith("models/", StringComparison.Ordinal))
        {
            id = id["models/".Length..];
        }

        var detection = CapabilityDetector.Detect(item, id);
        var model = new ModelInfo
        {
            ProfileId = profile.Id,
            ProfileName = profile.Name,
            Id = id,
            DisplayName = FirstNonEmpty(item.GetString("display_name"), item.GetString("displayName"), NameIfDifferent(item.GetString("name"), id)),
            OwnedBy = FirstNonEmpty(item.GetString("owned_by"), item.GetString("provider_name"), item.GetString("provider"), item.GetString("organization"), item.GetString("publisher")),
            Description = item.GetString("description"),
            Capabilities = detection.Capabilities,
            CapabilitiesFromMetadata = detection.FromMetadata,
            ContextLength = item.GetInt("context_length") ?? item.GetInt("context_window") ?? item.GetInt("max_input_tokens") ??
                            item.GetInt("inputTokenLimit") ?? item.GetInt("max_context_length") ?? item.GetInt("top_provider", "context_length"),
            MaxOutputTokens = item.GetInt("max_output_tokens") ?? item.GetInt("max_completion_tokens") ?? item.GetInt("outputTokenLimit") ??
                              item.GetInt("top_provider", "max_completion_tokens") ?? item.GetInt("max_tokens"),
            Created = ParseCreated(item),
            RawJson = JsonTools.Pretty(item.GetRawText()),
        };

        (model.InputPricePerMTok, model.OutputPricePerMTok) = ParsePricing(item);
        return model;
    }

    private static string? NameIfDifferent(string? name, string id) =>
        string.IsNullOrWhiteSpace(name) || name.StartsWith("models/", StringComparison.Ordinal) || string.Equals(name, id, StringComparison.OrdinalIgnoreCase) ? null : name;

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    internal static DateTimeOffset? ParseCreated(JsonElement item)
    {
        foreach (var field in new[] { "created", "created_at", "createdAt" })
        {
            if (!item.TryGetProperty(field, out var v))
            {
                continue;
            }

            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var unix) && unix > 0)
            {
                // Seconds vs milliseconds.
                return unix > 100_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(unix) : DateTimeOffset.FromUnixTimeSeconds(unix);
            }

            if (v.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>Returns USD per 1M input/output tokens from any of the known pricing shapes.</summary>
    internal static (decimal? Input, decimal? Output) ParsePricing(JsonElement item)
    {
        // CheaperInference: input_per_million / output_per_million
        var input = item.GetDecimal("input_per_million");
        var output = item.GetDecimal("output_per_million");
        if (input is not null || output is not null)
        {
            return (input, output);
        }

        // MartLLM: pricing.input_usd / output_usd per "1M tokens"
        input = item.GetDecimal("pricing", "input_usd");
        output = item.GetDecimal("pricing", "output_usd");
        if (input is not null || output is not null)
        {
            return (input, output);
        }

        // OpenRouter (and MartLLM compatibility fields): price per token as strings.
        var perTokenIn = item.GetDecimal("pricing", "prompt");
        var perTokenOut = item.GetDecimal("pricing", "completion");
        if (perTokenIn is not null || perTokenOut is not null)
        {
            return (perTokenIn * 1_000_000m, perTokenOut * 1_000_000m);
        }

        // Together-style: pricing.input / pricing.output per 1M.
        input = item.GetDecimal("pricing", "input");
        output = item.GetDecimal("pricing", "output");
        return (input, output);
    }

    /// <summary>Enriches <paramref name="models"/> with metadata from a public catalog, matched by id.</summary>
    public static void MergeCatalog(IList<ModelInfo> models, IEnumerable<ModelInfo> catalog)
    {
        var lookup = new Dictionary<string, ModelInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in catalog)
        {
            lookup.TryAdd(c.Id, c);
            var tail = c.Id.Contains('/') ? c.Id[(c.Id.LastIndexOf('/') + 1)..] : null;
            if (tail is not null)
            {
                lookup.TryAdd(tail, c);
            }
        }

        foreach (var m in models)
        {
            if (!lookup.TryGetValue(m.Id, out var c) &&
                !(m.Id.Contains('/') && lookup.TryGetValue(m.Id[(m.Id.LastIndexOf('/') + 1)..], out c)))
            {
                continue;
            }

            if (c.CapabilitiesFromMetadata)
            {
                m.Capabilities = m.CapabilitiesFromMetadata ? m.Capabilities | c.Capabilities : c.Capabilities;
                m.CapabilitiesFromMetadata = true;
            }

            m.DisplayName ??= c.DisplayName;
            m.OwnedBy ??= c.OwnedBy;
            m.Description ??= c.Description;
            m.ContextLength ??= c.ContextLength;
            m.MaxOutputTokens ??= c.MaxOutputTokens;
            m.InputPricePerMTok ??= c.InputPricePerMTok;
            m.OutputPricePerMTok ??= c.OutputPricePerMTok;
            m.Created ??= c.Created;
            m.RawJson = $"{{\n\"list\": {m.RawJson ?? "null"},\n\"catalog\": {c.RawJson ?? "null"}\n}}";
            m.RawJson = JsonTools.Pretty(m.RawJson);
        }
    }
}
