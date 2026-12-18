using System.Net;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Providers;

public class AnthropicAdapterTests : IDisposable
{
    private const string AnthropicKey = "sk-ant-api03-abcdefghijklmnop";
    private readonly TempDir temp = new();

    public void Dispose() => temp.Dispose();

    private static (AnthropicAdapter Adapter, FakeHttpHandler Handler) Create(Func<RecordedRequest, HttpResponseMessage> responder, Func<string, string?>? env = null)
    {
        var handler = new FakeHttpHandler(responder);
        return (new AnthropicAdapter(new HttpClient(handler), TestData.Secrets(env)), handler);
    }

    private static VendorProfile Profile()
    {
        var profile = TestData.Profile(ApiStyle.Anthropic);
        profile.BaseUrl = "https://api.anthropic.test/v1/";
        profile.ApiKey = AnthropicKey;
        return profile;
    }

    private const string MessageResponse = """
        {"id":"msg_01","type":"message","role":"assistant","model":"claude-opus-4-1",
         "content":[
           {"type":"thinking","thinking":"Let me think about this.","signature":"sig"},
           {"type":"redacted_thinking","data":"opaque"},
           {"type":"thinking","thinking":""},
           {"type":"text","text":"The answer is 42."},
           {"type":"tool_use","id":"toolu_01","name":"calculator","input":{"expression":"6*7"}},
           {"type":"server_tool_use","id":"x"}
         ],
         "stop_reason":"tool_use","stop_sequence":null,
         "usage":{"input_tokens":25,"output_tokens":120,"cache_read_input_tokens":8,"cache_creation_input_tokens":0}}
        """;

    [Fact]
    public async Task ListModels_PaginatesAndMarksEverythingAsChat()
    {
        var (adapter, handler) = Create(r => r.Uri.Query.Contains("after_id")
            ? FakeHttpHandler.Json("""{"data":[{"type":"model","id":"claude-haiku-legacy","display_name":"Claude Haiku","created_at":"2024-03-07T00:00:00Z"}],"has_more":false,"last_id":"claude-haiku-legacy"}""")
            : FakeHttpHandler.Json(
                """
                {"data":[
                  {"type":"model","id":"claude-opus-4-1","display_name":"Claude Opus 4.1","created_at":"2025-08-05T00:00:00Z","max_input_tokens":200000,"max_tokens":32000,
                   "capabilities":{"image_input":{"supported":true},"thinking":{"supported":true},"effort":{"supported":true}}},
                  {"type":"model","id":"claude-opus-4-1","display_name":"duplicate"}
                 ],"has_more":true,"first_id":"claude-opus-4-1","last_id":"claude-opus-4-1"}
                """));

        var result = await adapter.ListModelsAsync(Profile(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(ApiStyle.Anthropic, adapter.Style);
        Assert.Equal(new[] { ExecutionKind.Chat }, adapter.SupportedKinds);
        Assert.Equal(new[] { "claude-opus-4-1", "claude-haiku-legacy" }, result.Models.Select(m => m.Id));

        var opus = result.Models[0];
        Assert.Equal("Claude Opus 4.1", opus.DisplayName);
        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Vision | ModelCapability.Reasoning, opus.Capabilities);
        Assert.Equal(200_000, opus.ContextLength);
        Assert.Equal(32_000, opus.MaxOutputTokens);

        // Without capability metadata the Messages API defaults apply.
        var haiku = result.Models[1];
        Assert.True(haiku.Has(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.ToolCalling));

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("https://api.anthropic.test/v1/models?limit=1000", handler.Requests[0].Uri.ToString());
        Assert.Equal("https://api.anthropic.test/v1/models?limit=1000&after_id=claude-opus-4-1", handler.Requests[1].Uri.ToString());
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(AnthropicKey, r.Header("x-api-key"));
            Assert.Equal(VendorPresets.AnthropicVersion, r.Header("anthropic-version"));
            Assert.Null(r.Header("Authorization"));
        });

