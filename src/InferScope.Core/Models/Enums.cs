namespace InferScope.Core.Models;

/// <summary>Wire protocol spoken by a vendor endpoint.</summary>
public enum ApiStyle
{
    /// <summary>OpenAI-compatible REST API (/models, /chat/completions, /images/generations, ...).</summary>
    OpenAICompatible,

    /// <summary>Anthropic Messages API (/models, /messages).</summary>
    Anthropic,
}

/// <summary>Capabilities a model can have. A model usually combines one primary kind with several traits.</summary>
[Flags]
public enum ModelCapability : long
{
    None = 0,
    Chat = 1L << 0,
    TextCompletion = 1L << 1,
    Vision = 1L << 2,
    Reasoning = 1L << 3,
    ToolCalling = 1L << 4,
    StructuredOutput = 1L << 5,
    WebSearch = 1L << 6,
    ImageGeneration = 1L << 7,
    ImageEdit = 1L << 8,
    VideoGeneration = 1L << 9,
    TextToSpeech = 1L << 10,
    SpeechToText = 1L << 11,
    AudioInput = 1L << 12,
    AudioOutput = 1L << 13,
    Embedding = 1L << 14,
    Rerank = 1L << 15,
    Moderation = 1L << 16,
    Realtime = 1L << 17,
    FileInput = 1L << 18,
    VideoInput = 1L << 19,
    Code = 1L << 20,
}

/// <summary>How a model is invoked.</summary>
public enum ExecutionKind
{
    Chat,
    TextCompletion,
    ImageGeneration,
    TextToSpeech,
    SpeechToText,
    Embedding,
    Rerank,
    Moderation,
    VideoGeneration,
    Unsupported,
}

/// <summary>Lifecycle state of a single execution.</summary>
public enum ResultStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}
