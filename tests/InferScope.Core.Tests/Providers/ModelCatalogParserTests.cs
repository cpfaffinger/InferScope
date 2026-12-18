using System.Text.Json;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Providers;

public class ModelCatalogParserTests
{
    private static readonly VendorProfile Profile = TestData.Profile();

    private static Dictionary<string, ModelInfo> ParseById(string json) =>
        ModelCatalogParser.Parse(json, Profile).ToDictionary(m => m.Id);

    // ---------- Real vendor payloads (fixtures extracted from downloaded catalogs) ----------

    [Fact]
    public void MartLlm_VisionReasoningChatModel()
    {
        var models = ParseById(TestData.Fixture("martllm-models.json"));
        var m = models["abliteration-ai/abliteration-abliterated-model-large-flash"];

        Assert.Equal(
            ModelCapability.Chat | ModelCapability.Vision | ModelCapability.Reasoning | ModelCapability.ToolCalling | ModelCapability.StructuredOutput,
            m.Capabilities);
        Assert.True(m.CapabilitiesFromMetadata);
        Assert.Equal(ExecutionKind.Chat, m.DefaultKind);
        Assert.Equal("Abliterated Large Flash", m.DisplayName);
        Assert.Equal("Abliterated Large Flash", m.Name);
        Assert.Equal("Abliteration AI", m.OwnedBy);
        Assert.Equal(1_000_000, m.ContextLength);
        Assert.Equal(131_072, m.MaxOutputTokens);
        Assert.Equal(0.703125m, m.InputPricePerMTok);
        Assert.Equal(1.40625m, m.OutputPricePerMTok);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1792953347), m.Created);
        Assert.Equal(Profile.Id, m.ProfileId);
        Assert.Equal(Profile.Name, m.ProfileName);
        Assert.Contains("\"supports_vision\": true", m.RawJson);
    }

    [Fact]
    public void MartLlm_TextOnlyModel_HasNoVisionOrReasoning()
    {
        var m = ParseById(TestData.Fixture("martllm-models.json"))["amazon/nova-micro"];

        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.StructuredOutput, m.Capabilities);
        Assert.Equal(0.030625m, m.InputPricePerMTok);
        Assert.Equal(0.1225m, m.OutputPricePerMTok);
        Assert.Equal(8192, m.MaxOutputTokens);
    }

    [Fact]
    public void CheaperInference_AllModelTypesResolveToTheRightKind()
    {
        var models = ParseById(TestData.Fixture("cheaperinference-catalog.json"));

        Assert.Equal(11, models.Count);
        Assert.All(models.Values, m => Assert.True(m.CapabilitiesFromMetadata, m.Id));

        Assert.Equal(ExecutionKind.Chat, models["abliteration-abliterated-model-large-flash"].DefaultKind);
        Assert.Equal(ExecutionKind.ImageGeneration, models["flux-2-flex"].DefaultKind);
        Assert.Equal(ExecutionKind.ImageGeneration, models["firered-image"].DefaultKind);
        Assert.Equal(ExecutionKind.VideoGeneration, models["cosmos-predict"].DefaultKind);
        Assert.Equal(ExecutionKind.Embedding, models["all-minilm-l12-v2"].DefaultKind);
        Assert.Equal(ExecutionKind.TextToSpeech, models["assemblyai-tts-1"].DefaultKind);
        Assert.Equal(ExecutionKind.SpeechToText, models["fal-wizper"].DefaultKind);
        Assert.Equal(ExecutionKind.Unsupported, models["bison-1"].DefaultKind);
        Assert.Equal(ExecutionKind.Unsupported, models["eleven-realtime-v1-max"].DefaultKind);
        Assert.Equal(ExecutionKind.Rerank, models["rerank-2.5"].DefaultKind);
        Assert.Equal(ExecutionKind.Unsupported, models["extract-1"].DefaultKind);
    }

    [Fact]
    public void CheaperInference_ChatModelTraitsAndPricing()
    {
        var m = ParseById(TestData.Fixture("cheaperinference-catalog.json"))["abliteration-abliterated-model-large-flash"];

        Assert.Equal(
            ModelCapability.Chat | ModelCapability.TextCompletion | ModelCapability.Vision | ModelCapability.Reasoning |
            ModelCapability.ToolCalling | ModelCapability.StructuredOutput | ModelCapability.WebSearch,
            m.Capabilities);
        Assert.Equal(0.823836m, m.InputPricePerMTok);
        Assert.Equal(1.647672m, m.OutputPricePerMTok);
        Assert.Equal("Abliteration AI", m.OwnedBy);
        Assert.Equal(1_000_000, m.ContextLength);
        Assert.Equal(131_072, m.MaxOutputTokens);
    }

    [Fact]
    public void CheaperInference_MediaModelsDetails()
    {
        var models = ParseById(TestData.Fixture("cheaperinference-catalog.json"));

        Assert.Equal(ModelCapability.ImageGeneration | ModelCapability.ImageEdit, models["flux-2-flex"].Capabilities);
        Assert.Equal(ModelCapability.ImageGeneration | ModelCapability.ImageEdit | ModelCapability.Vision | ModelCapability.StructuredOutput,
            models["firered-image"].Capabilities);
        Assert.Equal(ModelCapability.VideoGeneration | ModelCapability.Vision | ModelCapability.VideoInput, models["cosmos-predict"].Capabilities);
        Assert.Equal(ModelCapability.TextToSpeech, models["assemblyai-tts-1"].Capabilities);
        Assert.Equal(ModelCapability.SpeechToText | ModelCapability.AudioInput | ModelCapability.StructuredOutput, models["fal-wizper"].Capabilities);
        Assert.Equal(ModelCapability.Realtime | ModelCapability.AudioInput, models["eleven-realtime-v1-max"].Capabilities);
        Assert.Equal(ModelCapability.Rerank, models["rerank-2.5"].Capabilities);
        Assert.Equal(ModelCapability.Embedding, models["all-minilm-l12-v2"].Capabilities);
        Assert.Equal(0.00495m, models["all-minilm-l12-v2"].InputPricePerMTok);
        Assert.Equal(0m, models["all-minilm-l12-v2"].OutputPricePerMTok);
        Assert.Equal(512, models["all-minilm-l12-v2"].MaxOutputTokens);
        Assert.Null(models["all-minilm-l12-v2"].ContextLength);
    }

    [Fact]
    public void CheaperInference_DecisionModel_IsUnsupportedAndNotChat()
    {
        var m = ParseById(TestData.Fixture("cheaperinference-catalog.json"))["bison-1"];

        Assert.False(m.Has(ModelCapability.Chat));
        Assert.True(m.Has(ModelCapability.Vision));
        Assert.Equal(ModelCapability.Vision, m.Capabilities);
        Assert.Equal(ExecutionKind.Unsupported, m.DefaultKind);
        Assert.Equal(131_072, m.ContextLength);
    }

    [Fact]
    public void OpenRouter_ModalitiesParametersPricing()
    {
        var models = ParseById(TestData.Fixture("openrouter-models.json"));
        var flash = models["mistralai/mistral-5-flash"];

        Assert.True(flash.Has(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.Reasoning | ModelCapability.ToolCalling | ModelCapability.StructuredOutput));
        Assert.False(flash.Has(ModelCapability.ImageGeneration));
        Assert.Equal("Mistral: Mistral 5 Flash", flash.DisplayName);
        Assert.Null(flash.OwnedBy);
        Assert.Equal(1_048_576, flash.ContextLength);
        Assert.Equal(262_144, flash.MaxOutputTokens);
        Assert.Equal(0.084m, flash.InputPricePerMTok);
        Assert.Equal(0.24m, flash.OutputPricePerMTok);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797522689), flash.Created);
        Assert.NotNull(flash.Description);
    }

    [Fact]
    public void OpenRouter_MultimodalOutputs()
    {
        var models = ParseById(TestData.Fixture("openrouter-models.json"));

        var textOnly = models["scaledown/toolcall-fast:free"];
        Assert.True(textOnly.Has(ModelCapability.Chat | ModelCapability.ToolCalling));
        Assert.False(textOnly.Has(ModelCapability.Vision));
        Assert.Equal(0m, textOnly.InputPricePerMTok);

        var imageOut = models["google/gemini-nano-banana-3"];
        Assert.True(imageOut.Has(ModelCapability.Chat | ModelCapability.ImageGeneration | ModelCapability.Vision | ModelCapability.Reasoning));
        Assert.Equal(ExecutionKind.Chat, imageOut.DefaultKind);

        var audio = models["google/lyria-4"];
        Assert.True(audio.Has(ModelCapability.AudioInput | ModelCapability.AudioOutput | ModelCapability.Chat));

        var video = models["google/gemini-omni-1.2-flash"];
        Assert.True(video.Has(ModelCapability.VideoGeneration | ModelCapability.VideoInput | ModelCapability.Vision | ModelCapability.Chat));

        var omni = models["meta/muse-ember-1.1"];
        Assert.True(omni.Has(ModelCapability.Vision | ModelCapability.FileInput | ModelCapability.AudioInput | ModelCapability.VideoInput));
        Assert.Equal(ExecutionKind.Chat, omni.DefaultKind);
    }

    // ---------- Synthetic vendor shapes ----------

    [Fact]
    public void PlainOpenAIList_UsesNameHeuristics()
    {
        const string json = """
            {"object":"list","data":[
              {"id":"gpt-4o","object":"model","created":1715367049,"owned_by":"system"},
              {"id":"whisper-1","object":"model","owned_by":"openai-internal"},
              {"id":"tts-1","object":"model","owned_by":"openai"},
              {"id":"dall-e-3","object":"model","owned_by":"system"},
              {"id":"text-embedding-3-small","object":"model","owned_by":"system"},
              {"id":"omni-moderation-latest","object":"model","owned_by":"system"},
              {"id":"o3-mini","object":"model","owned_by":"system"},
              {"id":"gpt-4o-realtime-preview","object":"model","owned_by":"system"},
              {"id":"gpt-3.5-turbo-instruct","object":"model","owned_by":"system"}
            ]}
            """;

        var models = ParseById(json);

        Assert.Equal(9, models.Count);
        Assert.All(models.Values, m => Assert.False(m.CapabilitiesFromMetadata));
        Assert.Equal(ExecutionKind.Chat, models["gpt-4o"].DefaultKind);
        Assert.True(models["gpt-4o"].Has(ModelCapability.Vision));
        Assert.Equal("system", models["gpt-4o"].OwnedBy);
        Assert.Null(models["gpt-4o"].DisplayName);
        Assert.Equal("gpt-4o", models["gpt-4o"].Name);
        Assert.Equal(ExecutionKind.SpeechToText, models["whisper-1"].DefaultKind);
        Assert.Equal(ExecutionKind.TextToSpeech, models["tts-1"].DefaultKind);
        Assert.Equal(ExecutionKind.ImageGeneration, models["dall-e-3"].DefaultKind);
        Assert.Equal(ExecutionKind.Embedding, models["text-embedding-3-small"].DefaultKind);
        Assert.Equal(ExecutionKind.Moderation, models["omni-moderation-latest"].DefaultKind);
        Assert.Equal(ExecutionKind.Chat, models["o3-mini"].DefaultKind);
        Assert.True(models["o3-mini"].Has(ModelCapability.Reasoning));
        Assert.Equal(ExecutionKind.Unsupported, models["gpt-4o-realtime-preview"].DefaultKind);
        Assert.Equal(ExecutionKind.TextCompletion, models["gpt-3.5-turbo-instruct"].DefaultKind);
        Assert.Null(models["gpt-4o"].InputPricePerMTok);
    }

    [Fact]
    public void AnthropicModelsShape()
    {
        const string json = """
            {"data":[
              {"type":"model","id":"claude-opus-4-1-20250805","display_name":"Claude Opus 4.1","created_at":"2025-08-05T00:00:00Z",
               "max_input_tokens":200000,"max_tokens":32000,
               "capabilities":{"image_input":{"supported":true},"thinking":{"supported":true,"types":{"adaptive":{"supported":false}}},"pdf_input":{"supported":true}}}
            ],"has_more":false,"first_id":"claude-opus-4-1-20250805","last_id":"claude-opus-4-1-20250805"}
            """;

        var m = Assert.Single(ModelCatalogParser.Parse(json, Profile));

        Assert.Equal("claude-opus-4-1-20250805", m.Id);
        Assert.Equal("Claude Opus 4.1", m.DisplayName);
        Assert.Equal(new DateTimeOffset(2025, 8, 5, 0, 0, 0, TimeSpan.Zero), m.Created);
        Assert.Equal(200_000, m.ContextLength);
        Assert.Equal(32_000, m.MaxOutputTokens);
        Assert.Equal(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.Reasoning | ModelCapability.FileInput, m.Capabilities);
        Assert.True(m.CapabilitiesFromMetadata);
    }

    [Fact]
    public void MistralShape_NameBecomesDisplayName()
    {
        const string json = """
            {"object":"list","data":[
              {"id":"mistral-large-latest","object":"model","created":1700000000,"owned_by":"mistralai","name":"mistral-large-2411",
               "description":"Top-tier model","max_context_length":131072,"aliases":["mistral-large-2411"],"type":"base",
               "capabilities":{"completion_chat":true,"completion_fim":false,"function_calling":true,"fine_tuning":false,"vision":true,"classification":false}},
              {"id":"mistral-embed","object":"model","name":"mistral-embed","type":"base","capabilities":{"completion_chat":false,"function_calling":false}}
            ]}
            """;

        var models = ParseById(json);
        var large = models["mistral-large-latest"];

        Assert.Equal("mistral-large-2411", large.DisplayName);
        Assert.Equal("Top-tier model", large.Description);
        Assert.Equal("mistralai", large.OwnedBy);
        Assert.Equal(131_072, large.ContextLength);
        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Vision, large.Capabilities);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), large.Created);

        // Same name as id => no display name; no supported capability => name heuristics.
        var embed = models["mistral-embed"];
        Assert.Null(embed.DisplayName);
        Assert.Equal(ModelCapability.Embedding, embed.Capabilities);
        Assert.False(embed.CapabilitiesFromMetadata);
    }

    [Fact]
    public void GeminiNativeShape_StripsModelsPrefix()
    {
        const string json = """
            {"models":[
              {"name":"models/gemini-2.5-pro","displayName":"Gemini 2.5 Pro","description":"Thinking model","inputTokenLimit":1048576,"outputTokenLimit":65536,
               "supportedGenerationMethods":["generateContent","countTokens","createCachedContent"]},
              {"name":"models/text-embedding-004","displayName":"Text Embedding 004","inputTokenLimit":2048,"outputTokenLimit":1,
               "supportedGenerationMethods":["embedContent"]}
            ],"nextPageToken":"abc"}
            """;

        var models = ParseById(json);

        var pro = models["gemini-2.5-pro"];
        Assert.Equal("Gemini 2.5 Pro", pro.DisplayName);
        Assert.Equal(1_048_576, pro.ContextLength);
        Assert.Equal(65_536, pro.MaxOutputTokens);
        Assert.Equal(ExecutionKind.Chat, pro.DefaultKind);
        Assert.Equal(ExecutionKind.Embedding, models["text-embedding-004"].DefaultKind);
    }

    [Fact]
    public void StringArrays_AreAccepted_BlankEntriesSkipped()
    {
        var bare = ModelCatalogParser.Parse("""["llama3:8b","nomic-embed-text",""," "]""", Profile);

        Assert.Equal(new[] { "llama3:8b", "nomic-embed-text" }, bare.Select(m => m.Id));
        Assert.Equal(ExecutionKind.Chat, bare[0].DefaultKind);
        Assert.Equal(ExecutionKind.Embedding, bare[1].DefaultKind);
        Assert.Equal("\"llama3:8b\"", bare[0].RawJson);

        var mixed = ModelCatalogParser.Parse("""{"data":["a", 5, {"id":""}, {"object":"model"}, null]}""", Profile);
        Assert.Equal("a", Assert.Single(mixed).Id);
    }

    [Fact]
    public void DuplicateIds_AreDeduplicatedCaseInsensitively()
    {
        var models = ModelCatalogParser.Parse("""{"data":[{"id":"GPT-4o"},{"id":"gpt-4o"},{"id":"o1"}]}""", Profile);

        Assert.Equal(new[] { "GPT-4o", "o1" }, models.Select(m => m.Id));
    }

    [Theory]
    [InlineData("""{"items":[{"id":"x"}]}""")]
    [InlineData("""{"results":[{"id":"x"}]}""")]
    [InlineData("""{"data":{"models":[{"id":"x"}]}}""")]
    [InlineData("""[{"model":"x"}]""")]
    [InlineData("""[{"slug":"x"}]""")]
    [InlineData("""[{"name":"x"}]""")]
    [InlineData("""{"data":[{"id":"x"},],}""")]
    public void AlternativeEnvelopesAndIdFields(string json)
    {
        Assert.Equal("x", Assert.Single(ModelCatalogParser.Parse(json, Profile)).Id);
    }

    [Theory]
    [InlineData("""{"object":"list"}""")]
    [InlineData("""{"data":"nope"}""")]
    [InlineData("42")]
    public void UnknownShapes_YieldNoModels(string json) =>
        Assert.Empty(ModelCatalogParser.Parse(json, Profile));

    [Fact]
    public void InvalidJson_Throws() =>
        Assert.ThrowsAny<JsonException>(() => ModelCatalogParser.Parse("{not json", Profile));

    [Theory]
    [InlineData("""{"created":1700000000}""", 1700000000L)]
    [InlineData("""{"created":1700000000000}""", 1700000000L)]
    [InlineData("""{"created_at":"2023-11-14T22:13:20Z"}""", 1700000000L)]
    [InlineData("""{"createdAt":"2023-11-14T22:13:20"}""", 1700000000L)]
    [InlineData("""{"created":0,"created_at":"2023-11-14T22:13:20+00:00"}""", 1700000000L)]
    public void ParseCreated_SecondsMillisecondsIso(string json, long expectedUnixSeconds)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expectedUnixSeconds), ModelCatalogParser.ParseCreated(doc.RootElement));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"created":"not a date"}""")]
    [InlineData("""{"created":-5}""")]
    [InlineData("""{"created":true}""")]
    public void ParseCreated_InvalidValues_AreNull(string json)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.Null(ModelCatalogParser.ParseCreated(doc.RootElement));
    }

    [Theory]
    [InlineData("""{"input_per_million":"0.5","output_per_million":"1.5"}""", "0.5", "1.5")] // CheaperInference
    [InlineData("""{"input_per_million":2}""", "2", null)]
    [InlineData("""{"pricing":{"input_usd":0.703125,"output_usd":1.40625,"prompt":"0.000009","unit":"1M tokens"}}""", "0.703125", "1.40625")] // MartLLM
    [InlineData("""{"pricing":{"prompt":"0.000003","completion":"0.000015"}}""", "3", "15")] // OpenRouter per token
    [InlineData("""{"pricing":{"completion":"0.000002"}}""", null, "2")]
    [InlineData("""{"pricing":{"input":0.88,"output":0.88}}""", "0.88", "0.88")] // Together
    [InlineData("""{"pricing":{"currency":"USD"}}""", null, null)]
    [InlineData("""{}""", null, null)]
    public void ParsePricing_AllShapes(string json, string? input, string? output)
    {
        using var doc = JsonDocument.Parse(json);

        var (i, o) = ModelCatalogParser.ParsePricing(doc.RootElement);

        Assert.Equal(input is null ? null : decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture), i);
        Assert.Equal(output is null ? null : decimal.Parse(output, System.Globalization.CultureInfo.InvariantCulture), o);
    }

    // ---------- MergeCatalog ----------

    [Fact]
    public void MergeCatalog_EnrichesThinListFromCheaperInferenceCatalog()
    {
        var list = ModelCatalogParser.Parse(
            """
            {"data":[
              {"id":"abliteration-abliterated-model-large-flash","object":"model","owned_by":"system"},
              {"id":"bison-1","object":"model"},
              {"id":"gateway/rerank-2.5","object":"model"},
              {"id":"unknown-model","object":"model"}
            ]}
            """, Profile);
        var catalog = ModelCatalogParser.Parse(TestData.Fixture("cheaperinference-catalog.json"), Profile);

        // Before merging, the thin list relies on heuristics.
        Assert.Equal(ExecutionKind.Chat, list.Single(m => m.Id == "bison-1").DefaultKind);

        ModelCatalogParser.MergeCatalog(list, catalog);
        var byId = list.ToDictionary(m => m.Id);

        var chat = byId["abliteration-abliterated-model-large-flash"];
        Assert.True(chat.CapabilitiesFromMetadata);
        Assert.True(chat.Has(ModelCapability.Vision | ModelCapability.Reasoning | ModelCapability.WebSearch));
        Assert.Equal(0.823836m, chat.InputPricePerMTok);
        Assert.Equal("system", chat.OwnedBy); // list value wins
        Assert.Equal(1_000_000, chat.ContextLength);
        using (var raw = JsonDocument.Parse(chat.RawJson!))
        {
            Assert.Equal("system", raw.RootElement.GetProperty("list").GetProperty("owned_by").GetString());
            Assert.Equal("text", raw.RootElement.GetProperty("catalog").GetProperty("model_type").GetString());
        }

        Assert.Equal(ExecutionKind.Unsupported, byId["bison-1"].DefaultKind);
        Assert.Equal(ExecutionKind.Rerank, byId["gateway/rerank-2.5"].DefaultKind);
        Assert.Equal(0.0427m, byId["gateway/rerank-2.5"].InputPricePerMTok);

        var unknown = byId["unknown-model"];
        Assert.False(unknown.CapabilitiesFromMetadata);
        Assert.Equal(ModelCapability.Chat, unknown.Capabilities);
        Assert.DoesNotContain("catalog", unknown.RawJson);
    }

    [Fact]
    public void MergeCatalog_UnionsWhenBothHaveMetadata_AndMatchesCatalogTail()
    {
        var list = new List<ModelInfo>
        {
            new() { Id = "my-model", Capabilities = ModelCapability.Chat | ModelCapability.ToolCalling, CapabilitiesFromMetadata = true, DisplayName = "Mine" },
            new() { Id = "heuristic", Capabilities = ModelCapability.Chat },
        };
        var catalog = new List<ModelInfo>
        {
            new() { Id = "vendor/my-model", Capabilities = ModelCapability.Chat | ModelCapability.Vision, CapabilitiesFromMetadata = true, DisplayName = "Catalog", Description = "desc", Created = DateTimeOffset.UnixEpoch, MaxOutputTokens = 99, OutputPricePerMTok = 4m },
            new() { Id = "heuristic", Capabilities = ModelCapability.Embedding, CapabilitiesFromMetadata = false, OwnedBy = "acme" },
        };

        ModelCatalogParser.MergeCatalog(list, catalog);

        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Vision, list[0].Capabilities);
        Assert.Equal("Mine", list[0].DisplayName);
        Assert.Equal("desc", list[0].Description);
        Assert.Equal(99, list[0].MaxOutputTokens);
        Assert.Equal(4m, list[0].OutputPricePerMTok);
        Assert.Equal(DateTimeOffset.UnixEpoch, list[0].Created);
        Assert.Contains("\"list\": null", list[0].RawJson);

        // Catalog without metadata does not override heuristics but still contributes fields.
        Assert.Equal(ModelCapability.Chat, list[1].Capabilities);
        Assert.False(list[1].CapabilitiesFromMetadata);
        Assert.Equal("acme", list[1].OwnedBy);
    }
}
