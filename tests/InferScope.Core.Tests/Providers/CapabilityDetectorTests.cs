using System.Text.Json;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Providers;

namespace InferScope.Core.Tests.Providers;

public class CapabilityDetectorTests
{
    private static DetectionResult Detect(string json, string id)
    {
        using var doc = JsonDocument.Parse(json);
        return CapabilityDetector.Detect(doc.RootElement.Clone(), id);
    }

    [Theory]
    [InlineData("gpt-4o", ModelCapability.Chat | ModelCapability.Vision)]
    [InlineData("whisper-1", ModelCapability.SpeechToText | ModelCapability.AudioInput)]
    [InlineData("tts-1", ModelCapability.TextToSpeech | ModelCapability.AudioOutput)]
    [InlineData("dall-e-3", ModelCapability.ImageGeneration)]
    [InlineData("gpt-image-1", ModelCapability.ImageGeneration)]
    [InlineData("text-embedding-3-small", ModelCapability.Embedding)]
    [InlineData("omni-moderation-latest", ModelCapability.Moderation)]
    [InlineData("o3-mini", ModelCapability.Chat | ModelCapability.Reasoning)]
    [InlineData("gpt-4o-realtime-preview", ModelCapability.Realtime | ModelCapability.Vision)]
    [InlineData("gpt-4o-mini-tts", ModelCapability.TextToSpeech | ModelCapability.AudioOutput | ModelCapability.Vision)]
    [InlineData("gpt-4o-transcribe", ModelCapability.SpeechToText | ModelCapability.AudioInput | ModelCapability.Vision)]
    [InlineData("gpt-4o-audio-preview", ModelCapability.Chat | ModelCapability.Vision | ModelCapability.AudioInput | ModelCapability.AudioOutput)]
    [InlineData("gpt-3.5-turbo-instruct", ModelCapability.TextCompletion)]
    [InlineData("babbage-002", ModelCapability.TextCompletion)]
    [InlineData("codestral-latest", ModelCapability.Chat | ModelCapability.Code)]
    [InlineData("sora-2", ModelCapability.VideoGeneration)]
    [InlineData("deepseek-r1", ModelCapability.Chat | ModelCapability.Reasoning)]
    [InlineData("sonar-pro", ModelCapability.Chat | ModelCapability.WebSearch)]
    [InlineData("rerank-english-v3.0", ModelCapability.Rerank)]
    [InlineData("claude-sonnet-4-5", ModelCapability.Chat | ModelCapability.Reasoning | ModelCapability.Vision)]
    [InlineData("gpt-5", ModelCapability.Chat | ModelCapability.Reasoning | ModelCapability.Vision)]
    [InlineData("llama-3.1-8b-instant", ModelCapability.Chat)]
    [InlineData("black-forest-labs/flux-1.1-pro", ModelCapability.ImageGeneration)]
    [InlineData("elevenlabs/eleven-multilingual-v2", ModelCapability.TextToSpeech | ModelCapability.AudioOutput)]
    public void NameHeuristics_WithoutMetadata(string id, ModelCapability expected)
    {
        var result = CapabilityDetector.Detect(null, id);

        Assert.Equal(expected, result.Capabilities);
        Assert.False(result.FromMetadata);
    }

    [Fact]
    public void NameHeuristics_AreCaseInsensitive_AndNullIdDefaultsToChat()
    {
        Assert.Equal(ModelCapability.SpeechToText | ModelCapability.AudioInput, CapabilityDetector.Detect(null, "Whisper-Large-V3").Capabilities);
        Assert.Equal(ModelCapability.Chat, CapabilityDetector.Detect(null, null!).Capabilities);
    }

    [Theory]
    [InlineData("chat", ModelCapability.Chat)]
    [InlineData("text_generation", ModelCapability.Chat)]
    [InlineData("multimodal", ModelCapability.Chat)]
    [InlineData("completion", ModelCapability.TextCompletion)]
    [InlineData("code", ModelCapability.Chat | ModelCapability.Code)]
    [InlineData("text-to-image", ModelCapability.ImageGeneration)]
    [InlineData("image", ModelCapability.ImageGeneration)]
    [InlineData("image-to-image", ModelCapability.ImageEdit)]
    [InlineData("text-to-video", ModelCapability.VideoGeneration)]
    [InlineData("feature-extraction", ModelCapability.Embedding)]
    [InlineData("speech", ModelCapability.TextToSpeech)]
    [InlineData("transcription", ModelCapability.SpeechToText)]
    [InlineData("automatic-speech-recognition", ModelCapability.SpeechToText)]
    [InlineData("realtime", ModelCapability.Realtime)]
    [InlineData("reranker", ModelCapability.Rerank)]
    [InlineData("moderation", ModelCapability.Moderation)]
    [InlineData("  Embeddings ", ModelCapability.Embedding)]
    [InlineData("decision", ModelCapability.None)]
    [InlineData("model", ModelCapability.None)]
    public void MapTypeString(string value, ModelCapability expected) =>
        Assert.Equal(expected, CapabilityDetector.MapTypeString(value));

