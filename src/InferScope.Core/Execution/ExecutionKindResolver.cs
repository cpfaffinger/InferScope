using InferScope.Core.Models;

namespace InferScope.Core.Execution;

/// <summary>Chooses how a model is invoked.</summary>
public static class ExecutionKindResolver
{
    public static ExecutionKind Resolve(ModelCapability caps)
    {
        if (caps.HasFlag(ModelCapability.Chat))
        {
            return ExecutionKind.Chat;
        }

        if (caps.HasFlag(ModelCapability.ImageGeneration))
        {
            return ExecutionKind.ImageGeneration;
        }

        if (caps.HasFlag(ModelCapability.VideoGeneration))
        {
            return ExecutionKind.VideoGeneration;
        }

        if (caps.HasFlag(ModelCapability.TextToSpeech))
        {
            return ExecutionKind.TextToSpeech;
        }

        if (caps.HasFlag(ModelCapability.SpeechToText))
        {
            return ExecutionKind.SpeechToText;
        }

        if (caps.HasFlag(ModelCapability.Embedding))
        {
            return ExecutionKind.Embedding;
        }

        if (caps.HasFlag(ModelCapability.Rerank))
        {
            return ExecutionKind.Rerank;
        }

        if (caps.HasFlag(ModelCapability.Moderation))
        {
            return ExecutionKind.Moderation;
        }

        if (caps.HasFlag(ModelCapability.TextCompletion))
        {
            return ExecutionKind.TextCompletion;
        }

        return ExecutionKind.Unsupported;
    }

    /// <summary>Effective kind for a prompt: the override wins, otherwise the model's default.</summary>
    public static ExecutionKind Resolve(ModelInfo model, PromptDefinition prompt) => prompt.KindOverride ?? model.DefaultKind;

    public static string Describe(ExecutionKind kind) => kind switch
    {
        ExecutionKind.Chat => "Chat",
        ExecutionKind.TextCompletion => "Completion",
        ExecutionKind.ImageGeneration => "Image",
        ExecutionKind.TextToSpeech => "TTS",
        ExecutionKind.SpeechToText => "STT",
        ExecutionKind.Embedding => "Embedding",
        ExecutionKind.Rerank => "Rerank",
        ExecutionKind.Moderation => "Moderation",
        ExecutionKind.VideoGeneration => "Video",
        _ => "Unsupported",
    };
}