        Assert.Equal(2, result.Exchanges.Count);
        Assert.Equal("sk-a…mnop", result.Exchanges[0].RequestHeaders["x-api-key"]);
        Assert.DoesNotContain(AnthropicKey, string.Join("\n", result.Exchanges[0].RequestHeaders.Values));
    }

    [Fact]
    public async Task ListModels_StopsWhenPageIsEmpty()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"data":[],"has_more":true,"last_id":"x"}"""));

        var result = await adapter.ListModelsAsync(Profile(), CancellationToken.None);

        Assert.Empty(result.Models);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ListModels_CustomVersionHeader_IsKept_AndEnvKeyResolved()
    {
        var (adapter, handler) = Create(
            _ => FakeHttpHandler.Json("""{"data":[],"has_more":false}"""),
            name => name == "ANTHROPIC_API_KEY" ? "sk-ant-env-key-00000000" : null);
        var profile = Profile();
        profile.ApiKey = "env:ANTHROPIC_API_KEY";
        profile.Headers["anthropic-version"] = "2099-01-01";
        profile.Headers["anthropic-beta"] = "feature-x";

        await adapter.ListModelsAsync(profile, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("2099-01-01", request.Header("anthropic-version"));
        Assert.Equal("feature-x", request.Header("anthropic-beta"));
        Assert.Equal("sk-ant-env-key-00000000", request.Header("x-api-key"));
    }

    [Fact]
    public async Task ListModels_ErrorAndTransportFailure()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""", HttpStatusCode.Unauthorized));
        var (broken, _) = Create(_ => throw new HttpRequestException("socket closed"));
        var profile = Profile();
        profile.ApiKey = null;

        var result = await adapter.ListModelsAsync(profile, CancellationToken.None);
        var transport = await broken.ListModelsAsync(profile, CancellationToken.None);

        Assert.StartsWith("HTTP 401", result.Error);
        Assert.EndsWith("invalid x-api-key", result.Error);
        Assert.Equal("Model listing failed: socket closed", transport.Error);
    }

    [Fact]
    public async Task Execute_SendsMessagesBody_AndParsesAllBlockTypes()
    {
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json(MessageResponse));
        var result = new ExecutionResult();
        var prompt = new PromptDefinition { SystemPrompt = "You are precise.", UserPrompt = "What is 6*7?" };

        await adapter.ExecuteAsync(Profile(), TestData.Model("claude-opus-4-1"), prompt, ExecutionKind.Chat, result, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.anthropic.test/v1/messages", request.Uri.ToString());
        var body = request.JsonBody;
        Assert.Equal("claude-opus-4-1", (string?)body["model"]);
        Assert.Equal(AnthropicAdapter.DefaultMaxTokens, (int)body["max_tokens"]!);
        Assert.Equal(4096, (int)body["max_tokens"]!);
        Assert.Equal("You are precise.", (string?)body["system"]);
        Assert.False(body.ContainsKey("temperature"));
        Assert.False(body.ContainsKey("top_p"));
        Assert.False(body.ContainsKey("output_config"));
        var message = body["messages"]![0]!;
        Assert.Equal("user", (string?)message["role"]);
        var content = message["content"]!.AsArray();
        Assert.Single(content);
        Assert.Equal("text", (string?)content[0]!["type"]);
        Assert.Equal("What is 6*7?", (string?)content[0]!["text"]);

        Assert.StartsWith("The answer is 42.", result.Text);
        Assert.Contains("Tool use: ", result.Text);
        Assert.Contains("\"calculator\"", result.Text);
        Assert.Equal("Let me think about this.\n[redacted thinking]", result.ReasoningText!.ReplaceLineEndings("\n"));
        Assert.Equal("tool_use", result.FinishReason);
        Assert.Equal(25, result.Usage.InputTokens);
        Assert.Equal(120, result.Usage.OutputTokens);
        Assert.Equal(8, result.Usage.CachedInputTokens);
        Assert.Equal(145, result.Usage.TotalTokens);
        Assert.NotNull(result.HeadersLatencyMs);
        Assert.Equal("sk-a…mnop", result.Exchanges[0].RequestHeaders["x-api-key"]);
    }

    [Fact]
    public async Task Execute_ImageEffortSamplingAndExtraBody()
    {
        var imageBytes = new byte[] { 0xFF, 0xD8, 0xFF };
        var imagePath = temp.File("photo.JPG", imageBytes);
        var (adapter, handler) = Create(_ => FakeHttpHandler.Json("""{"content":[{"type":"text","text":"A photo."}],"stop_reason":"end_turn"}"""));
        var prompt = new PromptDefinition
        {
            UserPrompt = "Describe",
            ImagePath = imagePath,
            MaxTokens = 1000,
            Temperature = 0.5,
            TopP = 0.8,
            ReasoningEffort = " HIGH ",
            ExtraBodyJson = """{"thinking":{"type":"adaptive"},"output_config":{"format":{"type":"text"}}}""",
        };
        var result = new ExecutionResult();

        await adapter.ExecuteAsync(Profile(), TestData.Model("claude-opus-4-1"), prompt, ExecutionKind.Chat, result, CancellationToken.None);

        var body = handler.Requests[0].JsonBody;
        Assert.Equal(1000, (int)body["max_tokens"]!);
        Assert.Equal(0.5, (double)body["temperature"]!);
        Assert.Equal(0.8, (double)body["top_p"]!);
        Assert.Equal("high", (string?)body["output_config"]!["effort"]);
        Assert.Equal("text", (string?)body["output_config"]!["format"]!["type"]); // deep merge keeps effort
        Assert.Equal("adaptive", (string?)body["thinking"]!["type"]);
        Assert.False(body.ContainsKey("system"));

        var content = body["messages"]![0]!["content"]!.AsArray();
        Assert.Equal(2, content.Count);
        Assert.Equal("image", (string?)content[0]!["type"]);
        Assert.Equal("base64", (string?)content[0]!["source"]!["type"]);
        Assert.Equal("image/jpeg", (string?)content[0]!["source"]!["media_type"]);
        Assert.Equal(Convert.ToBase64String(imageBytes), (string?)content[0]!["source"]!["data"]);
        Assert.Equal("text", (string?)content[1]!["type"]);

        Assert.Equal("A photo.", result.Text);
        Assert.Null(result.ReasoningText);
        Assert.Equal("end_turn", result.FinishReason);
        Assert.Null(result.Usage.InputTokens);
    }

    [Fact]
    public async Task Execute_RefusalWithStopDetails()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"content":[],"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber","explanation":"Malware request"}}"""));
        var result = new ExecutionResult();

        await adapter.ExecuteAsync(Profile(), TestData.Model("claude"), new PromptDefinition { UserPrompt = "x" }, ExecutionKind.Chat, result, CancellationToken.None);

        Assert.Equal("[Refused: cyber - Malware request]", result.Text);
        Assert.Equal("refusal", result.FinishReason);
    }

    [Fact]
    public void ParseMessagesResponse_RefusalWithoutDetails_KeepsPartialText()
    {
        var result = new ExecutionResult();

        AnthropicAdapter.ParseMessagesResponse("""{"content":[{"type":"text","text":"Partial"}],"stop_reason":"refusal"}""", result);

        Assert.Equal("Partial\n[Refused]", result.Text);
    }

    [Fact]
    public void ParseMessagesResponse_NoContentArray()
    {
        var result = new ExecutionResult();

        AnthropicAdapter.ParseMessagesResponse("""{"stop_reason":"max_tokens","usage":{"output_tokens":3}}""", result);

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(3, result.Usage.TotalTokens);
    }

    [Fact]
    public async Task Execute_NonChatKind_Throws()
    {
        var (adapter, handler) = Create(FakeHttpHandler.NoRoute);

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            adapter.ExecuteAsync(Profile(), TestData.Model("claude"), new PromptDefinition(), ExecutionKind.Embedding, new ExecutionResult(), CancellationToken.None));

        Assert.Contains("does not support 'Embedding'", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Execute_HttpError_Throws()
    {
        var (adapter, _) = Create(_ => FakeHttpHandler.Json(
            """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""", (HttpStatusCode)529));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            adapter.ExecuteAsync(Profile(), TestData.Model("claude"), new PromptDefinition { UserPrompt = "x" }, ExecutionKind.Chat, new ExecutionResult(), CancellationToken.None));

        Assert.Equal(529, ex.StatusCode);
        Assert.EndsWith("Overloaded", ex.Message);
    }
}
