using System.Text.Json.Serialization;
using InferScope.Core.Models;

namespace InferScope.Core.Testing;

/// <summary>A prompt with expectations.</summary>
public sealed class TestCase
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New test case";

    public bool Enabled { get; set; } = true;

    public PromptDefinition Prompt { get; set; } = new();

    public List<AssertionDefinition> Assertions { get; set; } = [new() { Type = AssertionType.Succeeded }];

    public override string ToString() => Name;
}

/// <summary>A collection of test cases run against a set of target models ("control instance").</summary>
public sealed class TestSuite
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New test suite";

    public string? Description { get; set; }

    public List<TestCase> Cases { get; set; } = [];

    public List<ModelReference> Targets { get; set; } = [];

    /// <summary>How often each case runs per model (detects flaky behaviour).</summary>
    public int Repetitions { get; set; } = 1;

    public int MaxConcurrency { get; set; } = 4;

    public int? TimeoutSeconds { get; set; }

    public override string ToString() => Name;
}

/// <summary>One cell of a suite run: a case run once against one model.</summary>
public sealed class SuiteEntry
{
    public string CaseId { get; set; } = string.Empty;

    public string CaseName { get; set; } = string.Empty;

    public int Iteration { get; set; } = 1;

    public ExecutionResult Result { get; set; } = new();

    [JsonIgnore]
    public bool Passed => Result.Status == ResultStatus.Succeeded && Result.AllAssertionsPassed;
}

/// <summary>Outcome of running a <see cref="TestSuite"/>.</summary>
public sealed class SuiteRunResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string SuiteId { get; set; } = string.Empty;

    public string SuiteName { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;

    public double? DurationMs { get; set; }

    public List<SuiteEntry> Entries { get; set; } = [];

    /// <summary>Targets that could not be resolved (missing profile).</summary>
    public List<string> Warnings { get; set; } = [];

    [JsonIgnore]
    public int Total => Entries.Count;

    [JsonIgnore]
    public int PassedCount => Entries.Count(e => e.Passed);

    [JsonIgnore]
    public int FailedCount => Total - PassedCount;

    [JsonIgnore]
    public double PassRate => Total == 0 ? 0 : (double)PassedCount / Total;

    [JsonIgnore]
    public bool AllPassed => Total > 0 && FailedCount == 0;

    /// <summary>Distinct model keys in first-seen order.</summary>
    public IReadOnlyList<(string Key, string Label)> Models() =>
        Entries.Select(e => (e.Result.ModelKey, $"{e.Result.ProfileName} / {e.Result.ModelName}"))
            .DistinctBy(m => m.ModelKey)
            .ToList();

    /// <summary>Distinct cases in first-seen order.</summary>
    public IReadOnlyList<(string Id, string Name)> Cases() =>
        Entries.Select(e => (e.CaseId, e.CaseName)).DistinctBy(c => c.CaseId).ToList();
}

/// <summary>Progress notification during a suite run.</summary>
public sealed record SuiteProgress(int Completed, int Total, SuiteEntry? Entry);
