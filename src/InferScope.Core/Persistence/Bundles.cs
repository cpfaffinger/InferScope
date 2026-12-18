using System.Text.Json;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Testing;

namespace InferScope.Core.Persistence;

/// <summary>Envelope for exported files.</summary>
public sealed class Bundle<T>
{
    public string Format { get; set; } = string.Empty;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;

    public string Generator { get; set; } = "InferScope";

    public List<T> Items { get; set; } = [];
}

/// <summary>Import/export of profiles, prompts, suites and runs.</summary>
public static class Transfer
{
    public const string ProfilesFormat = "inferscope.profiles";
    public const string PromptsFormat = "inferscope.prompts";
    public const string SuitesFormat = "inferscope.suites";

    /// <summary>
    /// Exports profiles. Without <paramref name="includeSecrets"/> literal API keys are removed;
    /// <c>env:</c> references are kept because they contain no secret.
    /// </summary>
    public static string ExportProfiles(IEnumerable<VendorProfile> profiles, bool includeSecrets)
    {
        var items = profiles.Select(p =>
        {
            var clone = p.Clone();
            if (!includeSecrets && !SecretResolver.IsEnvironmentReference(clone.ApiKey))
            {
                clone.ApiKey = null;
            }

            return clone;
        }).ToList();
        return Serialize(ProfilesFormat, items);
    }

    public static List<VendorProfile> ImportProfiles(string json, SecretResolver? secrets = null)
    {
        var profiles = Deserialize<VendorProfile>(json, ProfilesFormat);
        foreach (var p in profiles)
        {
            p.Headers = new Dictionary<string, string>(p.Headers ?? [], StringComparer.OrdinalIgnoreCase);
            p.Upgrade();
            if (secrets is not null)
            {
                p.ApiKey = secrets.DecodeFromStorage(p.ApiKey);
            }

            if (string.IsNullOrWhiteSpace(p.Id))
            {
                p.Id = Guid.NewGuid().ToString("N");
            }
        }

        return profiles;
    }

    public static string ExportPrompts(IEnumerable<PromptDefinition> prompts) => Serialize(PromptsFormat, prompts.ToList());

    public static List<PromptDefinition> ImportPrompts(string json) => Deserialize<PromptDefinition>(json, PromptsFormat);

    public static string ExportSuites(IEnumerable<TestSuite> suites) => Serialize(SuitesFormat, suites.ToList());

    public static List<TestSuite> ImportSuites(string json) => Deserialize<TestSuite>(json, SuitesFormat);

    public static string SerializeRun(RunSession session) => JsonSerializer.Serialize(session, JsonDefaults.Options);

    public static RunSession DeserializeRun(string json) =>
        JsonSerializer.Deserialize<RunSession>(json, JsonDefaults.Options) ?? throw new FormatException("The file does not contain a run.");

    /// <summary>Merges imported items into an existing list: same id replaces, otherwise appended.</summary>
    public static (int Added, int Replaced) Merge<T>(IList<T> target, IEnumerable<T> imported, Func<T, string> id)
    {
        int added = 0, replaced = 0;
        foreach (var item in imported)
        {
            var index = -1;
            for (var i = 0; i < target.Count; i++)
            {
                if (id(target[i]) == id(item))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                target[index] = item;
                replaced++;
            }
            else
            {
                target.Add(item);
                added++;
            }
        }

        return (added, replaced);
    }

    private static string Serialize<T>(string format, List<T> items) =>
        JsonSerializer.Serialize(new Bundle<T> { Format = format, Items = items }, JsonDefaults.Options);

    /// <summary>Accepts a bundle envelope, a bare array or a single object.</summary>
    private static List<T> Deserialize<T>(string json, string expectedFormat)
    {
        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                   ?? throw new FormatException("The file is empty.");

        switch (node)
        {
            case JsonArray:
                return node.Deserialize<List<T>>(JsonDefaults.Options) ?? [];
            case JsonObject obj when obj.ContainsKey("items") || obj.ContainsKey("format"):
                {
                    var formatNode = obj["format"];
                    if (formatNode is not null && formatNode.GetValueKind() != JsonValueKind.String)
                    {
                        throw new FormatException("The 'format' field must be a string.");
                    }

                    var format = formatNode?.GetValue<string>();
                    if (format is not null && !string.Equals(format, expectedFormat, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new FormatException($"Expected a '{expectedFormat}' file but got '{format}'.");
                    }

                    return obj["items"]?.Deserialize<List<T>>(JsonDefaults.Options) ?? [];
                }

            case JsonObject:
                {
                    var single = node.Deserialize<T>(JsonDefaults.Options);
                    return single is null ? [] : [single];
                }

            default:
                throw new FormatException("Unsupported file content.");
        }
    }
}
