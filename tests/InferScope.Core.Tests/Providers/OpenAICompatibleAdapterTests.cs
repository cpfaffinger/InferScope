using System.Net;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Providers;

public class OpenAICompatibleAdapterTests : IDisposable
{
    private const string CatalogUrl = "https://catalog.test.local/public/models";
    private readonly TempDir temp = new();

    public void Dispose() => temp.Dispose();

    private static (OpenAICompatibleAdapter Adapter, FakeHttpHandler Handler) Create(Func<RecordedRequest, HttpResponseMessage> responder, Func<string, string?>? env = null)
    {
        var handler = new FakeHttpHandler(responder);
        return (new OpenAICompatibleAdapter(new HttpClient(handler), TestData.Secrets(env)), handler);
    }

    private static async Task<ExecutionResult> RunAsync(
        OpenAICompatibleAdapter adapter, ExecutionKind kind, PromptDefinition prompt, string modelId = "gpt-4o", VendorProfile? profile = null)
    {
        var result = new ExecutionResult { Kind = kind };
        await adapter.ExecuteAsync(profile ?? TestData.Profile(), TestData.Model(modelId), prompt, kind, result, CancellationToken.None);
        return result;
    }

    // ---------------- Model listing ----------------

    [Fact]
    public async Task ListModels_ParsesList_SendsBearer_ButRedactsItInCapture()
    {
        var (adapter, handler) = Create(r => r.Path == "/v1/models"
            ? FakeHttpHandler.Json("""{"data":[{"id":"gpt-4o","object":"model","owned_by":"openai"},{"id":"whisper-1"}]}""")
            : FakeHttpHandler.NoRoute(r));

        var result = await adapter.ListModelsAsync(TestData.Profile(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Warning);
        Assert.Equal(new[] { "gpt-4o", "whisper-1" }, result.Models.Select(m => m.Id));
        Assert.Equal(ApiStyle.OpenAICompatible, adapter.Style);
        Assert.Contains(ExecutionKind.Moderation, adapter.SupportedKinds);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal($"Bearer {TestData.ApiKey}", request.Header("Authorization"));

        var exchange = Assert.Single(result.Exchanges);
        Assert.Equal("GET", exchange.Method);
        Assert.Equal("https://api.test.local/v1/models", exchange.Url);
        Assert.Equal(200, exchange.StatusCode);
        Assert.True(exchange.IsSuccess);
        Assert.DoesNotContain(TestData.ApiKey, exchange.RequestHeaders["Authorization"]);
        Assert.StartsWith("Bearer sk-t", exchange.RequestHeaders["Authorization"]);
        Assert.Contains("…", exchange.RequestHeaders["Authorization"]);
        Assert.Contains("gpt-4o", exchange.ResponseBody);
        Assert.True(exchange.DurationMs >= 0);
        Assert.NotNull(exchange.HeadersMs);
    }

    [Fact]
    public async Task EnvironmentReferenceKey_IsResolvedThroughSecretResolver()
    {
        var (adapter, handler) = Create(
            _ => FakeHttpHandler.Json("""{"data":[]}"""),
            name => name == "INFERSCOPE_TEST_KEY" ? "sk-from-environment-0001" : null);
        var profile = TestData.Profile();
        profile.ApiKey = "env:INFERSCOPE_TEST_KEY";

        await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.Equal("Bearer sk-from-environment-0001", handler.Requests[0].Header("Authorization"));
    }

    [Fact]
    public async Task MissingKey_SendsNoAuthorizationHeader_ButCustomHeaders()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"data":[]}"""));
        var profile = TestData.Profile();
        profile.ApiKey = "env:NOT_SET";
        profile.Headers["X-Title"] = "InferScope";
        profile.Headers[" "] = "ignored";

        await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.Null(handler.Requests[0].Header("Authorization"));
        Assert.Equal("InferScope", handler.Requests[0].Header("X-Title"));
    }

    [Fact]
    public async Task ListModels_HttpError_ExtractsVendorMessage()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"error":{"message":"Incorrect API key provided","type":"invalid_request_error"}}""", HttpStatusCode.Unauthorized));

        var result = await adapter.ListModelsAsync(TestData.Profile(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.StartsWith("HTTP 401", result.Error);
        Assert.Contains("Incorrect API key provided", result.Error);
        Assert.Empty(result.Models);
    }

    [Fact]
    public async Task ListModels_TransportError_IsReportedAndCaptured()
    {
        var (adapter, _) = Create(_ => throw new HttpRequestException("connection refused"));

        var result = await adapter.ListModelsAsync(TestData.Profile(), CancellationToken.None);

        Assert.Equal("Model listing failed: connection refused", result.Error);
        var exchange = Assert.Single(result.Exchanges);
        Assert.Contains("connection refused", exchange.Error);
        Assert.Null(exchange.StatusCode);
        Assert.False(exchange.IsSuccess);
        Assert.Contains("HttpRequestException", exchange.ToString());
    }

    [Fact]
    public async Task ListModels_EmptyBaseUrl_ReportsError()
    {
        var (adapter, handler) = Create(FakeHttpHandler.NoRoute);
        var profile = TestData.Profile();
        profile.BaseUrl = " ";

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.StartsWith("Model listing failed:", result.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ListModels_WithCatalog_EnrichesFromPublicCatalog()
    {
        var catalog = TestData.Fixture("cheaperinference-catalog.json");
        var (adapter, handler) = Create(r => r.Uri.ToString() switch
        {
            "https://api.test.local/v1/models" => FakeHttpHandler.Json("""{"data":[{"id":"fal-wizper","object":"model"},{"id":"bison-1","object":"model"}]}"""),
            CatalogUrl => FakeHttpHandler.Json(catalog),
            _ => FakeHttpHandler.NoRoute(r),
        });
        var profile = TestData.Profile();
        profile.CatalogUrl = CatalogUrl;
        profile.Headers["X-Client"] = "tests";

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Warning);
        Assert.Equal(2, result.Models.Count);
        Assert.Equal(ExecutionKind.SpeechToText, result.Models[0].DefaultKind);
        Assert.Equal(86.9m, result.Models[0].InputPricePerMTok);
        Assert.Equal(ExecutionKind.Unsupported, result.Models[1].DefaultKind);
        Assert.Equal(2, result.Exchanges.Count);

        // The public catalog gets custom headers but never the API key.
        var catalogRequest = handler.Requests[1];
        Assert.Null(catalogRequest.Header("Authorization"));
        Assert.Equal("tests", catalogRequest.Header("X-Client"));
    }

    [Fact]
    public async Task ListModels_ListingFailsButCatalogWorks_FallsBackToCatalog()
    {
        var catalog = TestData.Fixture("cheaperinference-catalog.json");
        var (adapter, _) = Create(r => r.Uri.ToString() == CatalogUrl
            ? FakeHttpHandler.Json(catalog)
            : FakeHttpHandler.Json("""{"error":{"message":"Missing API key"}}""", HttpStatusCode.Unauthorized));
        var profile = TestData.Profile();
        profile.ApiKey = null;
        profile.CatalogUrl = CatalogUrl;

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(11, result.Models.Count);
        Assert.Contains("public catalog", result.Warning);
        Assert.Contains("Missing API key", result.Warning);
    }

    [Fact]
    public async Task ListModels_CatalogFails_IsAWarningOnly()
    {
        var (adapter, _) = Create(r => r.Uri.ToString() == CatalogUrl
            ? FakeHttpHandler.Text("upstream down", status: HttpStatusCode.BadGateway)
            : FakeHttpHandler.Json("""{"data":[{"id":"gpt-4o"}]}"""));
        var profile = TestData.Profile();
        profile.CatalogUrl = CatalogUrl;

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Models);
        Assert.StartsWith("Catalog enrichment failed: HTTP 502", result.Warning);
        Assert.Contains("upstream down", result.Warning);
    }

    [Fact]
    public async Task ListModels_CatalogTransportError_IsAWarningOnly()
    {
        var (adapter, _) = Create(r => r.Uri.ToString() == CatalogUrl
            ? throw new HttpRequestException("dns failure")
            : FakeHttpHandler.Json("""{"data":[{"id":"gpt-4o"}]}"""));
        var profile = TestData.Profile();
        profile.CatalogUrl = CatalogUrl;

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Catalog enrichment failed: dns failure", result.Warning);
    }

    // ---------------- Chat ----------------

    [Fact]
    public async Task Chat_StringContent_ReasoningUsageAndCost()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(
            """
            {"choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"Paris.","reasoning_content":"The capital of France is Paris."}}],
             "usage":{"prompt_tokens":12,"completion_tokens":30,"total_tokens":42,
                      "completion_tokens_details":{"reasoning_tokens":25},"prompt_tokens_details":{"cached_tokens":4},"cost":0.00042}}
            """));
        var prompt = new PromptDefinition
        {
            SystemPrompt = "Be terse.",
            UserPrompt = "Capital of France?",
            Temperature = 0.2,
            TopP = 0.9,
            MaxTokens = 256,
            ReasoningEffort = " High ",
        };

        var result = await RunAsync(adapter, ExecutionKind.Chat, prompt);

        Assert.Equal("Paris.", result.Text);
        Assert.Equal("The capital of France is Paris.", result.ReasoningText);
        Assert.Equal("stop", result.FinishReason);
        Assert.Equal(12, result.Usage.InputTokens);
        Assert.Equal(30, result.Usage.OutputTokens);
        Assert.Equal(42, result.Usage.TotalTokens);
        Assert.Equal(25, result.Usage.ReasoningTokens);
        Assert.Equal(4, result.Usage.CachedInputTokens);
        Assert.Equal(0.00042m, result.ReportedCostUsd);
        Assert.NotNull(result.HeadersLatencyMs);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v1/chat/completions", request.Path);
        Assert.StartsWith("application/json", request.ContentType);
        var body = request.JsonBody;
        Assert.Equal("gpt-4o", (string?)body["model"]);
        Assert.Equal("system", (string?)body["messages"]![0]!["role"]);
        Assert.Equal("Be terse.", (string?)body["messages"]![0]!["content"]);
        Assert.Equal("user", (string?)body["messages"]![1]!["role"]);
        Assert.Equal("Capital of France?", (string?)body["messages"]![1]!["content"]);
        Assert.Equal(0.2, (double)body["temperature"]!);
        Assert.Equal(0.9, (double)body["top_p"]!);
        Assert.Equal(256, (int)body["max_tokens"]!);
        Assert.False(body.ContainsKey("max_completion_tokens"));
        Assert.Equal("high", (string?)body["reasoning_effort"]);

        var exchange = Assert.Single(result.Exchanges);
        Assert.Contains("Capital of France?", exchange.RequestBody);
        Assert.StartsWith("application/json", exchange.RequestContentType);
    }

    [Fact]
    public async Task Chat_MinimalPrompt_OmitsOptionalParameters()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("hi")));

        await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "hello" });

        var body = handler.Requests[0].JsonBody;
        Assert.Single(body["messages"]!.AsArray());
        foreach (var key in new[] { "temperature", "top_p", "max_tokens", "max_completion_tokens", "reasoning_effort" })
        {
            Assert.False(body.ContainsKey(key), key);
        }
    }

    [Fact]
    public async Task Chat_UseMaxCompletionTokens_SendsNewParameterName()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("ok")));
        var profile = TestData.Profile();
        profile.UseMaxCompletionTokens = true;

        await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x", MaxTokens = 100 }, profile: profile);

        var body = handler.Requests[0].JsonBody;
        Assert.Equal(100, (int)body["max_completion_tokens"]!);
        Assert.False(body.ContainsKey("max_tokens"));
    }

    [Fact]
    public async Task Chat_ExtraBody_IsDeepMerged()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("ok")));
        var prompt = new PromptDefinition
        {
            UserPrompt = "x",
            Temperature = 0.7,
            ExtraBodyJson = """{"temperature":0.1,"response_format":{"type":"json_object"},"provider":{"order":["a","b"]}}""",
        };

        await RunAsync(adapter, ExecutionKind.Chat, prompt);

        var body = handler.Requests[0].JsonBody;
        Assert.Equal(0.1, (double)body["temperature"]!);
        Assert.Equal("json_object", (string?)body["response_format"]!["type"]);
        Assert.Equal(2, body["provider"]!["order"]!.AsArray().Count);
        Assert.Equal("gpt-4o", (string?)body["model"]);
    }

    [Fact]
    public async Task Chat_InvalidExtraBody_ThrowsFormatException()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("ok")));

        await Assert.ThrowsAsync<FormatException>(() => RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x", ExtraBodyJson = "[1,2]" }));
    }

    [Fact]
    public async Task Chat_VisionAttachment_IsSentAsDataUri()
    {
        var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var imagePath = temp.File("cat.png", imageBytes);
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("a cat")));

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "What is this?", ImagePath = imagePath });

        Assert.Equal("a cat", result.Text);
        var content = handler.Requests[0].JsonBody["messages"]![0]!["content"]!.AsArray();
        Assert.Equal("text", (string?)content[0]!["type"]);
        Assert.Equal("What is this?", (string?)content[0]!["text"]);
        Assert.Equal("image_url", (string?)content[1]!["type"]);
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(imageBytes)}", (string?)content[1]!["image_url"]!["url"]);
    }

    [Fact]
    public async Task Chat_ArrayContentParts_AndGeneratedImages_AreCollectedAndDownloaded()
    {
        var downloaded = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
        var (adapter, handler) = Create(r => r.Uri.Host switch
        {
            "cdn.test.local" => FakeHttpHandler.Bytes(downloaded, "image/jpeg"),
            _ => FakeHttpHandler.Json(
                """
                {"choices":[{"finish_reason":"stop","message":{"role":"assistant",
                  "content":[{"type":"text","text":"Here "},{"type":"output_text","text":"you go"},{"type":"image_url","image_url":{"url":"data:image/webp;base64,UklGRg=="}},{"type":"unknown"}],
                  "images":[{"type":"image_url","image_url":{"url":"https://cdn.test.local/generated.jpg"}},{"url":"data:,"}]}}]}
                """),
        });

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "draw" });

        Assert.Equal("Here you go", result.Text);
        Assert.Equal(3, result.Images.Count);
        Assert.Equal("image/webp", result.Images[0].MimeType);
        Assert.Equal("UklGRg==", result.Images[0].Base64Data);
        Assert.Equal("image/jpeg", result.Images[1].MimeType);
        Assert.Equal(downloaded, result.Images[1].GetBytes());
        Assert.Equal("https://cdn.test.local/generated.jpg", result.Images[1].Url);
        Assert.Equal("image/png", result.Images[2].MimeType); // "data:," has no mime -> fallback
        Assert.Equal(2, handler.Requests.Count);
        Assert.Null(handler.Requests[1].Header("Authorization"));
        Assert.Equal(2, result.Exchanges.Count);
        Assert.Equal("<binary payload: 4 bytes, image/jpeg>", result.Exchanges[1].ResponseBody);
    }

    [Fact]
    public async Task Chat_ToolCalls_WithNullContent()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """
            {"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","content":null,
              "tool_calls":[{"id":"call_1","type":"function","function":{"name":"get_weather","arguments":"{\"city\":\"Berlin\"}"}}]}}]}
            """));

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "weather?" });

        Assert.StartsWith("Tool calls:\n", result.Text);
        Assert.Contains("get_weather", result.Text);
        Assert.Equal("tool_calls", result.FinishReason);
    }

    [Fact]
    public async Task Chat_ToolCalls_AppendToText()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"choices":[{"message":{"content":"Let me check.","tool_calls":[{"id":"c","function":{"name":"lookup"}}]}}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x" });

        Assert.StartsWith("Let me check.\n\nTool calls:", result.Text);
    }

    [Fact]
    public async Task Chat_Refusal_BecomesText()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"choices":[{"message":{"role":"assistant","content":null,"refusal":"I can't help with that."}}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x" });

        Assert.Equal("I can't help with that.", result.Text);
        Assert.Equal("refusal", result.FinishReason);
    }

    [Fact]
    public async Task Chat_ReasoningAlternatives()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"choices":[{"message":{"content":"x","reasoning_details":[{"type":"reasoning.text","text":"step one"},{"type":"reasoning.summary","summary":"short"},{"type":"reasoning.encrypted","data":"zzz"}]}}]}"""));
        var (adapter2, _) = Create(_ => FakeHttpHandler.Json("""{"choices":[{"message":{"content":"x","reasoning":"plain reasoning"}}]}"""));
        var (adapter3, _) = Create(_ => FakeHttpHandler.Json("""{"choices":[{"message":{"content":"x","reasoning_details":[{"type":"reasoning.encrypted"}]}}]}"""));

        Assert.Equal("step one\nshort", (await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition())).ReasoningText);
        Assert.Equal("plain reasoning", (await RunAsync(adapter2, ExecutionKind.Chat, new PromptDefinition())).ReasoningText);
        Assert.Null((await RunAsync(adapter3, ExecutionKind.Chat, new PromptDefinition())).ReasoningText);
    }

    [Fact]
    public async Task Chat_AudioOutput_UsesTranscriptWhenNoContent()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"choices":[{"message":{"content":null,"audio":{"id":"a1","data":"UklGRgAAAAA=","transcript":"Hello there"}}}],"usage":{"input_tokens":3,"output_tokens":4,"output_tokens_details":{"reasoning_tokens":1},"input_tokens_details":{"cached_tokens":2},"total_cost":"0.5"}}"""));

        var result = await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "say hi" }, "gpt-4o-audio-preview");

        Assert.Equal("Hello there", result.Text);
        Assert.Equal("audio/wav", result.Audio!.MimeType);
        Assert.Equal("UklGRgAAAAA=", result.Audio.Base64Data);
        Assert.Equal(3, result.Usage.InputTokens);
        Assert.Equal(4, result.Usage.OutputTokens);
        Assert.Equal(1, result.Usage.ReasoningTokens);
        Assert.Equal(2, result.Usage.CachedInputTokens);
        Assert.Equal(0.5m, result.ReportedCostUsd);
    }

    [Fact]
    public async Task Chat_NoChoices_Throws()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"choices":[]}"""));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x" }));

        Assert.Equal("Response contains no choices.", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"message":"Rate limit reached for gpt-4o","type":"rate_limit"}}""", "Rate limit reached for gpt-4o")]
    [InlineData(HttpStatusCode.BadRequest, """{"message":"top-level message"}""", "top-level message")]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"detail":[{"loc":["body","model"],"msg":"field required"},{"msg":"second"}]}""", "field required; second")]
    [InlineData(HttpStatusCode.BadRequest, """{"detail":"plain detail"}""", "plain detail")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"string error"}""", "string error")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>Internal error</html>", "<html>Internal error</html>")]
    [InlineData(HttpStatusCode.BadRequest, """{"unexpected":true}""", "(no error message)")]
    public async Task Chat_HttpError_ThrowsProviderExceptionWithVendorMessage(HttpStatusCode status, string body, string expectedMessage)
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Text(body, body.StartsWith('{') ? "application/json" : "text/html", status));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x" }));

        Assert.Equal((int)status, ex.StatusCode);
        Assert.StartsWith($"HTTP {(int)status}", ex.Message);
        Assert.EndsWith(expectedMessage, ex.Message);
    }

    [Fact]
    public async Task HttpError_LongNonJsonBody_IsTruncated()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Text(new string('x', 1000), status: HttpStatusCode.BadGateway));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition()));

        Assert.EndsWith(new string('x', 300) + "…", ex.Message);
    }

    [Fact]
    public async Task UnsupportedKind_Throws()
    {
        var (adapter, _) = Create(FakeHttpHandler.NoRoute);

        await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Unsupported, new PromptDefinition()));
    }

    // ---------------- Text completion ----------------

    [Fact]
    public async Task TextCompletion_CombinesSystemAndUserPrompt()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"choices":[{"text":" upon a time","finish_reason":"length"}],"usage":{"prompt_tokens":4,"completion_tokens":4,"total_tokens":8}}"""));
        var prompt = new PromptDefinition { SystemPrompt = "Story mode", UserPrompt = "Once", MaxTokens = 4, Temperature = 1, TopP = 0.5, ExtraBodyJson = """{"echo":false}""" };

        var result = await RunAsync(adapter, ExecutionKind.TextCompletion, prompt, "gpt-3.5-turbo-instruct");

        Assert.Equal(" upon a time", result.Text);
        Assert.Equal("length", result.FinishReason);
        Assert.Equal(8, result.Usage.TotalTokens);
        var request = handler.Requests[0];
        Assert.Equal("/v1/completions", request.Path);
        var body = request.JsonBody;
        Assert.Equal("Story mode\n\nOnce", (string?)body["prompt"]);
        Assert.Equal(4, (int)body["max_tokens"]!);
        Assert.Equal(1.0, (double)body["temperature"]!);
        Assert.Equal(0.5, (double)body["top_p"]!);
        Assert.False((bool)body["echo"]!);
    }

    [Fact]
    public async Task TextCompletion_WithoutSystemPrompt_SendsUserPromptOnly()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"choices":[{"text":"!"}]}"""));

        await RunAsync(adapter, ExecutionKind.TextCompletion, new PromptDefinition { UserPrompt = "Hi" }, "babbage-002");

        Assert.Equal("Hi", (string?)handler.Requests[0].JsonBody["prompt"]);
    }

    // ---------------- Images ----------------

    [Fact]
    public async Task Image_Base64Response_WithOutputFormatAndRevisedPrompt()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(
            """{"created":1,"output_format":"jpg","data":[{"b64_json":"AAEC","revised_prompt":"A red fox"}],"usage":{"input_tokens":10,"output_tokens":4160}}"""));

        var result = await RunAsync(adapter, ExecutionKind.ImageGeneration, new PromptDefinition { UserPrompt = "fox", ImageSize = " 1024x1024 " }, "gpt-image-1");

        var image = Assert.Single(result.Images);
        Assert.Equal("image/jpeg", image.MimeType);
        Assert.Equal("AAEC", image.Base64Data);
        Assert.Equal("Revised prompt: A red fox", result.Text);
        Assert.Equal(4160, result.Usage.OutputTokens);
        var body = handler.Requests[0].JsonBody;
        Assert.Equal("/v1/images/generations", handler.Requests[0].Path);
        Assert.Equal("fox", (string?)body["prompt"]);
        Assert.Equal(1, (int)body["n"]!);
        Assert.Equal("1024x1024", (string?)body["size"]);
    }

    [Fact]
    public async Task Image_UrlResponse_IsDownloaded()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var (adapter, handler) = Create(r => r.Uri.Host == "files.test.local"
            ? FakeHttpHandler.Bytes(png, "application/octet-stream")
            : FakeHttpHandler.Json("""{"data":[{"url":"https://files.test.local/img-1.png"}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.ImageGeneration, new PromptDefinition { UserPrompt = "x" }, "dall-e-3");

        var image = Assert.Single(result.Images);
        Assert.Equal(png, image.GetBytes());
        Assert.Equal("image/png", image.MimeType); // octet-stream does not override the default
        Assert.Equal(2, handler.Requests.Count);
        Assert.False(handler.Requests[0].JsonBody.ContainsKey("size"));
    }

    [Fact]
    public async Task Image_FailedDownload_KeepsUrlOnly()
    {
        var (adapter, _) = Create(r => r.Uri.Host == "files.test.local"
            ? FakeHttpHandler.Text("gone", status: HttpStatusCode.NotFound)
            : FakeHttpHandler.Json("""{"data":[{"url":"https://files.test.local/expired.png"}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.ImageGeneration, new PromptDefinition { UserPrompt = "x" }, "dall-e-3");

        var image = Assert.Single(result.Images);
        Assert.Null(image.Base64Data);
        Assert.Equal("https://files.test.local/expired.png", image.Url);
        Assert.Equal(0, image.ByteLength);
    }

    [Fact]
    public async Task Image_NoImageInResponse_Throws()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"data":[]}"""));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.ImageGeneration, new PromptDefinition { UserPrompt = "x" }, "dall-e-3"));

        Assert.Contains("did not contain an image", ex.Message);
    }

    // ---------------- Text to speech ----------------

    [Fact]
    public async Task Speech_BinaryAudio()
    {
        var audio = new byte[] { 0x49, 0x44, 0x33, 0x04 };
        var (adapter, handler) = Create(_ => FakeHttpHandler.Bytes(audio, "audio/mpeg"));

        var result = await RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "Hello", SystemPrompt = "Cheerful" }, "tts-1");

        Assert.Equal("audio/mpeg", result.Audio!.MimeType);
        Assert.Equal(audio, result.Audio.GetBytes());
        Assert.Equal("Synthesised 4 bytes of audio/mpeg audio.", result.Text);
        var request = handler.Requests[0];
        Assert.Equal("/v1/audio/speech", request.Path);
        var body = request.JsonBody;
        Assert.Equal("Hello", (string?)body["input"]);
        Assert.Equal("alloy", (string?)body["voice"]);
        Assert.Equal("mp3", (string?)body["response_format"]);
        Assert.Equal("Cheerful", (string?)body["instructions"]);
        Assert.Equal("<binary payload: 4 bytes, audio/mpeg>", result.Exchanges[0].ResponseBody);
    }

    [Fact]
    public async Task Speech_OctetStream_UsesRequestedFormatMime()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Bytes([1, 2, 3], "application/octet-stream"));

        var result = await RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "x", AudioFormat = " WAV ", Voice = " nova " }, "tts-1");

        Assert.Equal("audio/wav", result.Audio!.MimeType);
        Assert.Equal(".wav", result.Audio.FileExtension);
        var body = handler.Requests[0].JsonBody;
        Assert.Equal("wav", (string?)body["response_format"]);
        Assert.Equal("nova", (string?)body["voice"]);
        Assert.False(body.ContainsKey("instructions"));
    }

    [Fact]
    public async Task Speech_JsonWrappedBase64()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"audio":"AQIDBA=="}"""));

        var result = await RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "x", AudioFormat = "opus" }, "kokoro");

        Assert.Equal("audio/ogg", result.Audio!.MimeType);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result.Audio.GetBytes());
        Assert.Equal(4, result.Audio.ByteLength);
    }

    [Fact]
    public async Task Speech_JsonWrappedDataUri()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"data":"data:audio/flac;base64,AQID"}"""));

        var result = await RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "x" }, "tts-1");

        Assert.Equal("audio/flac", result.Audio!.MimeType);
        Assert.Equal("AQID", result.Audio.Base64Data);
    }

    [Fact]
    public async Task Speech_JsonWrappedUrl_IsDownloaded()
    {
        var (adapter, _) = Create(r => r.Uri.Host == "audio.test.local"
            ? FakeHttpHandler.Bytes([9, 9], "audio/aac")
            : FakeHttpHandler.Json("""{"url":"https://audio.test.local/out.aac"}"""));

        var result = await RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "x", AudioFormat = "aac" }, "tts-1");

        Assert.Equal("audio/aac", result.Audio!.MimeType);
        Assert.Equal(new byte[] { 9, 9 }, result.Audio.GetBytes());
        Assert.Equal(2, result.Exchanges.Count);
    }

    [Theory]
    [InlineData("""{"status":"ok"}""")]
    [InlineData("""{"audio":"data:audio/mpeg"}""")]
    public async Task Speech_JsonWithoutAudio_Throws(string json)
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(json));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.TextToSpeech, new PromptDefinition { UserPrompt = "x" }, "tts-1"));

        Assert.Contains("did not contain audio", ex.Message);
    }

    // ---------------- Speech to text ----------------

    [Fact]
    public async Task Transcription_SendsMultipartAndParsesJson()
    {
        var audioPath = temp.File("sample.wav", [0x52, 0x49, 0x46, 0x46, 0, 0]);
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"text":"hello world","usage":{"type":"tokens","input_tokens":12,"output_tokens":3,"total_tokens":15}}"""));
        var prompt = new PromptDefinition { UserPrompt = "Names: Zoë", Temperature = 0.25, AudioPath = audioPath };

        var result = await RunAsync(adapter, ExecutionKind.SpeechToText, prompt, "whisper-1");

        Assert.Equal("hello world", result.Text);
        Assert.Equal(12, result.Usage.InputTokens);
        Assert.Equal(15, result.Usage.TotalTokens);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/audio/transcriptions", request.Path);
        Assert.StartsWith("multipart/form-data", request.ContentType);
        Assert.Equal($"Bearer {TestData.ApiKey}", request.Header("Authorization"));
        var body = request.Body;
        Assert.Contains("name=file; filename=sample.wav", body);
        Assert.Contains("Content-Type: audio/wav", body);
        Assert.Contains("name=model", body);
        Assert.Contains("whisper-1", body);
        Assert.Contains("name=response_format", body);
        Assert.Contains("name=prompt", body);
        Assert.Contains("Names: Zoë", body);
        Assert.Contains("name=temperature", body);
        Assert.Contains("0.25", body);

        var log = result.Exchanges[0].RequestBody!;
        Assert.StartsWith("multipart/form-data", log);
        Assert.Contains("file = sample.wav (6 bytes)", log);
        Assert.Contains("model = whisper-1", log);
        Assert.Contains("prompt = Names: Zoë", log);
        Assert.Contains("temperature = 0.25", log);
    }

    [Fact]
    public async Task Transcription_PlainTextResponse()
    {
        var audioPath = temp.File("clip.mp3", [1, 2, 3]);
        var (adapter, handler) = Create(_ => FakeHttpHandler.Text("just text"));

        var result = await RunAsync(adapter, ExecutionKind.SpeechToText, new PromptDefinition { AudioPath = audioPath }, "whisper-1");

        Assert.Equal("just text", result.Text);
        Assert.DoesNotContain("name=prompt", handler.Requests[0].Body);
        Assert.Contains("Content-Type: audio/mpeg", handler.Requests[0].Body);
    }

    [Fact]
    public async Task Transcription_JsonWithoutText_FallsBackToRawBody()
    {
        var audioPath = temp.File("clip.flac", [1]);
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"segments":[]}"""));

        var result = await RunAsync(adapter, ExecutionKind.SpeechToText, new PromptDefinition { AudioPath = audioPath }, "whisper-1");

        Assert.Equal("""{"segments":[]}""", result.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("does-not-exist.wav")]
    public async Task Transcription_MissingAudioFile_Throws(string? path)
    {
        var (adapter, handler) = Create(FakeHttpHandler.NoRoute);
        var prompt = new PromptDefinition { AudioPath = path is null ? null : Path.Combine(temp.Path, path) };

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.SpeechToText, prompt, "whisper-1"));

        Assert.Contains("needs an audio file", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Transcription_HttpError_Throws()
    {
        var audioPath = temp.File("clip.ogg", [1]);
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"error":{"message":"Invalid file format."}}""", HttpStatusCode.BadRequest));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.SpeechToText, new PromptDefinition { AudioPath = audioPath }, "whisper-1"));

        Assert.Contains("Invalid file format.", ex.Message);
        Assert.Equal(400, ex.StatusCode);
    }

    // ---------------- Embeddings ----------------

    [Fact]
    public async Task Embedding_FloatArray()
    {
        var vector = string.Join(",", Enumerable.Range(1, 20).Select(i => (i / 10.0).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json($$$"""{"object":"list","data":[{"object":"embedding","index":0,"embedding":[{{{vector}}}]}],"usage":{"prompt_tokens":5,"total_tokens":5}}"""));

        var result = await RunAsync(adapter, ExecutionKind.Embedding, new PromptDefinition { UserPrompt = "embed me" }, "text-embedding-3-small");

        Assert.Equal(20, result.EmbeddingDimensions);
        Assert.Equal(16, result.EmbeddingPreview!.Length);
        Assert.Equal(0.1f, result.EmbeddingPreview[0], 5);
        var expectedNorm = Math.Sqrt(Enumerable.Range(1, 20).Sum(i => (double)(float)(i / 10.0) * (float)(i / 10.0)));
        Assert.Equal(expectedNorm, result.EmbeddingNorm!.Value, 6);
        Assert.StartsWith("20-dimensional vector", result.Text);
        Assert.EndsWith(", …]", result.Text);
        Assert.Equal(5, result.Usage.InputTokens);
        Assert.Equal("/v1/embeddings", handler.Requests[0].Path);
        Assert.Equal("embed me", (string?)handler.Requests[0].JsonBody["input"]);
    }

    [Fact]
    public async Task Embedding_Base64()
    {
        var floats = new float[] { 1f, 2f, 3f };
        var bytes = new byte[floats.Length * 4];
        Buffer.BlockCopy(floats, 0, bytes, 0, bytes.Length);
        var (adapter, _) = Create(_ => FakeHttpHandler.Json($$"""{"data":[{"embedding":"{{Convert.ToBase64String(bytes)}}"}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.Embedding, new PromptDefinition { UserPrompt = "x", ExtraBodyJson = """{"encoding_format":"base64"}""" }, "text-embedding-3-small");

        Assert.Equal(3, result.EmbeddingDimensions);
        Assert.Equal(floats, result.EmbeddingPreview);
        Assert.Equal(Math.Sqrt(14), result.EmbeddingNorm!.Value, 6);
        Assert.EndsWith("[1, 2, 3]", result.Text);
    }

    [Theory]
    [InlineData("""{"data":[]}""", "no embedding data")]
    [InlineData("""{"object":"list"}""", "no embedding data")]
    [InlineData("""{"data":[{"embedding":42}]}""", "Unrecognised embedding format")]
    public async Task Embedding_InvalidResponses_Throw(string json, string expected)
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(json));

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Embedding, new PromptDefinition { UserPrompt = "x" }, "e"));

        Assert.Contains(expected, ex.Message);
    }

    // ---------------- Rerank ----------------

    [Fact]
    public async Task Rerank_ResultsAreOrderedAndMappedToDocuments()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(
            """{"results":[{"index":0,"relevance_score":0.12},{"index":2,"relevance_score":0.93},{"index":7,"relevance_score":0.5}],"usage":{"total_tokens":30}}"""));
        var prompt = new PromptDefinition { UserPrompt = "capital of germany", RerankDocuments = "Paris is in France\n\n  Rome is in Italy  \nBerlin is the capital\n" };

        var result = await RunAsync(adapter, ExecutionKind.Rerank, prompt, "rerank-2.5");

        Assert.Equal(new[] { 2, 7, 0 }, result.RerankResults!.Select(r => r.Index));
        Assert.Equal("Berlin is the capital", result.RerankResults![0].Document);
        Assert.Null(result.RerankResults![1].Document);
        Assert.StartsWith("1. [0.9300] #2: Berlin is the capital", result.Text);
        Assert.Equal(30, result.Usage.TotalTokens);
        var body = handler.Requests[0].JsonBody;
        Assert.Equal("/v1/rerank", handler.Requests[0].Path);
        Assert.Equal("capital of germany", (string?)body["query"]);
        Assert.Equal(new[] { "Paris is in France", "Rome is in Italy", "Berlin is the capital" }, body["documents"]!.AsArray().Select(n => (string?)n));
    }

    [Fact]
    public async Task Rerank_DataAndScoreShape()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"data":[{"index":1,"score":0.7},{"score":0.2}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.Rerank, new PromptDefinition { UserPrompt = "q", RerankDocuments = "a\nb" }, "rerank");

        Assert.Equal(0.7, result.RerankResults![0].Score, 6);
        Assert.Equal("b", result.RerankResults[0].Document);
        Assert.Equal(0, result.RerankResults[1].Index);
    }

    [Fact]
    public async Task Rerank_WithoutDocuments_Throws()
    {
        var (adapter, handler) = Create(FakeHttpHandler.NoRoute);

        var ex = await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Rerank, new PromptDefinition { UserPrompt = "q", RerankDocuments = " \n " }, "rerank"));

        Assert.Contains("needs documents", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Rerank_WithoutResults_Throws()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json("""{"id":"x"}"""));

        await Assert.ThrowsAsync<ProviderException>(() => RunAsync(adapter, ExecutionKind.Rerank, new PromptDefinition { UserPrompt = "q", RerankDocuments = "a" }, "rerank"));
    }

    // ---------------- Moderation ----------------

    [Fact]
    public async Task Moderation_Flagged()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(
            """{"id":"modr-1","results":[{"flagged":true,"categories":{"violence":true,"hate":false,"self-harm":true},"category_scores":{"violence":0.9}}]}"""));

        var result = await RunAsync(adapter, ExecutionKind.Moderation, new PromptDefinition { UserPrompt = "bad text" }, "omni-moderation-latest");

        Assert.Equal("FLAGGED: violence, self-harm", result.Text);
        Assert.Equal("flagged", result.FinishReason);
        Assert.Equal("/v1/moderations", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Moderation_NotFlagged_AndMissingResults()
    {
        var (ok, _) = Create(_ => FakeHttpHandler.Json("""{"results":[{"flagged":false}]}"""));
        var (empty, _) = Create(_ => FakeHttpHandler.Json("""{"results":[]}"""));

        var result = await RunAsync(ok, ExecutionKind.Moderation, new PromptDefinition { UserPrompt = "nice" }, "m");

        Assert.Equal("Not flagged", result.Text);
        Assert.Equal("ok", result.FinishReason);
        await Assert.ThrowsAsync<ProviderException>(() => RunAsync(empty, ExecutionKind.Moderation, new PromptDefinition { UserPrompt = "x" }, "m"));
    }

    // ---------------- Misc ----------------

    [Fact]
    public async Task ContentHeadersFromProfile_AreAppliedToContent()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(TestData.ChatJson("ok")));
        var profile = TestData.Profile();
        profile.Headers["Content-Language"] = "de";
        profile.Headers["HTTP-Referer"] = "https://inferscope.test";

        await RunAsync(adapter, ExecutionKind.Chat, new PromptDefinition { UserPrompt = "x" }, profile: profile);

        Assert.Equal("de", handler.Requests[0].Header("Content-Language"));
        Assert.Equal("https://inferscope.test", handler.Requests[0].Header("HTTP-Referer"));
    }

    [Fact]
    public void BuildChatBody_IsPureAndDeterministic()
    {
        var body = OpenAICompatibleAdapter.BuildChatBody(TestData.Profile(), TestData.Model("m"), new PromptDefinition { UserPrompt = "u", SystemPrompt = " " });

        Assert.Equal("""{"model":"m","messages":[{"role":"user","content":"u"}]}""", body.ToJsonString());
    }

    [Fact]
    public void ParseImageResponse_PngDefault_AndUnknownItemsSkipped()
    {
        var result = new ExecutionResult();

        OpenAICompatibleAdapter.ParseImageResponse("""{"data":[{"b64_json":"AA=="},{"other":1}]}""", result);

        Assert.Equal("image/png", Assert.Single(result.Images).MimeType);
        Assert.Null(result.Text);
    }

    [Fact]
    public void ParseUsage_WithoutUsageObject_LeavesDefaults()
    {
        var result = new ExecutionResult { ReportedCostUsd = 1m };
        using var doc = System.Text.Json.JsonDocument.Parse("""{"usage":"n/a"}""");

        OpenAICompatibleAdapter.ParseUsage(doc.RootElement, result);

        Assert.Null(result.Usage.InputTokens);
        Assert.Equal(1m, result.ReportedCostUsd);
    }

    [Fact]
    public void ParseChatResponse_ChoiceWithoutMessage_UsesText()
    {
        var result = new ExecutionResult();

        OpenAICompatibleAdapter.ParseChatResponse("""{"choices":[{"text":"legacy"}]}""", result);

        Assert.Equal("legacy", result.Text);
        Assert.Null(result.FinishReason);
    }

    [Fact]
    public void ParseChatResponse_MessageWithoutContent_IsNull()
    {
        var result = new ExecutionResult();

        OpenAICompatibleAdapter.ParseChatResponse("""{"choices":[{"finish_reason":"length","message":{"role":"assistant"}}]}""", result);

        Assert.Null(result.Text);
        Assert.Equal("length", result.FinishReason);
    }

    [Fact]
    public void ParseChatResponse_ContentOfUnexpectedKind_IsNull()
    {
        var result = new ExecutionResult();

        OpenAICompatibleAdapter.ParseChatResponse("""{"choices":[{"message":{"content":{"weird":true}}}]}""", result);

        Assert.Null(result.Text);
    }

    [Fact]
    public void RequestBodyForLog_IsElided()
    {
        var json = new JsonObject { ["image"] = "data:image/png;base64," + new string('A', 2000) }.ToJsonString();

        var elided = InferScope.Core.Util.JsonTools.Elide(json);

        Assert.Contains("chars elided", elided);
        Assert.True(elided.Length < 300);
    }
}
