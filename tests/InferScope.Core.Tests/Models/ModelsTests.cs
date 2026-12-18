using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Testing;
using InferScope.Core.Util;

namespace InferScope.Core.Tests.Models;

public class CapabilityCatalogTests
{
    [Fact]
    public void All_CoversEveryCapabilityExactlyOnce()
    {
        var all = Enum.GetValues<ModelCapability>().Where(c => c != ModelCapability.None).ToList();

        Assert.Equal(all.Count, CapabilityCatalog.All.Count);
        Assert.Equal(all.OrderBy(c => c), CapabilityCatalog.All.Select(d => d.Capability).OrderBy(c => c));
        Assert.All(CapabilityCatalog.All, d => Assert.False(string.IsNullOrWhiteSpace(d.Description)));
    }

    [Fact]
    public void Split_ReturnsCatalogOrder()
    {
        var split = CapabilityCatalog.Split(ModelCapability.Embedding | ModelCapability.Vision | ModelCapability.Chat);

        Assert.Equal(new[] { ModelCapability.Chat, ModelCapability.Vision, ModelCapability.Embedding }, split);
        Assert.Empty(CapabilityCatalog.Split(ModelCapability.None));
    }

    [Fact]
    public void ToShortText()
    {
        Assert.Equal("Chat, Tools, Vision", CapabilityCatalog.ToShortText(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.ToolCalling));
        Assert.Equal(string.Empty, CapabilityCatalog.ToShortText(ModelCapability.None));
    }

    [Fact]
    public void Describe_UnknownFlagFallsBack()
    {
        Assert.Equal("Text to speech (TTS)", CapabilityCatalog.Describe(ModelCapability.TextToSpeech).Label);

        var unknown = CapabilityCatalog.Describe((ModelCapability)(1L << 40));
        Assert.Equal("Other", unknown.Group);
        Assert.Equal(string.Empty, unknown.Description);
    }

    [Theory]
    [InlineData("Vision", ModelCapability.Vision)]
    [InlineData("speechtotext", ModelCapability.SpeechToText)]
    [InlineData("Text to speech (TTS)", ModelCapability.TextToSpeech)]
    [InlineData("tts", ModelCapability.TextToSpeech)]
    [InlineData("STT", ModelCapability.SpeechToText)]
    [InlineData(" Tools ", ModelCapability.ToolCalling)]
    [InlineData("JSON", ModelCapability.StructuredOutput)]
    [InlineData("image", ModelCapability.ImageGeneration)]
    [InlineData("Img edit", ModelCapability.ImageEdit)]
    [InlineData("audio", ModelCapability.AudioInput)]
    [InlineData("Audio out", ModelCapability.AudioOutput)]
    [InlineData("search", ModelCapability.WebSearch)]
    [InlineData("Embed", ModelCapability.Embedding)]
    [InlineData("realtime", ModelCapability.Realtime)]
    public void TryParse_Succeeds(string text, ModelCapability expected)
    {
        Assert.True(CapabilityCatalog.TryParse(text, out var capability));
        Assert.Equal(expected, capability);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("None")]
    [InlineData("telepathy")]
    public void TryParse_Fails(string? text)
    {
        Assert.False(CapabilityCatalog.TryParse(text, out var capability));
        Assert.Equal(ModelCapability.None, capability);
    }

    [Fact]
    public void TryParse_TextAliasMeansChat()
    {
        // Friendly aliases take precedence over short labels: "text" means chat-capable models.
        Assert.True(CapabilityCatalog.TryParse("text", out var capability));
        Assert.Equal(ModelCapability.Chat, capability);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("Chat,Vision")]
    public void TryParse_RejectsNumbersAndLists(string text)
    {
        Assert.False(CapabilityCatalog.TryParse(text, out _));
    }
}