    [Theory]
    [InlineData("/v1/chat/completions", ModelCapability.Chat)]
    [InlineData("/v1/messages", ModelCapability.Chat)]
    [InlineData("/v1/responses", ModelCapability.Chat)]
    [InlineData("generateContent", ModelCapability.Chat)]
    [InlineData("streamGenerateContent", ModelCapability.Chat)]
    [InlineData("/v1/images/generations", ModelCapability.ImageGeneration)]
    [InlineData("/v1/images/edits", ModelCapability.ImageEdit)]
    [InlineData("/v1/images/variations", ModelCapability.ImageEdit)]
    [InlineData("/v1/videos/generations", ModelCapability.VideoGeneration)]
    [InlineData("/v1/audio/speech", ModelCapability.TextToSpeech)]
    [InlineData("/v1/audio/transcriptions", ModelCapability.SpeechToText)]
    [InlineData("/v1/audio/translations", ModelCapability.SpeechToText)]
    [InlineData("/v1/embeddings", ModelCapability.Embedding)]
    [InlineData("embedContent", ModelCapability.Embedding)]
    [InlineData("batchEmbedContents", ModelCapability.Embedding)]
    [InlineData("/v1/rerank", ModelCapability.Rerank)]
    [InlineData("/v1/moderations", ModelCapability.Moderation)]
    [InlineData("/v1/realtime", ModelCapability.Realtime)]
    [InlineData("bidiGenerateContent", ModelCapability.Realtime)]
    [InlineData("/v1/completions", ModelCapability.TextCompletion)]
    [InlineData("completions", ModelCapability.TextCompletion)]
    [InlineData("/v1/decisions", ModelCapability.None)]
    [InlineData("countTokens", ModelCapability.None)]
    public void MapEndpoint(string endpoint, ModelCapability expected) =>
        Assert.Equal(expected, CapabilityDetector.MapEndpoint(endpoint));

    [Theory]
    [InlineData("completion_chat", ModelCapability.Chat)]
    [InlineData("completion_fim", ModelCapability.Code)]
    [InlineData("image_input", ModelCapability.Vision)]
    [InlineData("ocr", ModelCapability.Vision)]
    [InlineData("thinking", ModelCapability.Reasoning)]
    [InlineData("effort", ModelCapability.Reasoning)]
    [InlineData("tool-use", ModelCapability.ToolCalling)]
    [InlineData("function_calling", ModelCapability.ToolCalling)]
    [InlineData("structured_outputs", ModelCapability.StructuredOutput)]
    [InlineData("json_mode", ModelCapability.StructuredOutput)]
    [InlineData("web_search", ModelCapability.WebSearch)]
    [InlineData("grounding", ModelCapability.WebSearch)]
    [InlineData("video-input", ModelCapability.VideoInput)]
    [InlineData("audio-input", ModelCapability.AudioInput)]
    [InlineData("pdf_input", ModelCapability.FileInput)]
    [InlineData("file-input", ModelCapability.FileInput)]
    [InlineData("image-edit", ModelCapability.ImageEdit)]
    [InlineData("image_generation", ModelCapability.ImageGeneration)]
    [InlineData("audio-output", ModelCapability.AudioOutput)]
    [InlineData("websockets", ModelCapability.Realtime)]
    [InlineData("embedding", ModelCapability.Embedding)]
    [InlineData("classification", ModelCapability.Moderation)]
    [InlineData("rerank", ModelCapability.Rerank)]
    [InlineData("context-128k", ModelCapability.None)]
    [InlineData("batch", ModelCapability.None)]
    public void MapToken(string token, ModelCapability expected) =>
        Assert.Equal(expected, CapabilityDetector.MapToken(token));

