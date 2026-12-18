using System.Diagnostics;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Testing;

namespace InferScope.Core.Execution;

/// <summary>A model to run, with the profile it belongs to.</summary>
public sealed record RunTarget(VendorProfile Profile, ModelInfo Model);

/// <summary>Options for a run.</summary>
public sealed class RunOptions
{
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>Per-request timeout; null uses each profile's timeout.</summary>
    public TimeSpan? Timeout { get; set; }

    /// <summary>Assertions evaluated against every result.</summary>
    public IReadOnlyList<AssertionDefinition> Assertions { get; set; } = [];
}

/// <summary>Fans prompts out over models with bounded concurrency, timeouts and cancellation.</summary>
public sealed class RunEngine
{
    /// <summary>Default upper bound for a whole video job (submit, polling and download).</summary>
    public const int DefaultVideoTimeoutSeconds = 900;

    private readonly ProviderRegistry registry;

    public RunEngine(ProviderRegistry registry)
    {
        this.registry = registry;
    }

    /// <summary>Creates a session with one pending result per target (so a UI can render placeholders immediately).</summary>
    public static RunSession CreateSession(IReadOnlyList<RunTarget> targets, PromptDefinition prompt, IEnumerable<AssertionDefinition>? expectations = null)
    {
        var snapshot = prompt.Clone();
        var session = new RunSession
        {
            Name = $"{(string.IsNullOrWhiteSpace(snapshot.Name) ? "Run" : snapshot.Name)} · {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            Prompt = snapshot,
            Expectations = expectations?.ToList() ?? [],
        };
        foreach (var target in targets)
        {
            session.Results.Add(CreatePendingResult(target, snapshot));
        }

        return session;
    }

    public static ExecutionResult CreatePendingResult(RunTarget target, PromptDefinition prompt) => new()
    {
        ProfileId = target.Profile.Id,
        ProfileName = target.Profile.Name,
        ModelId = target.Model.Id,
        ModelDisplayName = target.Model.DisplayName,
        Kind = ExecutionKindResolver.Resolve(target.Model, prompt),
        Status = ResultStatus.Pending,
    };

    /// <summary>Runs all results of <paramref name="session"/>; <paramref name="targets"/> must align with <c>session.Results</c>.</summary>
    public async Task ExecuteSessionAsync(
        RunSession session,
        IReadOnlyList<RunTarget> targets,
        RunOptions options,
        IProgress<ExecutionResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (targets.Count != session.Results.Count)
        {
            throw new ArgumentException("Targets must align with the session's results.", nameof(targets));
        }

        var stopwatch = Stopwatch.StartNew();
        using var gate = new SemaphoreSlim(Math.Max(1, options.MaxConcurrency));
        var tasks = targets.Select((target, index) => RunGatedAsync(gate, target, session.Prompt, session.Results[index], options, progress, cancellationToken));
        await Task.WhenAll(tasks).ConfigureAwait(false);
        session.DurationMs = stopwatch.Elapsed.TotalMilliseconds;
    }

    /// <summary>Convenience: create and execute a session.</summary>
    public async Task<RunSession> RunAsync(
        IReadOnlyList<RunTarget> targets,
        PromptDefinition prompt,
        RunOptions options,
        IProgress<ExecutionResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var session = CreateSession(targets, prompt, options.Assertions);
        await ExecuteSessionAsync(session, targets, options, progress, cancellationToken).ConfigureAwait(false);
        return session;
    }

    internal async Task RunGatedAsync(
        SemaphoreSlim gate,
        RunTarget target,
        PromptDefinition prompt,
        ExecutionResult result,
        RunOptions options,
        IProgress<ExecutionResult>? progress,
        CancellationToken cancellationToken)
    {
        var acquired = false;
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
        }
        catch (OperationCanceledException)
        {
        }

        // A slot released by a cancelled request can be handed to a waiter before the waiter sees the cancellation.
        if (!acquired || cancellationToken.IsCancellationRequested)
        {
            if (acquired)
            {
                gate.Release();
            }

            result.Status = ResultStatus.Cancelled;
            result.Error = "Cancelled before start.";
            progress?.Report(result);
            return;
        }

        try
        {
            await ExecuteOneAsync(target, prompt, result, options.Timeout, options.Assertions, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Executes a single target and fills <paramref name="result"/>. Never throws (except on programmer errors).</summary>
    public async Task ExecuteOneAsync(
        RunTarget target,
        PromptDefinition prompt,
        ExecutionResult result,
        TimeSpan? timeout,
        IReadOnlyList<AssertionDefinition>? assertions,
        IProgress<ExecutionResult>? progress,
        CancellationToken cancellationToken)
    {
        result.Status = ResultStatus.Running;
        result.StartedAt = DateTimeOffset.Now;
        progress?.Report(result);

        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(Math.Max(1, target.Profile.TimeoutSeconds));
        if (result.Kind == ExecutionKind.VideoGeneration)
        {
            // Video jobs run for minutes: the request timeout covers single HTTP calls, this bounds the whole job.
            var videoTimeout = TimeSpan.FromSeconds(Math.Clamp(prompt.VideoTimeoutSeconds ?? DefaultVideoTimeoutSeconds, 1, 7200));
            effectiveTimeout = videoTimeout > effectiveTimeout ? videoTimeout : effectiveTimeout;
            result.JobUpdated = () => progress?.Report(result);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (result.Kind == ExecutionKind.Unsupported)
            {
                throw new ProviderException("This model type cannot be executed (e.g. realtime). Override the execution kind to try anyway.");
            }

            var adapter = registry.Get(target.Profile.ApiStyle);
            if (!adapter.SupportedKinds.Contains(result.Kind))
            {
                throw new ProviderException($"{target.Profile.ApiStyle} endpoints do not support '{result.Kind}'.");
            }

            await adapter.ExecuteAsync(target.Profile, target.Model, prompt, result.Kind, result, timeoutCts.Token).ConfigureAwait(false);
            result.Status = ResultStatus.Succeeded;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result.Status = ResultStatus.Cancelled;
            result.Error = "Cancelled by user.";
        }
        catch (OperationCanceledException)
        {
            result.Status = ResultStatus.Failed;
            result.Error = $"Timed out after {effectiveTimeout.TotalSeconds:0} s.";
        }
        catch (ProviderException ex)
        {
            result.Status = ResultStatus.Failed;
            result.Error = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or KeyNotFoundException)
        {
            result.Status = ResultStatus.Failed;
            result.Error = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            result.JobUpdated = null;
            result.LatencyMs = stopwatch.Elapsed.TotalMilliseconds;
            result.CostUsd = CostEstimator.Estimate(target.Model, result);
            if (assertions is { Count: > 0 })
            {
                result.Assertions = assertions.Select(a => AssertionEvaluator.Evaluate(a, result)).ToList();
            }

            progress?.Report(result);
        }
    }
}