public class ExecutionKindResolverTests
{
    [Theory]
    [InlineData(ModelCapability.Chat | ModelCapability.ImageGeneration, ExecutionKind.Chat)]
    [InlineData(ModelCapability.ImageGeneration | ModelCapability.ImageEdit, ExecutionKind.ImageGeneration)]
    [InlineData(ModelCapability.TextToSpeech | ModelCapability.AudioOutput, ExecutionKind.TextToSpeech)]
    [InlineData(ModelCapability.SpeechToText | ModelCapability.AudioInput, ExecutionKind.SpeechToText)]
    [InlineData(ModelCapability.Embedding, ExecutionKind.Embedding)]
    [InlineData(ModelCapability.Rerank, ExecutionKind.Rerank)]
    [InlineData(ModelCapability.Moderation, ExecutionKind.Moderation)]
    [InlineData(ModelCapability.TextCompletion, ExecutionKind.TextCompletion)]
    [InlineData(ModelCapability.Chat | ModelCapability.TextCompletion, ExecutionKind.Chat)]
    [InlineData(ModelCapability.Realtime | ModelCapability.AudioInput, ExecutionKind.Unsupported)]
    [InlineData(ModelCapability.VideoGeneration, ExecutionKind.VideoGeneration)]
    [InlineData(ModelCapability.ImageEdit, ExecutionKind.Unsupported)]
    [InlineData(ModelCapability.None, ExecutionKind.Unsupported)]
    public void Resolve(ModelCapability caps, ExecutionKind expected) => Assert.Equal(expected, ExecutionKindResolver.Resolve(caps));

    [Fact]
    public void Resolve_PromptOverrideWins()
    {
        var model = new ModelInfo { Capabilities = ModelCapability.Chat };

        Assert.Equal(ExecutionKind.Chat, ExecutionKindResolver.Resolve(model, new PromptDefinition()));
        Assert.Equal(ExecutionKind.Embedding, ExecutionKindResolver.Resolve(model, new PromptDefinition { KindOverride = ExecutionKind.Embedding }));
    }

    [Theory]
    [InlineData(ExecutionKind.Chat, "Chat")]
    [InlineData(ExecutionKind.TextCompletion, "Completion")]
    [InlineData(ExecutionKind.ImageGeneration, "Image")]
    [InlineData(ExecutionKind.TextToSpeech, "TTS")]
    [InlineData(ExecutionKind.SpeechToText, "STT")]
    [InlineData(ExecutionKind.Embedding, "Embedding")]
    [InlineData(ExecutionKind.Rerank, "Rerank")]
    [InlineData(ExecutionKind.Moderation, "Moderation")]
    [InlineData(ExecutionKind.Unsupported, "Unsupported")]
    public void Describe(ExecutionKind kind, string expected) => Assert.Equal(expected, ExecutionKindResolver.Describe(kind));
}

public class VendorPresetsTests
{
    [Fact]
    public void Presets_HaveUniqueIdsAndValidUrls()
    {
        var presets = VendorPresets.All;

        Assert.True(presets.Count >= 15);
        Assert.Equal(presets.Count, presets.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(presets.Count, presets.Select(p => p.Name).Distinct().Count());
        foreach (var preset in presets)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Name), preset.Id);
            if (preset.Id.StartsWith("custom-", StringComparison.Ordinal))
            {
                // Custom presets deliberately carry a scheme-only placeholder the user completes.
                Assert.Equal("https://", preset.BaseUrl);
            }
            else
            {
                Assert.True(UrlBuilder.IsValidHttpUrl(preset.BaseUrl), $"{preset.Id}: {preset.BaseUrl}");
                Assert.False(preset.BaseUrl.EndsWith('/'), preset.Id);
            }

            if (preset.DocsUrl is not null)
            {
                Assert.True(UrlBuilder.IsValidHttpUrl(preset.DocsUrl), $"{preset.Id}: {preset.DocsUrl}");
            }

            if (preset.CatalogUrl is not null)
            {
                Assert.True(UrlBuilder.IsValidHttpUrl(preset.CatalogUrl), preset.Id);
            }