    [Fact]
    public void TypeFields_AreRead()
    {
        Assert.Equal(ModelCapability.Embedding, Detect("""{"type":"embedding"}""", "x").Capabilities);
        Assert.Equal(ModelCapability.SpeechToText, Detect("""{"task":"automatic-speech-recognition"}""", "x").Capabilities);
        Assert.Equal(ModelCapability.ImageGeneration, Detect("""{"pipeline_tag":"text-to-image"}""", "x").Capabilities);
        Assert.Equal(ModelCapability.Rerank, Detect("""{"category":"reranker"}""", "x").Capabilities);
        Assert.True(Detect("""{"model_type":"speech"}""", "x").FromMetadata);
    }

    [Fact]
    public void ModalityArrowString_MapsInputsAndOutputs()
    {
        var result = Detect("""{"modality":"text+image+file+audio+video->text+image+audio"}""", "x");

        Assert.Equal(
            ModelCapability.Chat | ModelCapability.Vision | ModelCapability.FileInput | ModelCapability.AudioInput |
            ModelCapability.VideoInput | ModelCapability.ImageGeneration | ModelCapability.AudioOutput,
            result.Capabilities);
    }

    [Fact]
    public void ModalityArrays_MapEmbeddingAndVideoOutputs()
    {
        Assert.Equal(ModelCapability.Embedding, Detect("""{"output_modalities":["embeddings"]}""", "x").Capabilities);
        Assert.Equal(ModelCapability.VideoGeneration | ModelCapability.Vision,
            Detect("""{"architecture":{"input_modalities":["images"],"output_modalities":["video"]}}""", "x").Capabilities);
    }

    [Fact]
    public void BooleanFlags_AreRead_AndFalseIsIgnored()
    {
        var result = Detect(
            """
            {"supports_vision":true,"supports_function_calling":true,"supports_pdf":true,"supports_web_search":true,
             "supports_json_mode":true,"supports_audio":true,"supports_video":true,"supports_reasoning":false}
            """, "x");

        Assert.Equal(
            ModelCapability.Chat | ModelCapability.Vision | ModelCapability.ToolCalling | ModelCapability.FileInput | ModelCapability.WebSearch |
            ModelCapability.StructuredOutput | ModelCapability.AudioInput | ModelCapability.VideoInput,
            result.Capabilities);
        Assert.True(result.FromMetadata);
    }

    [Fact]
    public void ImageEditFlag_IsAPrimaryKind_SoNoChatDefault()
    {
        var result = Detect("""{"supports_image_edit":true}""", "x");

        Assert.Equal(ModelCapability.ImageEdit, result.Capabilities);
        Assert.Equal(ExecutionKind.Unsupported, ExecutionKindResolver.Resolve(result.Capabilities));
    }

    [Fact]
    public void SupportedParameters_MapToTraits()
    {
        var result = Detect("""{"supported_parameters":["tools","reasoning_effort","response_format","web_search_options","seed"]}""", "x");

        Assert.Equal(
            ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Reasoning | ModelCapability.StructuredOutput | ModelCapability.WebSearch,
            result.Capabilities);
    }

    [Fact]
    public void FeaturesAndTags_MapToTraits()
    {
        var result = Detect("""{"features":["image-input","tool-use"],"tags":["reasoning","context-1m"]}""", "x");

        Assert.Equal(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.ToolCalling | ModelCapability.Reasoning, result.Capabilities);
    }

    [Fact]
    public void AnthropicCapabilitiesObject_OnlySupportedEntriesCount()
    {
        var result = Detect(
            """
            {"type":"model","id":"claude-opus-4-1","capabilities":{
              "image_input":{"supported":true},
              "thinking":{"supported":true,"types":{"enabled":{"supported":true}}},
              "pdf_input":{"supported":true},
              "structured_outputs":{"supported":false},
              "effort":{"supported":false},
              "citations":{"supported":true}}}
            """, "claude-opus-4-1");

        Assert.Equal(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.Reasoning | ModelCapability.FileInput, result.Capabilities);
        Assert.True(result.FromMetadata);
    }

