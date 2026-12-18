using System.Text.RegularExpressions;

namespace InferScope.Core.Util;

public enum DiffKind
{
    Equal,
    Inserted,
    Deleted,
}

public sealed record DiffSegment(DiffKind Kind, string Text);

/// <summary>Word-level diff (LCS) used to compare two model outputs, plus a similarity metric.</summary>
public static partial class TextDiff
{
    private const int MaxTokens = 4000;

    public static IReadOnlyList<DiffSegment> Diff(string? left, string? right)
    {
        var a = Tokenize(left ?? string.Empty);
        var b = Tokenize(right ?? string.Empty);

        if (a.Count > MaxTokens || b.Count > MaxTokens)
        {
            // Too large for the quadratic LCS: fall back to a coarse whole-text diff.
            return string.Equals(left, right, StringComparison.Ordinal)
                ? [new DiffSegment(DiffKind.Equal, left ?? string.Empty)]
                : [new DiffSegment(DiffKind.Deleted, left ?? string.Empty), new DiffSegment(DiffKind.Inserted, right ?? string.Empty)];
        }

        var n = a.Count;
        var m = b.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var segments = new List<DiffSegment>();
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x] == b[y])
            {
                Add(segments, DiffKind.Equal, a[x]);
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                Add(segments, DiffKind.Deleted, a[x++]);
            }
            else
            {
                Add(segments, DiffKind.Inserted, b[y++]);
            }
        }

        while (x < n)
        {
            Add(segments, DiffKind.Deleted, a[x++]);
        }

        while (y < m)
        {
            Add(segments, DiffKind.Inserted, b[y++]);
        }

        return segments;
    }

    private static void Add(List<DiffSegment> segments, DiffKind kind, string text)
    {
        if (segments.Count > 0 && segments[^1].Kind == kind)
        {
            segments[^1] = segments[^1] with { Text = segments[^1].Text + text };
        }
        else
        {
            segments.Add(new DiffSegment(kind, text));
        }
    }

    internal static List<string> Tokenize(string text) => TokenRegex().Matches(text).Select(m => m.Value).ToList();

    [GeneratedRegex(@"\s+|\w+|[^\w\s]", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    /// <summary>Normalised Levenshtein similarity in [0, 1] (1 = identical). Inputs are capped at 5000 chars.</summary>
    public static double Similarity(string? left, string? right, bool ignoreCase = false)
    {
        var a = Normalize(left, ignoreCase);
        var b = Normalize(right, ignoreCase);
        if (a.Length == 0 && b.Length == 0)
        {
            return 1d;
        }

        var distance = Levenshtein(a, b);
        return 1d - ((double)distance / Math.Max(a.Length, b.Length));
    }

    private static string Normalize(string? s, bool ignoreCase)
    {
        var t = (s ?? string.Empty).Trim();
        if (t.Length > 5000)
        {
            t = t[..5000];
        }

        return ignoreCase ? t.ToLowerInvariant() : t;
    }

    public static int Levenshtein(string a, string b)
    {
        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
