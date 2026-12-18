using System.Net;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Reporting;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Providers;

public class VideoGenerationTests
{
    private static readonly byte[] FakeMp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 1, 2, 3, 4];

    private static (OpenAICompatibleAdapter Adapter, FakeHttpHandler Handler, List<TimeSpan> Delays) Create(Func<RecordedRequest, HttpResponseMessage> responder)
    {
        var handler = new FakeHttpHandler(responder);
        var delays = new List<TimeSpan>();
        var adapter = new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets())
        {
            PollDelay = (d, ct) =>
            {
                delays.Add(d);
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
        };
        return (adapter, handler, delays);
    }

    private static async Task<ExecutionResult> RunAsync(OpenAICompatibleAdapter adapter, PromptDefinition prompt, VendorProfile? profile = null, CancellationToken ct = default)
    {
        var result = new ExecutionResult { Kind = ExecutionKind.VideoGeneration };
        await adapter.ExecuteAsync(profile ?? TestData.Profile(), TestData.Model("vid-1", ModelCapability.VideoGeneration), prompt, ExecutionKind.VideoGeneration, result, ct);
        return result;
    }

    // ---------------- OpenRouter dialect ----------------

    [Fact]
    public async Task OpenRouterDialect_SubmitsPollsAndDownloads()
    {
        var polls = 0;
        var (adapter, handler, delays) = Create(r => (r.Method.Method, r.Path) switch
        {
            ("POST", "/v1/videos") => FakeHttpHandler.Json("""{"id":"job1","polling_url":"https://api.test.local/v1/videos/job1","status":"pending"}""", HttpStatusCode.Accepted),
            ("GET", "/v1/videos/job1") => ++polls < 3
                ? FakeHttpHandler.Json("""{"id":"job1","status":"in_progress"}""", HttpStatusCode.Accepted)
                : FakeHttpHandler.Json("""{"id":"job1","status":"completed","unsigned_urls":["https://api.test.local/v1/videos/job1/content?index=0"],"urls":["https://cdn.test.local/signed.mp4"],"usage":{"cost":0.42}}"""),
            ("GET", "/v1/videos/job1/content") => FakeHttpHandler.Bytes(FakeMp4, "video/mp4"),
            _ => FakeHttpHandler.NoRoute(r),
        });
        var updates = 0;
        var result = new ExecutionResult { Kind = ExecutionKind.VideoGeneration, JobUpdated = () => updates++ };
        var prompt = new PromptDefinition { UserPrompt = "a red fox in snow", VideoDurationSeconds = 5, VideoResolution = "720p", VideoAspectRatio = "16:9", VideoGenerateAudio = false };

        await adapter.ExecuteAsync(TestData.Profile(), TestData.Model("google/veo-3.1"), prompt, ExecutionKind.VideoGeneration, result, CancellationToken.None);

        var body = handler.Requests[0].JsonBody;
        Assert.Equal("google/veo-3.1", (string?)body["model"]);
        Assert.Equal("a red fox in snow", (string?)body["prompt"]);
        Assert.Equal(5, (int?)body["duration"]);
        Assert.Equal("720p", (string?)body["resolution"]);
        Assert.Equal("16:9", (string?)body["aspect_ratio"]);
        Assert.False((bool?)body["generate_audio"]);
        Assert.Null(body["max_cost"]);

        Assert.Equal(FakeMp4, result.Video!.GetBytes());
        Assert.Equal("video/mp4", result.Video.MimeType);
        Assert.Equal(0.42m, result.ReportedCostUsd);
        Assert.Equal("job1", result.JobId);
        Assert.Equal("completed", result.JobStatus);
        Assert.Equal(1d, result.JobProgress);
        Assert.Equal("completed", result.FinishReason);
        Assert.StartsWith("Generated video: video/mp4", result.Text);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)], delays);
        Assert.Equal(4, updates); // submit + 3 polls
        Assert.Equal(5, result.Exchanges.Count); // POST, 3 polls, download

        // The unsigned URL is on the vendor origin, so it carries the key.
        Assert.Equal($"Bearer {TestData.ApiKey}", handler.Requests[^1].Header("Authorization"));
    }

    [Fact]
    public async Task SignedUrlOnOtherOrigin_NeverReceivesTheKey()
    {
        var (adapter, handler, _) = Create(r => r.Uri.Host == "cdn.test.local"
            ? FakeHttpHandler.Bytes(FakeMp4, "video/mp4")
            : FakeHttpHandler.Json("""{"id":"j","status":"completed","urls":["https://cdn.test.local/signed.mp4?sig=abc"]}"""));

        var result = await RunAsync(adapter, new PromptDefinition { UserPrompt = "x" });

        Assert.NotNull(result.Video);
        var download = handler.Requests.Single(r => r.Uri.Host == "cdn.test.local");
        Assert.Null(download.Header("Authorization"));
    }

    // ---------------- MartLLM dialect ----------------

    [Fact]
    public async Task MartLlmDialect_UsesProfilePath_PollUrl_Results_AndCostUsd()
    {
        var polls = 0;
        var (adapter, handler, _) = Create(r => (r.Method.Method, r.Path) switch
        {
            ("POST", "/v1/video/generations") => FakeHttpHandler.Json(
                """{"id":"mj_1","object":"media.job","kind":"video","status":"queued","estimated_cost_usd":0.11,"poll_url":"/v1/video/generations/mj_1","cancel_url":"/v1/video/generations/mj_1","expected_seconds":106}""",
                HttpStatusCode.Accepted),
            ("GET", "/v1/video/generations/mj_1") => ++polls == 1
                ? FakeHttpHandler.Json("""{"id":"mj_1","status":"running","progress":0.4}""", HttpStatusCode.Accepted)
                : FakeHttpHandler.Json("""{"id":"mj_1","status":"succeeded","results":[{"artifact_index":0,"url":"https://api.test.local/v1/media/artifacts/mj_1/0","content_type":"video/mp4","duration_seconds":5,"width":1280,"height":720}],"usage":{"cost_usd":0.1133}}"""),
            ("GET", "/v1/media/artifacts/mj_1/0") => FakeHttpHandler.Bytes(FakeMp4, "application/octet-stream"),
            _ => FakeHttpHandler.NoRoute(r),
        });
        var profile = VendorPresets.Find("martllm")!.CreateProfile();
        profile.BaseUrl = TestData.BaseUrl;
        profile.ApiKey = TestData.ApiKey;
        var progressSeen = new List<double?>();
        var result = new ExecutionResult { Kind = ExecutionKind.VideoGeneration };
        result.JobUpdated = () => progressSeen.Add(result.JobProgress);

        await adapter.ExecuteAsync(profile, TestData.Model("vidu/viduq3-turbo"), new PromptDefinition { UserPrompt = "x", VideoMaxCostUsd = 0.5m }, ExecutionKind.VideoGeneration, result, CancellationToken.None);

        Assert.Equal(0.5m, (decimal?)handler.Requests[0].JsonBody["max_cost"]);
        Assert.Equal(0.1133m, result.ReportedCostUsd);
        Assert.Equal("video/mp4", result.Video!.MimeType); // octet-stream falls back to the job's content_type
        Assert.Equal(1280, result.Video.Width);
        Assert.Equal(720, result.Video.Height);
        Assert.Equal(5d, result.Video.DurationSeconds);
        Assert.Contains("5 s, 1280x720", result.Text);
        Assert.Equal([null, 0.4, 1d], progressSeen);
        Assert.Equal(106, result.JobExpectedSeconds);
        Assert.Equal("https://api.test.local/v1/video/generations/mj_1", handler.Requests[1].Uri.ToString());
        Assert.Equal($"Bearer {TestData.ApiKey}", handler.Requests[^1].Header("Authorization"));
    }

    // ---------------- Sora-style dialect ----------------

    [Fact]
    public async Task SoraDialect_DownloadsFromContentEndpoint_WhenNoUrlIsReturned()
    {
        var (adapter, handler, _) = Create(r => (r.Method.Method, r.Path) switch
        {
            ("POST", "/v1/videos") => FakeHttpHandler.Json("""{"id":"video_1","object":"video","status":"queued","progress":0}"""),
            ("GET", "/v1/videos/video_1") => FakeHttpHandler.Json("""{"id":"video_1","object":"video","status":"completed","progress":100}"""),
            ("GET", "/v1/videos/video_1/content") => FakeHttpHandler.Bytes(FakeMp4, "video/mp4"),
            _ => FakeHttpHandler.NoRoute(r),
        });

        var result = await RunAsync(adapter, new PromptDefinition { UserPrompt = "x" });

        Assert.Equal(FakeMp4, result.Video!.GetBytes());
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task InlineBase64Video_IsUsedWithoutDownload()
    {
        var b64 = Convert.ToBase64String(FakeMp4);
        var (adapter, handler, _) = Create(_ => FakeHttpHandler.Json($$"""{"status":"completed","data":[{"b64_json":"{{b64}}"}]}"""));

        var result = await RunAsync(adapter, new PromptDefinition { UserPrompt = "x" });

        Assert.Equal(FakeMp4, result.Video!.GetBytes());
        Assert.Single(handler.Requests);
    }

    // ---------------- Failures ----------------

    [Fact]
    public async Task FailedJob_ThrowsWithVendorMessage()
    {
        var (adapter, _, _) = Create(r => r.Method == HttpMethod.Post
            ? FakeHttpHandler.Json("""{"id":"j","status":"queued"}""")
            : FakeHttpHandler.Json("""{"id":"j","status":"failed","error":{"message":"content policy","retryable":false}}"""));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));

        Assert.Equal("Video job failed: content policy", ex.Message);
    }

    [Fact]
    public async Task ExpiredJob_WithoutMessage_ReportsStatus()
    {
        var (adapter, _, _) = Create(_ => FakeHttpHandler.Json("""{"id":"j","status":"expired"}"""));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));

        Assert.Equal("Video job ended with status 'expired'.", ex.Message);
    }

    [Fact]
    public async Task SubmitError_IsProviderException()
    {
        var (adapter, _, _) = Create(_ => FakeHttpHandler.Json("""{"error":{"message":"insufficient balance"}}""", HttpStatusCode.PaymentRequired));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));

        Assert.Contains("insufficient balance", ex.Message);
        Assert.Equal(402, ex.StatusCode);
    }

    [Fact]
    public async Task PollError_IsProviderException()
    {
        var (adapter, _, _) = Create(r => r.Method == HttpMethod.Post
            ? FakeHttpHandler.Json("""{"id":"j","status":"queued"}""")
            : FakeHttpHandler.Json("""{"error":"gone"}""", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));

        Assert.StartsWith("Polling the video job failed", ex.Message);
    }

    [Fact]
    public async Task DownloadError_And_JsonInsteadOfVideo_AreProviderExceptions()
    {
        var (a, _, _) = Create(r => r.Path.EndsWith("/a.mp4", StringComparison.Ordinal)
            ? FakeHttpHandler.Json("""{"error":"nope"}""", HttpStatusCode.Forbidden)
            : FakeHttpHandler.Json("""{"status":"completed","video_url":"https://api.test.local/v1/a.mp4"}"""));
        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(a, new PromptDefinition { UserPrompt = "x" }));
        Assert.StartsWith("Downloading the video failed", ex.Message);

        var (b, _, _) = Create(r => r.Path.EndsWith("/b.mp4", StringComparison.Ordinal)
            ? FakeHttpHandler.Json("""{"not":"a video"}""")
            : FakeHttpHandler.Json("""{"status":"completed","output":"https://api.test.local/v1/b.mp4"}"""));
        ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(b, new PromptDefinition { UserPrompt = "x" }));
        Assert.Equal("The video download returned JSON instead of a video file.", ex.Message);
    }

    [Fact]
    public async Task MissingJobId_And_EmptyPrompt_AreRejected()
    {
        var (adapter, handler, _) = Create(_ => FakeHttpHandler.Json("""{"status":"queued"}"""));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));
        Assert.Equal("The video job response contained no job id.", ex.Message);

        ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "  " }));
        Assert.Equal("Video generation needs a prompt.", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Cancellation_CallsCancelUrl()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHttpHandler(r => r.Method == HttpMethod.Post
            ? FakeHttpHandler.Json("""{"id":"j","status":"queued","cancel_url":"https://api.test.local/v1/video/generations/j"}""")
            : r.Method == HttpMethod.Delete
                ? FakeHttpHandler.Json("""{"id":"j","status":"canceled"}""")
                : FakeHttpHandler.Json("""{"id":"j","status":"running"}"""));
        var adapter = new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets())
        {
            PollDelay = (_, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }, ct: cts.Token));

        var delete = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Delete);
        Assert.Equal("/v1/video/generations/j", delete.Path);
        Assert.Equal($"Bearer {TestData.ApiKey}", delete.Header("Authorization"));
    }

    [Fact]
    public async Task Cancellation_WithoutCancelUrl_SendsNothingExtra()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"id":"j","status":"queued"}"""));
        var adapter = new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets())
        {
            PollDelay = (_, _) => throw new OperationCanceledException(),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }, ct: cts.Token));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Cancellation_IgnoresFailingCancelRequest()
    {
        var handler = new FakeHttpHandler(r => r.Method == HttpMethod.Delete
            ? throw new HttpRequestException("offline")
            : FakeHttpHandler.Json("""{"id":"j","status":"queued","cancel_url":"https://api.test.local/v1/x/j"}"""));
        var adapter = new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets())
        {
            PollDelay = (_, _) => throw new OperationCanceledException(),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));
    }

    [Fact]
    public async Task PollFailure_CancelsTheJobAtTheVendor()
    {
        var (adapter, handler, _) = Create(r => r.Method == HttpMethod.Post
            ? FakeHttpHandler.Json("""{"id":"j","status":"queued","cancel_url":"/v1/video/generations/j","poll_url":"/v1/video/generations/j"}""")
            : r.Method == HttpMethod.Delete
                ? FakeHttpHandler.Json("""{"id":"j","status":"canceled"}""")
                : FakeHttpHandler.Json("""{"error":"backend down"}""", HttpStatusCode.BadGateway));

        await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, new PromptDefinition { UserPrompt = "x" }));

        Assert.Equal("/v1/video/generations/j", Assert.Single(handler.Requests, r => r.Method == HttpMethod.Delete).Path);
    }

    [Fact]
    public async Task RelativeResultUrl_IsResolvedAgainstTheBaseUrl()
    {
        var (adapter, handler, _) = Create(r => r.Path == "/v1/media/artifacts/j/0"
            ? FakeHttpHandler.Bytes(FakeMp4, "video/mp4")
            : FakeHttpHandler.Json("""{"id":"j","status":"succeeded","results":[{"url":"/v1/media/artifacts/j/0","content_type":"video/mp4"}]}"""));

        var result = await RunAsync(adapter, new PromptDefinition { UserPrompt = "x" });

        Assert.Equal("https://api.test.local/v1/media/artifacts/j/0", result.Video!.Url);
        Assert.Equal($"Bearer {TestData.ApiKey}", handler.Requests[^1].Header("Authorization"));
    }

    [Theory]
    [InlineData("https://cdn.test/v.mp4", "https://cdn.test/v.mp4")]
    [InlineData("/v1/jobs/1", "https://api.test.local/v1/jobs/1")]
    [InlineData("jobs/1", "https://api.test.local/v1/jobs/1")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void ResolveUrl(string? url, string? expected) =>
        Assert.Equal(expected, OpenAICompatibleAdapter.ResolveUrl(TestData.BaseUrl, url));

    [Fact]
    public void ResolveUrl_WithInvalidBase_ReturnsInput() =>
        Assert.Equal("/x", OpenAICompatibleAdapter.ResolveUrl("not a url", "/x"));

    // ---------------- Parser ----------------

    [Theory]
    [InlineData("queued", VideoJobState.Queued)]
    [InlineData("pending", VideoJobState.Queued)]
    [InlineData("in_progress", VideoJobState.Running)]
    [InlineData("running", VideoJobState.Running)]
    [InlineData("processing", VideoJobState.Running)]
    [InlineData("completed", VideoJobState.Completed)]
    [InlineData("succeeded", VideoJobState.Completed)]
    [InlineData("failed", VideoJobState.Failed)]
    [InlineData("error", VideoJobState.Failed)]
    [InlineData("cancelled", VideoJobState.Cancelled)]
    [InlineData("canceled", VideoJobState.Cancelled)]
    [InlineData("expired", VideoJobState.Expired)]
    public void MapState_KnowsVendorSpellings(string status, VideoJobState expected) =>
        Assert.Equal(expected, VideoJob.MapState(status, hasOutputs: false));

    [Fact]
    public void MapState_WithoutStatus_DependsOnOutputs()
    {
        Assert.Equal(VideoJobState.Completed, VideoJob.MapState(null, hasOutputs: true));
        Assert.Equal(VideoJobState.Queued, VideoJob.MapState("", hasOutputs: false));
    }

    [Theory]
    [InlineData("""{"id":"a","status":"running","progress":0.25}""", 0.25)]
    [InlineData("""{"id":"a","status":"in_progress","progress":40}""", 0.4)]
    [InlineData("""{"id":"a","status":"in_progress","progress":250}""", 1.0)]
    [InlineData("""{"id":"a","status":"in_progress","progress":-1}""", null)]
    [InlineData("""{"id":"a","status":"in_progress"}""", null)]
    public void Parse_NormalisesProgress(string json, double? expected) =>
        Assert.Equal(expected, VideoJob.Parse(json).Progress);

    [Fact]
    public void Parse_UnwrapsDataEnvelope_AndReadsAlternativeFields()
    {
        var job = VideoJob.Parse("""{"data":{"job_id":"w1","state":"done","video":{"url":"https://x.test/v.mp4"},"cost_usd":"0.2"}}""");

        Assert.Equal("w1", job.Id);
        Assert.Equal(VideoJobState.Completed, job.State);
        Assert.Equal("https://x.test/v.mp4", Assert.Single(job.Outputs).Url);
        Assert.Equal(0.2m, job.CostUsd);
        Assert.True(job.IsTerminal);
    }

    [Fact]
    public void Parse_PrefersUnsignedUrls_OverSignedDuplicates()
    {
        var job = VideoJob.Parse("""{"id":"a","status":"completed","unsigned_urls":["https://a/1"],"urls":["https://cdn/1"]}""");
        Assert.Equal("https://a/1", Assert.Single(job.Outputs).Url);
    }

    [Fact]
    public void Parse_OutputVariants()
    {
        Assert.Equal(2, VideoJob.Parse("""{"status":"completed","output":["https://a/1","not a url","https://a/2"]}""").Outputs.Count);
        Assert.Single(VideoJob.Parse("""{"status":"completed","output":{"url":"https://a/1"}}""").Outputs);
        Assert.Empty(VideoJob.Parse("""{"status":"completed","output":"just text"}""").Outputs);
        Assert.Empty(VideoJob.Parse("""{"status":"completed","data":[1,{"id":"x"}],"results":[{"no":"url"}]}""").Outputs);
    }

    [Theory]
    [InlineData("""{"status":"failed","error":"plain"}""", "plain")]
    [InlineData("""{"status":"failed","error":{"code":"E42"}}""", "E42")]
    [InlineData("""{"status":"failed","failure_reason":"nsfw"}""", "nsfw")]
    [InlineData("""{"status":"failed"}""", null)]
    [InlineData("""{"status":"completed","error":"ignored"}""", null)]
    public void Parse_ReadsErrors(string json, string? expected) =>
        Assert.Equal(expected, VideoJob.Parse(json).Error);

    [Fact]
    public void Parse_RejectsNonObjects() =>
        Assert.Throws<ProviderException>(() => VideoJob.Parse("[1,2]"));

    // ---------------- Helpers ----------------

    [Fact]
    public void BuildVideoBody_OmitsUnsetFields_AndMergesExtraBody()
    {
        var body = OpenAICompatibleAdapter.BuildVideoBody(TestData.Model("m"), new PromptDefinition
        {
            UserPrompt = "p",
            VideoDurationSeconds = 0,
            VideoResolution = " ",
            ExtraBodyJson = """{"seed":7}""",
        });

        Assert.Equal(["model", "prompt", "seed"], body.Select(kv => kv.Key));
    }

    [Theory]
    [InlineData("https://api.test.local/v1/x", "https://api.test.local/v1", true)]
    [InlineData("https://API.test.local:443/x", "https://api.test.local/v1", true)]
    [InlineData("http://api.test.local/x", "https://api.test.local/v1", false)]
    [InlineData("https://cdn.test.local/x", "https://api.test.local/v1", false)]
    [InlineData("https://api.test.local:8443/x", "https://api.test.local/v1", false)]
    [InlineData("not a url", "https://api.test.local/v1", false)]
    public void IsSameOrigin(string url, string baseUrl, bool expected) =>
        Assert.Equal(expected, OpenAICompatibleAdapter.IsSameOrigin(url, baseUrl));

    [Fact]
    public void PollInterval_BacksOff()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), OpenAICompatibleAdapter.PollInterval(0));
        Assert.Equal(TimeSpan.FromSeconds(8), OpenAICompatibleAdapter.PollInterval(10));
    }

    [Fact]
    public void DescribeVideo_MentionsExtraFiles()
    {
        var text = OpenAICompatibleAdapter.DescribeVideo(MediaArtifact.FromBytes(new byte[1024 * 1024], "video/webm"), 2);
        Assert.Equal("Generated video: video/webm, 1.0 MB (2 files returned; the first is shown).", text);
    }

    [Fact]
    public void Kind_IsResolvedFromCapability_AndDescribed()
    {
        Assert.Equal(ExecutionKind.VideoGeneration, ExecutionKindResolver.Resolve(ModelCapability.VideoGeneration | ModelCapability.VideoInput));
        Assert.Equal(ExecutionKind.Chat, ExecutionKindResolver.Resolve(ModelCapability.Chat | ModelCapability.VideoGeneration));
        Assert.Equal("Video", ExecutionKindResolver.Describe(ExecutionKind.VideoGeneration));
        Assert.True(CapabilityCatalog.TryParse("video", out var cap));
        Assert.Equal(ModelCapability.VideoGeneration, cap);
    }

    [Theory]
    [InlineData("video/mp4", ".mp4")]
    [InlineData("video/webm", ".webm")]
    [InlineData("video/quicktime", ".mov")]
    public void MediaArtifact_KnowsVideoExtensions(string mime, string ext) =>
        Assert.Equal(ext, new MediaArtifact { MimeType = mime }.FileExtension);

    // ---------------- Engine, checks, reports ----------------

    [Fact]
    public async Task RunEngine_UsesVideoTimeout_AndReportsJobProgress()
    {
        var handler = new FakeHttpHandler(r => r.Method == HttpMethod.Post
            ? FakeHttpHandler.Json("""{"id":"j","status":"queued"}""")
            : r.Path.EndsWith("/content", StringComparison.Ordinal)
                ? FakeHttpHandler.Bytes(FakeMp4, "video/mp4")
                : FakeHttpHandler.Json("""{"id":"j","status":"completed"}"""));
        var registry = ProviderRegistry.CreateDefault(TestData.Secrets(), handler);
        ((OpenAICompatibleAdapter)registry.Get(ApiStyle.OpenAICompatible)).PollDelay = (_, _) => Task.CompletedTask;
        var engine = new RunEngine(registry);
        var target = new RunTarget(TestData.Profile(), TestData.Model("v", ModelCapability.VideoGeneration));
        var reports = new SyncProgress<ExecutionResult>();

        var session = await engine.RunAsync(
            [target],
            new PromptDefinition { UserPrompt = "x", VideoTimeoutSeconds = 30 },
            new RunOptions { Timeout = TimeSpan.FromSeconds(1), Assertions = [new AssertionDefinition { Type = AssertionType.HasVideo }] },
            reports);

        var result = session.Results[0];
        Assert.Equal(ResultStatus.Succeeded, result.Status);
        Assert.True(result.AllAssertionsPassed);
        Assert.Null(result.JobUpdated);
        Assert.True(reports.Items.Count >= 4); // running, submit, poll, final
    }

    [Fact]
    public async Task RunEngine_VideoTimeout_FailsTheJob()
    {
        var handler = new FakeHttpHandler(r => FakeHttpHandler.Json("""{"id":"j","status":"queued"}"""));
        var registry = ProviderRegistry.CreateDefault(TestData.Secrets(), handler);
        ((OpenAICompatibleAdapter)registry.Get(ApiStyle.OpenAICompatible)).PollDelay = Task.Delay;
        var engine = new RunEngine(registry);
        var target = new RunTarget(TestData.Profile(), TestData.Model("v", ModelCapability.VideoGeneration));

        var session = await engine.RunAsync([target], new PromptDefinition { UserPrompt = "x", VideoTimeoutSeconds = 1 }, new RunOptions { Timeout = TimeSpan.FromMilliseconds(100) });

        Assert.Equal(ResultStatus.Failed, session.Results[0].Status);
        Assert.Equal("Timed out after 1 s.", session.Results[0].Error); // the video timeout wins over the shorter request timeout
    }

    [Fact]
    public void HasVideo_Check()
    {
        var check = new AssertionDefinition { Type = AssertionType.HasVideo };
        var ok = TestData.Result("Generated video");
        ok.Video = MediaArtifact.FromBytes(FakeMp4, "video/mp4");
        Assert.True(AssertionEvaluator.Evaluate(check, ok).Passed);
        Assert.Equal("video/mp4, 16 bytes", AssertionEvaluator.Evaluate(check, ok).Message);

        var missing = AssertionEvaluator.Evaluate(check, TestData.Result("text only"));
        Assert.False(missing.Passed);
        Assert.Equal("No video in the result", missing.Message);
        Assert.Equal("returns a video", check.Describe());
    }

    [Fact]
    public void Reports_EmbedSmallVideos_AndListThemInMarkdown()
    {
        var result = TestData.Result("Generated video");
        result.Video = MediaArtifact.FromBytes(FakeMp4, "video/mp4");
        var session = new RunSession { Name = "v", Results = [result] };

        Assert.Contains("<video controls preload=\"metadata\" src=\"data:video/mp4;base64,", RunReports.Html(session));
        Assert.Contains("*Video: video/mp4, 16 bytes*", RunReports.Markdown(session));
    }

    [Fact]
    public void Reports_SkipHugeVideos()
    {
        var result = TestData.Result("Generated video");
        result.Video = new MediaArtifact { MimeType = "video/mp4", Base64Data = new string('A', (RunReports.MaxEmbeddedVideoBytes / 3 * 4) + 400) };
        var html = RunReports.Html(new RunSession { Name = "v", Results = [result] });

        Assert.DoesNotContain("<video", html);
        Assert.Contains("Video not embedded", html);
    }
}

public class VideoCatalogTests
{
    [Fact]
    public async Task ListModels_UsesProfileModelsPath()
    {
        var handler = new FakeHttpHandler(r => r.Uri.PathAndQuery == "/v1/models?type=all"
            ? FakeHttpHandler.Json("""{"data":[{"id":"vidu/q3","output_modalities":["video"],"endpoints":["/v1/video/generations"]},{"id":"tts-x","output_modalities":["speech"]},{"id":"stt-x","output_modalities":["transcription"]},{"id":"rr-x","output_modalities":["rerank"]}]}""")
            : FakeHttpHandler.NoRoute(r));
        var adapter = new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets());
        var profile = TestData.Profile();
        profile.ModelsPath = " models?type=all ";

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.True(result.Models.Single(m => m.Id == "vidu/q3").Capabilities.HasFlag(ModelCapability.VideoGeneration));
        Assert.True(result.Models.Single(m => m.Id == "tts-x").Capabilities.HasFlag(ModelCapability.TextToSpeech));
        Assert.True(result.Models.Single(m => m.Id == "stt-x").Capabilities.HasFlag(ModelCapability.SpeechToText));
        Assert.True(result.Models.Single(m => m.Id == "rr-x").Capabilities.HasFlag(ModelCapability.Rerank));
    }

    [Fact]
    public void Presets_ListAllModalities_ForMartLlmAndOpenRouter()
    {
        var mart = VendorPresets.Find("martllm")!.CreateProfile();
        Assert.Equal("models?type=all", mart.ModelsPath);
        Assert.Equal("video/generations", mart.VideoGenerationPath);
        Assert.Equal(VendorProfile.CurrentRevision, mart.Revision);
        Assert.Equal("models?output_modalities=all", VendorPresets.Find("openrouter")!.CreateProfile().ModelsPath);
        Assert.Null(VendorPresets.Find("openai")!.CreateProfile().ModelsPath);
    }

    [Fact]
    public void Upgrade_FillsNewPresetPaths_OnlyForOldProfiles()
    {
        var old = new VendorProfile { PresetId = "martllm" };
        old.Upgrade();
        Assert.Equal("models?type=all", old.ModelsPath);
        Assert.Equal("video/generations", old.VideoGenerationPath);
        Assert.Equal(VendorProfile.CurrentRevision, old.Revision);

        var current = new VendorProfile { PresetId = "martllm", Revision = VendorProfile.CurrentRevision };
        current.Upgrade();
        Assert.Null(current.ModelsPath);

        var custom = new VendorProfile { PresetId = "custom-openai" };
        custom.Upgrade();
        Assert.Null(custom.ModelsPath);
        Assert.Equal(VendorProfile.CurrentRevision, custom.Revision);
    }
}