    [Fact]
    public void MistralCapabilityBooleans()
    {
        var chat = Detect("""{"capabilities":{"completion_chat":true,"completion_fim":false,"function_calling":true,"vision":true,"classification":false}}""", "mistral-large-latest");
        var fim = Detect("""{"capabilities":{"completion_chat":true,"completion_fim":true,"function_calling":true,"vision":false}}""", "codestral-latest");
        var moderation = Detect("""{"capabilities":{"completion_chat":false,"classification":true}}""", "mistral-moderation-latest");

        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Vision, chat.Capabilities);
        Assert.Equal(ModelCapability.Chat | ModelCapability.ToolCalling | ModelCapability.Code, fim.Capabilities);
        Assert.Equal(ModelCapability.Moderation, moderation.Capabilities);
        Assert.Equal(ExecutionKind.Moderation, ExecutionKindResolver.Resolve(moderation.Capabilities));
    }

    [Fact]
    public void CapabilityStringArray_NonStringsIgnored()
    {
        var result = Detect("""{"capabilities":["chat","vision","tools",42,null]}""", "x");

        Assert.Equal(ModelCapability.Chat | ModelCapability.Vision | ModelCapability.ToolCalling, result.Capabilities);
    }

    [Fact]
    public void CapabilitiesOfUnexpectedKind_AreIgnored()
    {
        var result = Detect("""{"capabilities":"chat"}""", "whisper-1");

        Assert.Equal(ModelCapability.SpeechToText | ModelCapability.AudioInput, result.Capabilities);
        Assert.False(result.FromMetadata);
    }

    [Fact]
    public void GeminiGenerationMethods()
    {
        Assert.Equal(ModelCapability.Chat, Detect("""{"supportedGenerationMethods":["generateContent","countTokens"]}""", "gemini-flash-lite").Capabilities);
        Assert.Equal(ModelCapability.Embedding, Detect("""{"supportedGenerationMethods":["embedContent","countTextTokens"]}""", "text-embedding-004").Capabilities);
        Assert.Equal(ModelCapability.Realtime, Detect("""{"supportedGenerationMethods":["bidiGenerateContent"]}""", "gemini-live").Capabilities);
    }

    [Fact]
    public void OnlyUnmappedEndpoints_DoNotDefaultToChat()
    {
        var result = Detect("""{"endpoint":"/v1/decisions","supported_endpoints":["/v1/decisions"]}""", "bison-1");

        Assert.Equal(ModelCapability.None, result.Capabilities);
        Assert.Equal(ExecutionKind.Unsupported, ExecutionKindResolver.Resolve(result.Capabilities));
    }

    [Fact]
    public void UnmappedEndpointNextToMappedOne_StillCountsAsKnown()
    {
        var result = Detect("""{"endpoints":["/v1/decisions","/v1/chat/completions"]}""", "x");

        Assert.Equal(ModelCapability.Chat, result.Capabilities);
    }

    [Fact]
    public void WhenMetadataPresent_OnlyCodeTraitComesFromName()
    {
        // Metadata says it is a chat model; the name would suggest reasoning + vision, but metadata wins.
        var reasoningName = Detect("""{"type":"chat"}""", "o3-mini");
        var codeName = Detect("""{"type":"chat"}""", "devstral-small");

        Assert.Equal(ModelCapability.Chat, reasoningName.Capabilities);
        Assert.Equal(ModelCapability.Chat | ModelCapability.Code, codeName.Capabilities);
    }

    [Fact]
    public void TraitOnlyMetadata_UsesNameForPrimaryKind()
    {
        var result = Detect("""{"supports_vision":true}""", "dall-e-3");

        Assert.Equal(ModelCapability.ImageGeneration | ModelCapability.Vision, result.Capabilities);
        Assert.True(result.FromMetadata);
    }

    [Fact]
    public void NonObjectMetadata_IsIgnored()
    {
        var result = Detect("""["chat"]""", "tts-1");

        Assert.Equal(ModelCapability.TextToSpeech | ModelCapability.AudioOutput, result.Capabilities);
        Assert.False(result.FromMetadata);
    }

    [Fact]
    public void PrimaryKinds_ContainsInvocationKindsButNoTraits()
    {
        Assert.True(CapabilityDetector.PrimaryKinds.HasFlag(ModelCapability.Chat));
        Assert.True(CapabilityDetector.PrimaryKinds.HasFlag(ModelCapability.Realtime));
        Assert.False(CapabilityDetector.PrimaryKinds.HasFlag(ModelCapability.Vision));
        Assert.False(CapabilityDetector.PrimaryKinds.HasFlag(ModelCapability.Reasoning));
    }
}
