using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.Core.Testing;

/// <summary>Evaluates <see cref="AssertionDefinition"/>s against <see cref="ExecutionResult"/>s.</summary>
public static class AssertionEvaluator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    public static AssertionResult Evaluate(AssertionDefinition assertion, ExecutionResult result)
    {
        var outcome = new AssertionResult { Description = assertion.DisplayText, Type = assertion.Type };
        try
        {
            (outcome.Passed, outcome.Message) = EvaluateCore(assertion, result);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException or FormatException or JsonException)
        {
            outcome.Passed = false;
            outcome.Message = $"Assertion error: {ex.Message}";
        }

        return outcome;
    }

    private static (bool, string) EvaluateCore(AssertionDefinition a, ExecutionResult r)
    {
        var comparison = a.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var text = SelectText(a.Target, r);
        var value = a.Value ?? string.Empty;

        // Content assertions on a failed request fail with the error as explanation.
        if (a.Type is not (AssertionType.Succeeded or AssertionType.HttpStatus or AssertionType.MaxLatencyMs) && r.Status != ResultStatus.Succeeded && text.Length == 0)
        {
            return (false, $"No output: {r.Error ?? r.Status.ToString()}");
        }

        switch (a.Type)
        {
            case AssertionType.Succeeded:
                return r.Status == ResultStatus.Succeeded ? (true, "Succeeded") : (false, r.Error ?? r.Status.ToString());

            case AssertionType.HasVideo:
                return r.Video?.Base64Data is { Length: > 0 }
                    ? (true, string.Create(CultureInfo.InvariantCulture, $"{r.Video.MimeType}, {r.Video.ByteLength:N0} bytes"))
                    : (false, "No video in the result");

            case AssertionType.Contains:
                return text.Contains(value, comparison) ? (true, "Found") : (false, $"Not found in: {Snippet(text)}");

            case AssertionType.NotContains:
                {
                    if (string.IsNullOrEmpty(value))
                    {
                        return (false, "No value configured");
                    }

                    var index = text.IndexOf(value, comparison);
                    return index < 0 ? (true, "Not present") : (false, $"Found at position {index}: {Snippet(text, index)}");
                }

            case AssertionType.ContainsAll:
                {
                    var missing = AssertionDefinition.Lines(value).Where(v => !text.Contains(v, comparison)).ToList();
                    return missing.Count == 0 ? (true, "All found") : (false, $"Missing: {string.Join(", ", missing)}");
                }

            case AssertionType.ContainsAny:
                {
                    var found = AssertionDefinition.Lines(value).FirstOrDefault(v => text.Contains(v, comparison));
                    return found is not null ? (true, $"Found \"{found}\"") : (false, $"None found in: {Snippet(text)}");
                }

            case AssertionType.Equals:
                return string.Equals(text.Trim(), value.Trim(), comparison) ? (true, "Equal") : (false, $"Actual: {Snippet(text)}");

            case AssertionType.OneOf:
                {
                    var actual = text.Trim();
                    return AssertionDefinition.Lines(value).Any(v => string.Equals(actual, v, comparison))
                        ? (true, $"\"{Snippet(actual)}\" is allowed")
                        : (false, $"Actual: {Snippet(actual)}");
                }

            case AssertionType.StartsWith:
                return text.TrimStart().StartsWith(value, comparison) ? (true, "Matches") : (false, $"Actual start: {Snippet(text)}");

            case AssertionType.EndsWith:
                return text.TrimEnd().EndsWith(value, comparison) ? (true, "Matches") : (false, $"Actual end: …{Tail(text)}");

            case AssertionType.Regex:
                {
                    var match = Regex.Match(text, value, RegexOptionsFor(a), RegexTimeout);
                    return match.Success ? (true, $"Matched \"{Snippet(match.Value)}\"") : (false, $"No match in: {Snippet(text)}");
                }

            case AssertionType.NotRegex:
                {
                    var match = Regex.Match(text, value, RegexOptionsFor(a), RegexTimeout);
                    return !match.Success ? (true, "No match") : (false, $"Matched \"{Snippet(match.Value)}\"");
                }

            case AssertionType.IsJson:
                return JsonExtractor.TryExtract(text, out _) ? (true, "Valid JSON") : (false, $"Not valid JSON: {Snippet(text)}");

            case AssertionType.JsonPathExists:
                {
                    if (!JsonExtractor.TryExtract(text, out var json))
                    {
                        return (false, "Output is not valid JSON");
                    }

                    using var doc = JsonDocument.Parse(json!);
                    return JsonPathLite.TrySelect(doc.RootElement, value, out _) ? (true, "Path exists") : (false, $"Path {value} not found");
                }

            case AssertionType.JsonPathEquals:
                {
                    if (!JsonExtractor.TryExtract(text, out var json))
                    {
                        return (false, "Output is not valid JSON");
                    }

                    using var doc = JsonDocument.Parse(json!);
                    if (!JsonPathLite.TrySelect(doc.RootElement, value, out var element))
                    {
                        return (false, $"Path {value} not found");
                    }

                    var actual = JsonPathLite.ToComparableString(element);
                    return ValuesEqual(actual, a.Value2 ?? string.Empty, comparison)
                        ? (true, $"{value} = {actual}")
                        : (false, $"{value} = {actual}, expected {a.Value2}");
                }

            case AssertionType.MinLength:
                {
                    var min = ParseInt(value);
                    return text.Length >= min ? (true, $"Length {text.Length}") : (false, $"Length {text.Length} < {min}");
                }

            case AssertionType.MaxLength:
                {
                    var max = ParseInt(value);
                    return text.Length <= max ? (true, $"Length {text.Length}") : (false, $"Length {text.Length} > {max}");
                }

            case AssertionType.MaxLatencyMs:
                {
                    var max = ParseDouble(value);
                    var latency = r.LatencyMs ?? double.MaxValue;
                    return latency <= max ? (true, $"{latency:0} ms") : (false, $"{latency:0} ms > {max:0} ms");
                }

            case AssertionType.MaxCostUsd:
                {
                    var max = (decimal)ParseDouble(value);
                    return r.CostUsd is null
                        ? (false, "Cost unknown (no pricing or usage data)")
                        : r.CostUsd <= max ? (true, $"${r.CostUsd:0.######}") : (false, $"${r.CostUsd:0.######} > ${max}");
                }

            case AssertionType.MaxOutputTokens:
                {
                    var max = ParseInt(value);
                    return r.Usage.OutputTokens is null
                        ? (false, "Output tokens unknown")
                        : r.Usage.OutputTokens <= max ? (true, $"{r.Usage.OutputTokens} tokens") : (false, $"{r.Usage.OutputTokens} > {max} tokens");
                }

            case AssertionType.HttpStatus:
                {
                    var expected = ParseInt(value);
                    var actual = r.LastExchange?.StatusCode;
                    return actual == expected ? (true, $"HTTP {actual}") : (false, $"HTTP {actual?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
                }

            case AssertionType.Similarity:
                {
                    var threshold = a.Threshold ?? 0.8;
                    var similarity = TextDiff.Similarity(text, value, a.IgnoreCase);
                    return similarity >= threshold
                        ? (true, $"Similarity {similarity:0.000}")
                        : (false, $"Similarity {similarity:0.000} < {threshold:0.000}");
                }

            default:
                return (false, $"Unknown assertion type {a.Type}");
        }
    }

    internal static string SelectText(AssertionTarget target, ExecutionResult r) => target switch
    {
        AssertionTarget.Reasoning => r.ReasoningText ?? string.Empty,
        AssertionTarget.RawResponse => r.LastExchange?.ResponseBody ?? string.Empty,
        _ => r.Text ?? string.Empty,
    };

    private static RegexOptions RegexOptionsFor(AssertionDefinition a) =>
        (a.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.Multiline | RegexOptions.CultureInvariant;

    private static bool ValuesEqual(string actual, string expected, StringComparison comparison)
    {
        if (double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var e))
        {
            return Math.Abs(a - e) < 1e-9;
        }

        return string.Equals(actual.Trim(), expected.Trim(), comparison);
    }

    private static int ParseInt(string value) =>
        int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
            ? i
            : throw new FormatException($"'{value}' is not a whole number.");

    private static double ParseDouble(string value) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : throw new FormatException($"'{value}' is not a number.");

    private static string Snippet(string text, int start = 0)
    {
        var s = text.ReplaceLineEndings(" ");
        start = Math.Clamp(start - 20, 0, Math.Max(0, s.Length - 1));
        var len = Math.Min(80, s.Length - start);
        return len <= 0 ? "(empty)" : (start > 0 ? "…" : string.Empty) + s.Substring(start, len) + (start + len < s.Length ? "…" : string.Empty);
    }

    private static string Tail(string text)
    {
        var s = text.TrimEnd().ReplaceLineEndings(" ");
        return s.Length <= 60 ? s : s[^60..];
    }
}
