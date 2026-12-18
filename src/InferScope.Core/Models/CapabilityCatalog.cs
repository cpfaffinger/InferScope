namespace InferScope.Core.Models;

/// <summary>Describes a capability for display and filtering.</summary>
public sealed record CapabilityDescriptor(ModelCapability Capability, string Label, string ShortLabel, string Group, string Description);

/// <summary>Display metadata for <see cref="ModelCapability"/> values.</summary>
public static class CapabilityCatalog
{
    public static IReadOnlyList<CapabilityDescriptor> All { get; } =
    [
        new(ModelCapability.Chat, "Chat", "Chat", "Text", "Conversational text generation (chat completions / messages)."),
        new(ModelCapability.TextCompletion, "Text completion", "Text", "Text", "Legacy prompt completion endpoint."),
        new(ModelCapability.Reasoning, "Reasoning", "Reason", "Text", "Extended thinking / reasoning effort."),
        new(ModelCapability.Code, "Code", "Code", "Text", "Code-specialised model."),
        new(ModelCapability.ToolCalling, "Tool calling", "Tools", "Text", "Function / tool calling."),
        new(ModelCapability.StructuredOutput, "Structured output", "JSON", "Text", "JSON mode / schema-constrained output."),
        new(ModelCapability.WebSearch, "Web search", "Search", "Text", "Built-in web search / grounding."),
        new(ModelCapability.Vision, "Vision (image input)", "Vision", "Input", "Accepts images as input."),
        new(ModelCapability.FileInput, "File / PDF input", "Files", "Input", "Accepts documents as input."),
        new(ModelCapability.AudioInput, "Audio input", "Audio in", "Input", "Accepts audio as input."),
        new(ModelCapability.VideoInput, "Video input", "Video in", "Input", "Accepts video as input."),
        new(ModelCapability.ImageGeneration, "Image generation", "Image", "Media", "Generates images."),
        new(ModelCapability.ImageEdit, "Image editing", "Img edit", "Media", "Edits images."),
        new(ModelCapability.VideoGeneration, "Video generation", "Video", "Media", "Generates video (asynchronous jobs)."),
        new(ModelCapability.TextToSpeech, "Text to speech (TTS)", "TTS", "Audio", "Synthesises speech."),
        new(ModelCapability.SpeechToText, "Speech to text (STT)", "STT", "Audio", "Transcribes audio."),
        new(ModelCapability.AudioOutput, "Audio output", "Audio out", "Audio", "Produces audio as part of a response."),
        new(ModelCapability.Realtime, "Realtime", "Realtime", "Audio", "Low-latency realtime / websocket API (catalogue only)."),
        new(ModelCapability.Embedding, "Embedding", "Embed", "Vector", "Produces vector embeddings."),
        new(ModelCapability.Rerank, "Rerank", "Rerank", "Vector", "Re-ranks documents for a query."),
        new(ModelCapability.Moderation, "Moderation", "Moderate", "Safety", "Content classification / moderation."),
    ];

    private static readonly Dictionary<ModelCapability, CapabilityDescriptor> ByCapability = All.ToDictionary(d => d.Capability);

    public static CapabilityDescriptor Describe(ModelCapability capability) =>
        ByCapability.TryGetValue(capability, out var d) ? d : new CapabilityDescriptor(capability, capability.ToString(), capability.ToString(), "Other", string.Empty);

    /// <summary>Splits a flags value into its individual capabilities, in catalog order.</summary>
    public static IReadOnlyList<ModelCapability> Split(ModelCapability flags) =>
        All.Where(d => flags.HasFlag(d.Capability)).Select(d => d.Capability).ToList();

    /// <summary>Comma-separated short labels, e.g. "Chat, Vision, Tools".</summary>
    public static string ToShortText(ModelCapability flags) =>
        string.Join(", ", Split(flags).Select(c => Describe(c).ShortLabel));

    /// <summary>Parses a capability from its enum name, label or short label (case-insensitive).</summary>
    public static bool TryParse(string? text, out ModelCapability capability)
    {
        capability = ModelCapability.None;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.Trim();

        // Friendly aliases first so that e.g. "text" means chat models, not plain completions.
        switch (t.ToLowerInvariant())
        {
            case "tts": capability = ModelCapability.TextToSpeech; return true;
            case "stt": capability = ModelCapability.SpeechToText; return true;
            case "image": capability = ModelCapability.ImageGeneration; return true;
            case "video": capability = ModelCapability.VideoGeneration; return true;
            case "audio": capability = ModelCapability.AudioInput; return true;
            case "search": capability = ModelCapability.WebSearch; return true;
            case "tools": capability = ModelCapability.ToolCalling; return true;
            case "text": capability = ModelCapability.Chat; return true;
        }

        // Enum names only (no numeric values or comma-separated lists).
        if (char.IsLetter(t[0]) && !t.Contains(',') &&
            Enum.TryParse(t, ignoreCase: true, out capability) && capability != ModelCapability.None && Enum.IsDefined(capability))
        {
            return true;
        }

        var match = All.FirstOrDefault(d =>
            string.Equals(d.Label, t, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.ShortLabel, t, StringComparison.OrdinalIgnoreCase));
        capability = match?.Capability ?? ModelCapability.None;
        return match is not null;
    }
}
