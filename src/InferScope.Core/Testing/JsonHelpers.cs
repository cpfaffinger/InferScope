using System.Globalization;
using System.Text;
using System.Text.Json;
using InferScope.Core.Util;

namespace InferScope.Core.Testing;

/// <summary>Finds JSON inside model output (plain, fenced in ``` blocks, or embedded in prose).</summary>
public static class JsonExtractor
{
    public static bool TryExtract(string? text, out string? json)
    {
        json = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.Trim();
        if (JsonTools.IsValidJson(t))
        {
            json = t;
            return true;
        }

        // ```json ... ``` fences
        var fenceStart = t.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart >= 0)
        {
            var lineEnd = t.IndexOf('\n', fenceStart);
            var fenceEnd = lineEnd < 0 ? -1 : t.IndexOf("```", lineEnd, StringComparison.Ordinal);
            if (lineEnd >= 0 && fenceEnd > lineEnd)
            {
                var inner = t[(lineEnd + 1)..fenceEnd].Trim();
                if (JsonTools.IsValidJson(inner))
                {
                    json = inner;
                    return true;
                }
            }
        }

        // First balanced object/array in prose.
        foreach (var (open, close) in new[] { ('{', '}'), ('[', ']') })
        {
            var start = t.IndexOf(open);
            var end = t.LastIndexOf(close);
            if (start >= 0 && end > start)
            {
                var candidate = t[start..(end + 1)];
                if (JsonTools.IsValidJson(candidate))
                {
                    json = candidate;
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>Minimal JSON path: <c>$</c>, <c>.name</c>, <c>['name']</c>, <c>[index]</c> (negative indexes count from the end).</summary>
public static class JsonPathLite
{
    public static bool TrySelect(JsonElement root, string path, out JsonElement result)
    {
        result = root;
        var segments = Parse(path);
        if (segments is null)
        {
            return false;
        }

        foreach (var segment in segments)
        {
            if (segment.Index is { } index)
            {
                if (result.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }

                var length = result.GetArrayLength();
                var i = index < 0 ? length + index : index;
                if (i < 0 || i >= length)
                {
                    return false;
                }

                result = result[i];
            }
            else
            {
                if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment.Name!, out var next))
                {
                    return false;
                }

                result = next;
            }
        }

        return true;
    }

    public static string ToComparableString(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        JsonValueKind.Number => element.TryGetDouble(out var d) ? d.ToString(CultureInfo.InvariantCulture) : element.GetRawText(),
        _ => element.GetRawText(),
    };

    private readonly record struct Segment(string? Name, int? Index);

    private static List<Segment>? Parse(string path)
    {
        var p = (path ?? string.Empty).Trim();
        if (p.StartsWith('$'))
        {
            p = p[1..];
        }

        var segments = new List<Segment>();
        var i = 0;
        while (i < p.Length)
        {
            if (p[i] == '.')
            {
                i++;
                var sb = new StringBuilder();
                while (i < p.Length && p[i] is not ('.' or '['))
                {
                    sb.Append(p[i++]);
                }

                if (sb.Length == 0)
                {
                    return null;
                }

                segments.Add(new Segment(sb.ToString(), null));
            }
            else if (p[i] == '[')
            {
                var end = p.IndexOf(']', i);
                if (end < 0)
                {
                    return null;
                }

                var inner = p[(i + 1)..end].Trim();
                i = end + 1;
                if (inner.Length >= 2 && (inner[0] is '\'' or '"') && inner[^1] == inner[0])
                {
                    segments.Add(new Segment(inner[1..^1], null));
                }
                else if (int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    segments.Add(new Segment(null, index));
                }
                else
                {
                    return null;
                }
            }
            else if (segments.Count == 0)
            {
                // Allow "a.b" without a leading "$." or ".".
                var sb = new StringBuilder();
                while (i < p.Length && p[i] is not ('.' or '['))
                {
                    sb.Append(p[i++]);
                }

                segments.Add(new Segment(sb.ToString(), null));
            }
            else
            {
                return null;
            }
        }

        return segments;
    }
}
