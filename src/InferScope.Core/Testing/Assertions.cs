using System.Globalization;
using System.Text.Json.Serialization;

namespace InferScope.Core.Testing;

/// <summary>Kinds of checks that can be applied to an execution result.</summary>
public enum AssertionType
{
    Succeeded,
    Contains,
    NotContains,
    ContainsAll,
    ContainsAny,
    Equals,
    OneOf,
    StartsWith,
    EndsWith,
    Regex,
    NotRegex,
    IsJson,
    JsonPathExists,
    JsonPathEquals,
    MinLength,
    MaxLength,
    MaxLatencyMs,
    MaxCostUsd,
    MaxOutputTokens,
    HttpStatus,
    Similarity,
    HasVideo,
}

/// <summary>What part of the result an assertion inspects.</summary>
public enum AssertionTarget
{
    Output,
    Reasoning,
    RawResponse,
}

/// <summary>A single expectation ("control instance") against a model response.</summary>
public sealed class AssertionDefinition
{
    public AssertionType Type { get; set; } = AssertionType.Contains;

    /// <summary>Primary value (expected text, regex, JSON path, number, ...). Multi-value types use one value per line.</summary>
    public string? Value { get; set; }

    /// <summary>Secondary value (e.g. expected value for <see cref="AssertionType.JsonPathEquals"/>).</summary>
    public string? Value2 { get; set; }

    public bool IgnoreCase { get; set; } = true;

    /// <summary>Threshold in [0,1] for <see cref="AssertionType.Similarity"/> (default 0.8).</summary>
    public double? Threshold { get; set; }

    public AssertionTarget Target { get; set; } = AssertionTarget.Output;

    public string? Description { get; set; }

    [JsonIgnore]
    public string DisplayText => string.IsNullOrWhiteSpace(Description) ? Describe() : Description!;

    public AssertionDefinition Clone() => (AssertionDefinition)MemberwiseClone();

    public string Describe()
    {
        var target = Target switch
        {
            AssertionTarget.Reasoning => "reasoning",
            AssertionTarget.RawResponse => "raw response",
            _ => "output",
        };
        var v = Value ?? string.Empty;
        var cs = IgnoreCase ? string.Empty : " (case-sensitive)";
        return Type switch
        {
            AssertionType.Succeeded => "Request succeeds",
            AssertionType.Contains => $"{target} contains \"{v}\"{cs}",
            AssertionType.NotContains => $"{target} does not contain \"{v}\"{cs}",
            AssertionType.ContainsAll => $"{target} contains all of [{string.Join(", ", Lines(v))}]{cs}",
            AssertionType.ContainsAny => $"{target} contains any of [{string.Join(", ", Lines(v))}]{cs}",
            AssertionType.Equals => $"{target} equals \"{v}\"{cs}",
            AssertionType.OneOf => $"{target} is one of [{string.Join(", ", Lines(v))}]{cs}",
            AssertionType.StartsWith => $"{target} starts with \"{v}\"{cs}",
            AssertionType.EndsWith => $"{target} ends with \"{v}\"{cs}",
            AssertionType.Regex => $"{target} matches /{v}/",
            AssertionType.NotRegex => $"{target} does not match /{v}/",
            AssertionType.IsJson => $"{target} is valid JSON",
            AssertionType.JsonPathExists => $"JSON path {v} exists",
            AssertionType.JsonPathEquals => $"JSON path {v} = \"{Value2}\"",
            AssertionType.MinLength => $"{target} length ≥ {v}",
            AssertionType.MaxLength => $"{target} length ≤ {v}",
            AssertionType.MaxLatencyMs => $"latency ≤ {v} ms",
            AssertionType.MaxCostUsd => $"cost ≤ ${v}",
            AssertionType.MaxOutputTokens => $"output tokens ≤ {v}",
            AssertionType.HttpStatus => $"HTTP status = {v}",
            AssertionType.HasVideo => "returns a video",
            AssertionType.Similarity => $"{target} similarity to reference ≥ {(Threshold ?? 0.8).ToString("0.##", CultureInfo.InvariantCulture)}",
            _ => Type.ToString(),
        };
    }

    internal static IReadOnlyList<string> Lines(string? value) =>
        (value ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>The outcome of evaluating one assertion.</summary>
public sealed class AssertionResult
{
    public string Description { get; set; } = string.Empty;

    public AssertionType Type { get; set; }

    public bool Passed { get; set; }

    public string Message { get; set; } = string.Empty;

    public override string ToString() => $"{(Passed ? "PASS" : "FAIL")} {Description}: {Message}";
}
