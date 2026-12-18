using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InferScope.Core.Util;

/// <summary>JSON helpers: pretty printing, eliding large payloads, deep merging.</summary>
public static class JsonTools
{
    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonDocumentOptions LenientDocument = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Returns indented JSON, or the input unchanged when it is not valid JSON.</summary>
    public static string Pretty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json ?? string.Empty;
        }

        return TryParseNode(json, out var node) ? Serialize(node) : json;
    }

    public static bool IsValidJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            using var _ = JsonDocument.Parse(text, LenientDocument);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryParseNode(string? json, out JsonNode? node)
    {
        node = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            node = JsonNode.Parse(json, documentOptions: LenientDocument);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string Serialize(JsonNode? node) => node is null ? "null" : node.ToJsonString(PrettyOptions);

    /// <summary>
    /// Shortens very long base64-like strings (images, audio) so captured traffic stays readable.
    /// Returns pretty JSON; non-JSON input is returned unchanged.
    /// </summary>
    public static string Elide(string? json, int maxStringLength = 512)
    {
        if (!TryParseNode(json, out var node) || node is null)
        {
            return json ?? string.Empty;
        }

        ElideNode(node, maxStringLength);
        return Serialize(node);
    }

    private static void ElideNode(JsonNode node, int max)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    var child = obj[key];
                    if (child is JsonValue v && v.TryGetValue<string>(out var s) && ShouldElide(s, max))
                    {
                        obj[key] = ElidedText(s);
                    }
                    else if (child is not null)
                    {
                        ElideNode(child, max);
                    }
                }

                break;
            case JsonArray arr:
                if (arr.Count > 64 && arr.All(e => e is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number))
                {
                    var count = arr.Count;
                    var head = arr.Take(8).Select(e => e!.ToJsonString()).ToList();
                    arr.Clear();
                    foreach (var h in head)
                    {
                        arr.Add(JsonNode.Parse(h));
                    }

                    arr.Add($"… [{count - 8} more numbers elided]");
                    break;
                }

                for (var i = 0; i < arr.Count; i++)
                {
                    var child = arr[i];
                    if (child is JsonValue v && v.TryGetValue<string>(out var s) && ShouldElide(s, max))
                    {
                        arr[i] = ElidedText(s);
                    }
                    else if (child is not null)
                    {
                        ElideNode(child, max);
                    }
                }

                break;
        }
    }

    internal static bool ShouldElide(string value, int max)
    {
        if (value.Length <= max)
        {
            return false;
        }

        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Base64-ish: no whitespace and only base64 alphabet characters in a sample.
        var sample = value.AsSpan(0, Math.Min(value.Length, 256));
        foreach (var c in sample)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static string ElidedText(string s) => $"{s[..Math.Min(48, s.Length)]}… [{s.Length:N0} chars elided]";

    /// <summary>Deep-merges <paramref name="patch"/> into <paramref name="target"/> (objects merge, everything else replaces).</summary>
    public static void DeepMerge(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch.ToList())
        {
            if (value is JsonObject patchObj && target[key] is JsonObject targetObj)
            {
                DeepMerge(targetObj, patchObj);
            }
            else
            {
                target[key] = value?.DeepClone();
            }
        }
    }

    /// <summary>Parses a user-supplied JSON object; throws <see cref="FormatException"/> with a friendly message.</summary>
    public static JsonObject? ParseObjectOrNull(string? json, string what = "Extra body JSON")
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        if (!TryParseNode(json, out var node) || node is not JsonObject obj)
        {
            throw new FormatException($"{what} must be a valid JSON object.");
        }

        return obj;
    }

    /// <summary>Reads a string property along a path of property names; null when missing or not a string.</summary>
    public static string? GetString(this JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            _ => null,
        };
    }

    public static JsonElement? GetProperty(this JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        return current;
    }

    public static int? GetInt(this JsonElement element, params string[] path)
    {
        var p = element.GetProperty(path);
        if (p is null)
        {
            return null;
        }

        var v = p.Value;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt32(out var i))
            {
                return i;
            }

            if (v.TryGetDouble(out var d) && d is >= int.MinValue and <= int.MaxValue)
            {
                return (int)d;
            }
        }

        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }

    public static decimal? GetDecimal(this JsonElement element, params string[] path)
    {
        var p = element.GetProperty(path);
        if (p is null)
        {
            return null;
        }

        var v = p.Value;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d))
        {
            return d;
        }

        if (v.ValueKind == JsonValueKind.String &&
            decimal.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    public static bool? GetBool(this JsonElement element, params string[] path)
    {
        var p = element.GetProperty(path);
        return p?.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    /// <summary>Enumerates string items of an array property (non-strings are skipped).</summary>
    public static IEnumerable<string> GetStrings(this JsonElement element, params string[] path)
    {
        var p = element.GetProperty(path);
        if (p is null || p.Value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in p.Value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
            {
                yield return s;
            }
        }
    }

    internal static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