            Assert.Equal(preset.RequiresApiKey && !preset.Id.StartsWith("custom-", StringComparison.Ordinal), preset.ApiKeyEnvironmentVariable is not null);
            Assert.Equal(preset.Name, preset.ToString());
        }
    }

    [Fact]
    public void AnthropicStylePresets_SendVersionHeader()
    {
        foreach (var preset in VendorPresets.All.Where(p => p.ApiStyle == ApiStyle.Anthropic))
        {
            Assert.Equal(VendorPresets.AnthropicVersion, preset.DefaultHeaders["anthropic-version"]);
        }
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        Assert.Equal("OpenRouter", VendorPresets.Find("OPENROUTER")!.Name);
        Assert.Null(VendorPresets.Find("nope"));
        Assert.Null(VendorPresets.Find(null));
    }

    [Fact]
    public void CreateProfile_CopiesPresetValues()
    {
        var anthropic = VendorPresets.Find("anthropic")!;

        var profile = anthropic.CreateProfile();
        var second = anthropic.CreateProfile();

        Assert.Equal("Anthropic", profile.Name);
        Assert.Equal("anthropic", profile.PresetId);
        Assert.Equal(ApiStyle.Anthropic, profile.ApiStyle);
        Assert.Equal("https://api.anthropic.com/v1", profile.BaseUrl);
        Assert.Equal(VendorPresets.AnthropicVersion, profile.Headers["ANTHROPIC-VERSION"]);
        Assert.NotEqual(profile.Id, second.Id);
        Assert.NotSame(profile.Headers, second.Headers);
        Assert.Null(profile.ApiKey);
        Assert.True(profile.Enabled);

        var openai = VendorPresets.Find("openai")!.CreateProfile();
        Assert.True(openai.UseMaxCompletionTokens);
        Assert.Empty(openai.Headers);

        var ci = VendorPresets.Find("cheaperinference")!.CreateProfile();
        Assert.Equal("https://api.cheaperinference.com/public/models", ci.CatalogUrl);
        Assert.False(VendorPresets.Find("ollama")!.RequiresApiKey);
    }
}

