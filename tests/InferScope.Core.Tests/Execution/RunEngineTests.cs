using System.Text.RegularExpressions;
using System.Net;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Execution;

public class RunEngineTests
{
    private static (RunEngine Engine, FakeHttpHandler Handler) Create(Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var handler = new FakeHttpHandler(responder);
        return (new RunEngine(ProviderRegistry.CreateDefault(TestData.Secrets(), handler)), handler);
    }

    private static (RunEngine Engine, FakeHttpHandler Handler) Create(Func<RecordedRequest, HttpResponseMessage> responder) =>
        Create((r, _) => Task.FromResult(responder(r)));

    private static List<RunTarget> Targets(int count, VendorProfile? profile = null, ModelCapability caps = ModelCapability.Chat)
    {
        profile ??= TestData.Profile();
        return Enumerable.Range(1, count).Select(i => new RunTarget(profile, TestData.Model($"model-{i}", caps, profile))).ToList();
    }

    [Fact]
    public async Task Run_Succeeds_AndFillsMetrics()
    {
        var (engine, _) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("hello world", 100, 50)));
        var profile = TestData.Profile();
        var model = TestData.Model("gpt-4o", ModelCapability.Chat, profile);
        model.DisplayName = "GPT-4o";
        model.InputPricePerMTok = 2.5m;
        model.OutputPricePerMTok = 10m;
        var prompt = new PromptDefinition { Name = "Greeting", UserPrompt = "hi" };
        var options = new RunOptions
        {
            Assertions = [new AssertionDefinition { Type = AssertionType.Contains, Value = "HELLO" }, new AssertionDefinition { Type = AssertionType.Contains, Value = "bye" }],
        };

        var session = await engine.RunAsync([new RunTarget(profile, model)], prompt, options);

        var r = Assert.Single(session.Results);
        Assert.Equal(ResultStatus.Succeeded, r.Status);
        Assert.Equal("hello world", r.Text);
        Assert.Equal("p1", r.ProfileId);
        Assert.Equal("TestVendor", r.ProfileName);
        Assert.Equal("gpt-4o", r.ModelId);
        Assert.Equal("GPT-4o", r.ModelName);
        Assert.Equal(ExecutionKind.Chat, r.Kind);
        Assert.NotNull(r.StartedAt);
        Assert.True(r.LatencyMs > 0);
        Assert.Equal(0.00075m, r.CostUsd); // 100 * 2.5/1M + 50 * 10/1M
        Assert.Equal(2, r.Assertions.Count);
        Assert.Equal(1, r.AssertionsPassed);
        Assert.False(r.AllAssertionsPassed);
        Assert.StartsWith("Greeting · ", session.Name);
        Assert.Equal(2, session.Expectations.Count);
        Assert.NotNull(session.DurationMs);
        Assert.NotSame(prompt, session.Prompt);
        Assert.Equal("hi", session.Prompt.UserPrompt);
    }

    [Fact]
    public async Task ConcurrencyLimit_IsHonoured()
    {
        var (engine, handler) = Create(async (_, ct) =>
        {
            await Task.Delay(80, ct);
            return FakeHttpHandler.Json(TestData.ChatJson("ok"));
        });
        var targets = Targets(9);

        var session = await engine.RunAsync(targets, new PromptDefinition { UserPrompt = "x" }, new RunOptions { MaxConcurrency = 3 });

        Assert.All(session.Results, r => Assert.Equal(ResultStatus.Succeeded, r.Status));
        Assert.Equal(9, handler.Requests.Count);
        Assert.InRange(handler.MaxInFlight, 2, 3);
    }

    [Fact]
    public async Task ConcurrencyBelowOne_IsTreatedAsSequential()
    {
        var (engine, handler) = Create(async (_, ct) =>
        {
            await Task.Delay(20, ct);
            return FakeHttpHandler.Json(TestData.ChatJson("ok"));
        });

        await engine.RunAsync(Targets(3), new PromptDefinition(), new RunOptions { MaxConcurrency = 0 });

        Assert.Equal(1, handler.MaxInFlight);
    }

    [Fact]
    public async Task PerRequestTimeout_FailsWithTimedOut()
    {
        var (engine, _) = Create(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Json(TestData.ChatJson("late"));
        });

        var session = await engine.RunAsync(Targets(1), new PromptDefinition(), new RunOptions { Timeout = TimeSpan.FromMilliseconds(100) });

        var r = Assert.Single(session.Results);
        Assert.Equal(ResultStatus.Failed, r.Status);
        Assert.StartsWith("Timed out after", r.Error);
        Assert.Equal("Request was cancelled or timed out.", r.Exchanges[0].Error);
        Assert.True(r.LatencyMs >= 90);
    }

    [Fact]
    public async Task ProfileTimeout_IsUsedWhenNoOptionTimeout()
    {
        var (engine, _) = Create(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Json(TestData.ChatJson("late"));
        });
        var profile = TestData.Profile();
        profile.TimeoutSeconds = 0; // clamped to 1 s

        var session = await engine.RunAsync(Targets(1, profile), new PromptDefinition(), new RunOptions());

        Assert.Equal("Timed out after 1 s.", session.Results[0].Error);
    }

    [Fact]
    public async Task UserCancellation_MarksRunningAndQueuedResultsCancelled()
    {
        var started = new TaskCompletionSource();
        var (engine, _) = Create(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Json(TestData.ChatJson("late"));
        });
        using var cts = new CancellationTokenSource();
        var targets = Targets(3);
        var session = RunEngine.CreateSession(targets, new PromptDefinition { Name = " " });

        var run = engine.ExecuteSessionAsync(session, targets, new RunOptions { MaxConcurrency = 1 }, null, cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        await run;

        Assert.All(session.Results, r => Assert.Equal(ResultStatus.Cancelled, r.Status));
        Assert.Equal(1, session.Results.Count(r => r.Error == "Cancelled by user."));
        Assert.Equal(2, session.Results.Count(r => r.Error == "Cancelled before start."));
        Assert.StartsWith("Run · ", session.Name);
    }

    [Fact]
    public async Task UnsupportedKind_Fails()
    {
        var (engine, handler) = Create(FakeHttpHandler.NoRoute);

        var session = await engine.RunAsync(Targets(1, caps: ModelCapability.Realtime), new PromptDefinition(), new RunOptions());

        var r = session.Results[0];
        Assert.Equal(ExecutionKind.Unsupported, r.Kind);
        Assert.Equal(ResultStatus.Failed, r.Status);
        Assert.Contains("cannot be executed", r.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task KindNotSupportedByAdapter_Fails()
    {
        var (engine, _) = Create(FakeHttpHandler.NoRoute);
        var profile = TestData.Profile(ApiStyle.Anthropic);

        var session = await engine.RunAsync(Targets(1, profile), new PromptDefinition { KindOverride = ExecutionKind.Embedding }, new RunOptions());

        Assert.Equal(ExecutionKind.Embedding, session.Results[0].Kind);
        Assert.Equal("Anthropic endpoints do not support 'Embedding'.", session.Results[0].Error);
    }

    [Fact]
    public async Task MissingAdapter_FailsWithTypeName()
    {
        var handler = new FakeHttpHandler(FakeHttpHandler.NoRoute);
        var registry = new ProviderRegistry([new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets())]);
        var engine = new RunEngine(registry);

        var session = await engine.RunAsync(Targets(1, TestData.Profile(ApiStyle.Anthropic)), new PromptDefinition(), new RunOptions());

        Assert.StartsWith("NotSupportedException:", session.Results[0].Error);
        Assert.Single(registry.Adapters);
    }

    [Fact]
    public async Task HttpErrorAndTransportError_AreFailures_WithAssertionsStillEvaluated()
    {
        var calls = 0;
        var (engine, _) = Create(r => Interlocked.Increment(ref calls) == 1
            ? FakeHttpHandler.Json("""{"error":{"message":"quota exceeded"}}""", HttpStatusCode.TooManyRequests)
            : throw new HttpRequestException("reset by peer"));
        var options = new RunOptions
        {
            MaxConcurrency = 1,
            Assertions = [new AssertionDefinition { Type = AssertionType.HttpStatus, Value = "429" }, new AssertionDefinition { Type = AssertionType.Succeeded }],
        };

        var session = await engine.RunAsync(Targets(2), new PromptDefinition(), options);

        var http = session.Results[0];
        Assert.Equal(ResultStatus.Failed, http.Status);
        Assert.Contains("quota exceeded", http.Error);
        Assert.True(http.Assertions[0].Passed);
        Assert.False(http.Assertions[1].Passed);

        var transport = session.Results[1];
        Assert.Equal("HttpRequestException: reset by peer", transport.Error);
        Assert.False(transport.Assertions[0].Passed);
    }

    [Fact]
    public async Task MissingImageFile_FailsGracefully()
    {
        var (engine, _) = Create(FakeHttpHandler.NoRoute);

        var session = await engine.RunAsync(Targets(1), new PromptDefinition { ImagePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png") }, new RunOptions());

        Assert.Equal(ResultStatus.Failed, session.Results[0].Status);
        Assert.StartsWith("FileNotFoundException:", session.Results[0].Error);
    }

    [Fact]
    public async Task ProgressReportsRunningThenFinished()
    {
        var (engine, _) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("ok")));
        var statuses = new List<ResultStatus>();
        var progress = new SyncProgress<ExecutionResult>(r => statuses.Add(r.Status));

        await engine.RunAsync(Targets(2), new PromptDefinition(), new RunOptions { MaxConcurrency = 1 }, progress);

        Assert.Equal(4, progress.Items.Count);
        Assert.Equal(new[] { ResultStatus.Running, ResultStatus.Succeeded, ResultStatus.Running, ResultStatus.Succeeded }, statuses);
    }

    [Fact]
    public async Task ExecuteSession_TargetsMustAlign()
    {
        var (engine, _) = Create(FakeHttpHandler.NoRoute);
        var session = RunEngine.CreateSession(Targets(2), new PromptDefinition());

        await Assert.ThrowsAsync<ArgumentException>(() => engine.ExecuteSessionAsync(session, Targets(1), new RunOptions()));
    }

    [Fact]
    public void CreateSession_CreatesPendingResultsWithResolvedKinds()
    {
        var profile = TestData.Profile();
        var targets = new List<RunTarget>
        {
            new(profile, TestData.Model("chat", ModelCapability.Chat)),
            new(profile, TestData.Model("tts", ModelCapability.TextToSpeech)),
        };

        var session = RunEngine.CreateSession(targets, new PromptDefinition { Name = "N" }, [new AssertionDefinition()]);

        Assert.Equal(new[] { ExecutionKind.Chat, ExecutionKind.TextToSpeech }, session.Results.Select(r => r.Kind));
        Assert.All(session.Results, r => Assert.Equal(ResultStatus.Pending, r.Status));
        Assert.Single(session.Expectations);
        Assert.Equal(session.Name, session.ToString());
    }

    // ---------------- CostEstimator ----------------

    [Fact]
    public void CostEstimator_ReportedCostWins()
    {
        var result = new ExecutionResult { ReportedCostUsd = 0.5m };
        result.Usage.InputTokens = 1_000_000;

        Assert.Equal(0.5m, CostEstimator.Estimate(new ModelInfo { InputPricePerMTok = 100m }, result));
        Assert.Equal(0.5m, CostEstimator.Estimate(null, result));
    }

    [Fact]
    public void CostEstimator_UnknownPricesOrUsage_IsNull()
    {
        var withUsage = new ExecutionResult();
        withUsage.Usage.InputTokens = 10;

        Assert.Null(CostEstimator.Estimate(null, withUsage));
        Assert.Null(CostEstimator.Estimate(new ModelInfo(), withUsage));
        Assert.Null(CostEstimator.Estimate(new ModelInfo { InputPricePerMTok = 1m }, new ExecutionResult()));
    }

    [Fact]
    public void CostEstimator_PartialData_AndRounding()
    {
        var result = new ExecutionResult();
        result.Usage.OutputTokens = 3;

        Assert.Equal(0.00003m, CostEstimator.Estimate(new ModelInfo { OutputPricePerMTok = 10m }, result));
        Assert.Equal(0m, CostEstimator.Estimate(new ModelInfo { InputPricePerMTok = 10m }, result));

        result.Usage.OutputTokens = 1;
        Assert.Equal(0.00000001m, CostEstimator.Estimate(new ModelInfo { OutputPricePerMTok = 0.0123m }, result));
    }

    // ---------------- ProviderRegistry / CatalogService ----------------

    [Fact]
    public void Registry_DefaultHasBothAdapters()
    {
        var registry = ProviderRegistry.CreateDefault(TestData.Secrets());

        Assert.IsType<OpenAICompatibleAdapter>(registry.Get(ApiStyle.OpenAICompatible));
        Assert.IsType<AnthropicAdapter>(registry.Get(ApiStyle.Anthropic));
        Assert.Equal(2, registry.Adapters.Count);
        using var handler = ProviderRegistry.CreateDefaultHandler();
        Assert.IsType<SocketsHttpHandler>(handler);
    }

    [Fact]
    public void Registry_UnknownStyle_Throws()
    {
        var registry = new ProviderRegistry([]);

        Assert.Throws<NotSupportedException>(() => registry.Get(ApiStyle.Anthropic));
    }

    [Fact]
    public async Task Registry_DefaultClientSendsUserAgent()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"data":[]}"""));
        var registry = ProviderRegistry.CreateDefault(TestData.Secrets(), handler);

        await registry.Get(ApiStyle.OpenAICompatible).ListModelsAsync(TestData.Profile(), CancellationToken.None);

        Assert.Matches($@"^InferScope/{Regex.Escape(ProviderRegistry.ProductVersion)}\b", handler.Requests[0].Header("User-Agent"));
        Assert.Matches(@"^\d+\.\d+\.\d+", ProviderRegistry.ProductVersion);
    }

    [Fact]
    public async Task CatalogService_RefreshesEnabledProfilesInParallel()
    {
        var handler = new FakeHttpHandler(r => r.Uri.Host switch
        {
            "a.test.local" => FakeHttpHandler.Json("""{"data":[{"id":"gpt-4o"}]}"""),
            "b.test.local" => FakeHttpHandler.Json("""{"data":[{"type":"model","id":"claude-x"}],"has_more":false}"""),
            _ => FakeHttpHandler.NoRoute(r),
        });
        var service = new CatalogService(ProviderRegistry.CreateDefault(TestData.Secrets(), handler));
        var a = new VendorProfile { Id = "a", Name = "A", BaseUrl = "https://a.test.local/v1" };
        var b = new VendorProfile { Id = "b", Name = "B", BaseUrl = "https://b.test.local/v1", ApiStyle = ApiStyle.Anthropic };
        var disabled = new VendorProfile { Id = "c", Name = "C", BaseUrl = "https://c.test.local/v1", Enabled = false };
        var progress = new SyncProgress<CatalogRefreshResult>();

        var results = await service.RefreshAsync([a, b, disabled], progress);

        Assert.Equal(2, results.Count);
        Assert.Equal(2, progress.Items.Count);
        Assert.Equal("gpt-4o", results.Single(r => r.Profile == a).Result.Models.Single().Id);
        Assert.Equal("claude-x", results.Single(r => r.Profile == b).Result.Models.Single().Id);
        Assert.DoesNotContain(handler.Requests, r => r.Uri.Host == "c.test.local");
    }

    [Fact]
    public async Task CatalogService_UserCancellation_Propagates()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Json("{}");
        });
        var service = new CatalogService(ProviderRegistry.CreateDefault(TestData.Secrets(), handler));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListAsync(TestData.Profile(), cts.Token));
    }
}
