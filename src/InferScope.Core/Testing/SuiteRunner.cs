using System.Diagnostics;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Providers;

namespace InferScope.Core.Testing;

/// <summary>Runs test suites: every enabled case × every target × repetitions.</summary>
public sealed class SuiteRunner
{
    private readonly RunEngine engine;

    public SuiteRunner(RunEngine engine)
    {
        this.engine = engine;
    }

    /// <summary>Resolves suite targets against known profiles/models; unknown models are synthesised from their id.</summary>
    public static List<RunTarget> ResolveTargets(
        TestSuite suite,
        IReadOnlyList<VendorProfile> profiles,
        IReadOnlyList<ModelInfo>? knownModels,
        ICollection<string>? warnings = null)
    {
        var targets = new List<RunTarget>();
        foreach (var reference in suite.Targets)
        {
            var profile = profiles.FirstOrDefault(p => p.Id == reference.ProfileId) ??
                          profiles.FirstOrDefault(p => string.Equals(p.Name, reference.ProfileName, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                warnings?.Add($"Profile '{reference.ProfileName}' ({reference.ProfileId}) for model '{reference.ModelId}' was not found; target skipped.");
                continue;
            }

            var model = knownModels?.FirstOrDefault(m => m.ProfileId == profile.Id && string.Equals(m.Id, reference.ModelId, StringComparison.Ordinal));
            if (model is null)
            {
                var detection = CapabilityDetector.Detect(null, reference.ModelId);
                model = new ModelInfo
                {
                    ProfileId = profile.Id,
                    ProfileName = profile.Name,
                    Id = reference.ModelId,
                    Capabilities = detection.Capabilities | (profile.ApiStyle == ApiStyle.Anthropic ? ModelCapability.Chat : ModelCapability.None),
                };
            }

            targets.Add(new RunTarget(profile, model));
        }

        return targets;
    }

    public async Task<SuiteRunResult> RunAsync(
        TestSuite suite,
        IReadOnlyList<VendorProfile> profiles,
        IReadOnlyList<ModelInfo>? knownModels = null,
        IProgress<SuiteProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var run = new SuiteRunResult { SuiteId = suite.Id, SuiteName = suite.Name };
        var targets = ResolveTargets(suite, profiles, knownModels, run.Warnings);
        var cases = suite.Cases.Where(c => c.Enabled).ToList();
        var repetitions = Math.Max(1, suite.Repetitions);
        var timeout = suite.TimeoutSeconds is > 0 ? TimeSpan.FromSeconds(suite.TimeoutSeconds.Value) : (TimeSpan?)null;

        var work = new List<(TestCase Case, RunTarget Target, SuiteEntry Entry)>();
        foreach (var testCase in cases)
        {
            foreach (var target in targets)
            {
                for (var i = 1; i <= repetitions; i++)
                {
                    var entry = new SuiteEntry
                    {
                        CaseId = testCase.Id,
                        CaseName = testCase.Name,
                        Iteration = i,
                        Result = RunEngine.CreatePendingResult(target, testCase.Prompt),
                    };
                    run.Entries.Add(entry);
                    work.Add((testCase, target, entry));
                }
            }
        }

        var completed = 0;
        progress?.Report(new SuiteProgress(0, work.Count, null));
        var stopwatch = Stopwatch.StartNew();
        using var gate = new SemaphoreSlim(Math.Max(1, suite.MaxConcurrency));

        var tasks = work.Select(async item =>
        {
            var options = new RunOptions { Timeout = timeout, Assertions = item.Case.Assertions };
            await engine.RunGatedAsync(gate, item.Target, item.Case.Prompt, item.Entry.Result, options, null, cancellationToken).ConfigureAwait(false);
            var done = Interlocked.Increment(ref completed);
            progress?.Report(new SuiteProgress(done, work.Count, item.Entry));
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        run.DurationMs = stopwatch.Elapsed.TotalMilliseconds;
        return run;
    }
}