public class ModelTypesTests
{
    [Theory]
    [InlineData("image/png", ".png")]
    [InlineData("IMAGE/JPEG", ".jpg")]
    [InlineData("image/jpg", ".jpg")]
    [InlineData("image/webp", ".webp")]
    [InlineData("image/gif", ".gif")]
    [InlineData("audio/mpeg", ".mp3")]
    [InlineData("audio/mp3", ".mp3")]
    [InlineData("audio/wav", ".wav")]
    [InlineData("audio/x-wav", ".wav")]
    [InlineData("audio/wave", ".wav")]
    [InlineData("audio/ogg", ".ogg")]
    [InlineData("audio/opus", ".ogg")]
    [InlineData("audio/flac", ".flac")]
    [InlineData("audio/aac", ".aac")]
    [InlineData("audio/pcm", ".pcm")]
    [InlineData("audio/L16", ".pcm")]
    [InlineData("application/octet-stream", ".bin")]
    public void MediaArtifact_FileExtension(string mime, string expected) =>
        Assert.Equal(expected, new MediaArtifact { MimeType = mime }.FileExtension);

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 1, 2 })]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7 })]
    public void MediaArtifact_ByteLengthMatchesDecodedBytes(byte[] bytes)
    {
        var artifact = MediaArtifact.FromBytes(bytes, "image/png");

        Assert.Equal(bytes.Length, artifact.ByteLength);
        Assert.Equal(bytes, artifact.GetBytes());
        Assert.Equal("image/png", artifact.MimeType);
    }

    [Fact]
    public void MediaArtifact_UrlOnly()
    {
        var artifact = new MediaArtifact { Url = "https://x.test/a.png" };

        Assert.Equal(0, artifact.ByteLength);
        Assert.Null(artifact.GetBytes());
        Assert.Equal("application/octet-stream", artifact.MimeType);
    }

    [Fact]
    public void ExecutionResult_ComputedProperties()
    {
        var result = new ExecutionResult { ProfileId = "p", ModelId = "m", Text = "hello", LatencyMs = 2000 };
        result.Usage.OutputTokens = 50;

        Assert.Equal("p::m", result.ModelKey);
        Assert.Equal("m", result.ModelName);
        Assert.Equal(5, result.OutputLength);
        Assert.Equal(25d, result.TokensPerSecond!.Value);
        Assert.False(result.IsFinished);
        Assert.Null(result.LastExchange);
        Assert.True(result.AllAssertionsPassed); // vacuous
        Assert.Equal(0, result.AssertionsPassed);
        Assert.Equal(32, result.Id.Length);

        result.ModelDisplayName = "  ";
        Assert.Equal("m", result.ModelName);
        result.ModelDisplayName = "Model M";
        Assert.Equal("Model M", result.ModelName);

        foreach (var status in new[] { ResultStatus.Succeeded, ResultStatus.Failed, ResultStatus.Cancelled })
        {
            result.Status = status;
            Assert.True(result.IsFinished);
        }

        result.Status = ResultStatus.Running;
        Assert.False(result.IsFinished);

        result.Exchanges.Add(new HttpExchange { Url = "first" });
        result.Exchanges.Add(new HttpExchange { Url = "last" });
        Assert.Equal("last", result.LastExchange!.Url);

        result.Assertions.Add(new AssertionResult { Passed = true });
        result.Assertions.Add(new AssertionResult { Passed = false });
        Assert.Equal(1, result.AssertionsPassed);
        Assert.False(result.AllAssertionsPassed);
    }

    [Theory]
    [InlineData(null, 1000.0)]
    [InlineData(0, 1000.0)]
    [InlineData(10, null)]
    [InlineData(10, 0.0)]
    public void ExecutionResult_TokensPerSecond_NullWhenUnknown(int? outputTokens, double? latency)
    {
        var result = new ExecutionResult { LatencyMs = latency };
        result.Usage.OutputTokens = outputTokens;

        Assert.Null(result.TokensPerSecond);
        Assert.Equal(0, new ExecutionResult().OutputLength);
    }

    [Fact]
    public void HttpExchange_SuccessAndToString()
    {
        Assert.True(new HttpExchange { StatusCode = 204 }.IsSuccess);
        Assert.False(new HttpExchange { StatusCode = 302 }.IsSuccess);
        Assert.False(new HttpExchange { StatusCode = 200, Error = "x" }.IsSuccess);
        Assert.Equal("POST https://x -> 500", new HttpExchange { Method = "POST", Url = "https://x", StatusCode = 500 }.ToString());
        Assert.Equal("GET https://x -> boom", new HttpExchange { Url = "https://x", Error = "boom" }.ToString());
    }

    [Fact]
    public void PromptDefinition_CloneIsDeep()
    {
        var prompt = new PromptDefinition
        {
            Name = "P",
            SystemPrompt = "s",
            UserPrompt = "u",
            Temperature = 0.1,
            TopP = 0.2,
            MaxTokens = 3,
            ReasoningEffort = "high",
            KindOverride = ExecutionKind.Rerank,
            ImagePath = "i.png",
            AudioPath = "a.wav",
            Voice = "v",
            AudioFormat = "wav",
            ImageSize = "512x512",
            RerankDocuments = "a\nb",
            ExtraBodyJson = "{}",
        };

        var clone = prompt.Clone();
        var options = InferScope.Core.Persistence.JsonDefaults.Options;
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(prompt, options), System.Text.Json.JsonSerializer.Serialize(clone, options));

        clone.UserPrompt = "changed";
        Assert.NotSame(prompt, clone);
        Assert.Equal("u", prompt.UserPrompt);
        Assert.Equal(prompt.Id, clone.Id);
        Assert.Equal(ExecutionKind.Rerank, clone.KindOverride);
        Assert.Equal("P", clone.ToString());
        Assert.Equal("Untitled prompt", new PromptDefinition().Name);
    }

    [Fact]
    public void VendorProfile_CloneCopiesHeaders()
    {
        var profile = new VendorProfile { Name = "V", BaseUrl = "https://v", ApiKey = "k", TimeoutSeconds = 30 };
        profile.Headers["X-A"] = "1";

        var clone = profile.Clone();
        clone.Headers["X-B"] = "2";
        clone.Name = "W";

        Assert.Equal(profile.Id, clone.Id);
        Assert.Equal("k", clone.ApiKey);
        Assert.Equal(30, clone.TimeoutSeconds);
        Assert.Single(profile.Headers);
        Assert.Equal("1", clone.Headers["x-a"]);
        Assert.Equal("V", profile.ToString());
        Assert.Equal(120, new VendorProfile().TimeoutSeconds);
    }

    [Fact]
    public void ModelInfo_AndModelReference()
    {
        var model = new ModelInfo { ProfileId = "p", ProfileName = "P", Id = "m", Capabilities = ModelCapability.Chat | ModelCapability.Vision };

        Assert.Equal("p::m", model.Key);
        Assert.Equal("m", model.Name);
        Assert.True(model.Has(ModelCapability.Vision));
        Assert.True(model.Has(ModelCapability.Chat | ModelCapability.Vision));
        Assert.False(model.Has(ModelCapability.Chat | ModelCapability.Embedding));
        Assert.Equal(ExecutionKind.Chat, model.DefaultKind);
        Assert.Equal("P/m", model.ToString());

        var reference = ModelReference.From(model);
        Assert.Equal("p::m", reference.Key);
        Assert.Equal("P/m", reference.ToString());
        Assert.Equal(string.Empty, new ModelReference().ModelId);
    }
}
