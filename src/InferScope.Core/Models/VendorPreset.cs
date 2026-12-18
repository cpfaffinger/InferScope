namespace InferScope.Core.Models;

/// <summary>Built-in template for a well-known vendor.</summary>
public sealed record VendorPreset
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string BaseUrl { get; init; }

    public ApiStyle ApiStyle { get; init; } = ApiStyle.OpenAICompatible;

    public IReadOnlyDictionary<string, string> DefaultHeaders { get; init; } = new Dictionary<string, string>();

    public string? CatalogUrl { get; init; }

    public string? ApiKeyEnvironmentVariable { get; init; }

    public string? DocsUrl { get; init; }

    public string? Notes { get; init; }

    public bool RequiresApiKey { get; init; } = true;

    public bool UseMaxCompletionTokens { get; init; }

    public string? ModelsPath { get; init; }

    public string? VideoGenerationPath { get; init; }

    /// <summary>Creates a new profile pre-filled from this preset.</summary>
    public VendorProfile CreateProfile() => new()
    {
        Name = Name,
        PresetId = Id,
        ApiStyle = ApiStyle,
        BaseUrl = BaseUrl,
        CatalogUrl = CatalogUrl,
        UseMaxCompletionTokens = UseMaxCompletionTokens,
        ModelsPath = ModelsPath,
        VideoGenerationPath = VideoGenerationPath,
        Revision = VendorProfile.CurrentRevision,
        Headers = new Dictionary<string, string>(DefaultHeaders, StringComparer.OrdinalIgnoreCase),
        Notes = Notes,
    };

    public override string ToString() => Name;
}

/// <summary>The built-in vendor presets.</summary>
public static class VendorPresets
{
    public const string AnthropicVersion = "2023-06-01";

    public static IReadOnlyList<VendorPreset> All { get; } =
    [
        new()
        {
            Id = "openai", Name = "OpenAI", BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = "OPENAI_API_KEY", DocsUrl = "https://platform.openai.com/docs/api-reference",
            UseMaxCompletionTokens = true,
            Notes = "Chat, reasoning (o-series, GPT-5), images, TTS, Whisper/transcribe, embeddings, moderation.",
        },
        new()
        {
            Id = "anthropic", Name = "Anthropic", BaseUrl = "https://api.anthropic.com/v1", ApiStyle = ApiStyle.Anthropic,
            ApiKeyEnvironmentVariable = "ANTHROPIC_API_KEY", DocsUrl = "https://platform.claude.com/docs",
            DefaultHeaders = new Dictionary<string, string> { ["anthropic-version"] = AnthropicVersion },
            Notes = "Native Messages API. The Models API reports capabilities (vision, thinking, effort, ...).",
        },
        new()
        {
            Id = "gemini", Name = "Google Gemini", BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
            ApiKeyEnvironmentVariable = "GEMINI_API_KEY", DocsUrl = "https://ai.google.dev/gemini-api/docs/openai",
            Notes = "Gemini through Google's OpenAI-compatible endpoint.",
        },
        new()
        {
            Id = "mistral", Name = "Mistral AI", BaseUrl = "https://api.mistral.ai/v1",
            ApiKeyEnvironmentVariable = "MISTRAL_API_KEY", DocsUrl = "https://docs.mistral.ai/api/",
        },
        new()
        {
            Id = "groq", Name = "Groq", BaseUrl = "https://api.groq.com/openai/v1",
            ApiKeyEnvironmentVariable = "GROQ_API_KEY", DocsUrl = "https://console.groq.com/docs",
        },
        new()
        {
            Id = "together", Name = "Together AI", BaseUrl = "https://api.together.xyz/v1",
            ApiKeyEnvironmentVariable = "TOGETHER_API_KEY", DocsUrl = "https://docs.together.ai/",
        },
        new()
        {
            Id = "fireworks", Name = "Fireworks AI", BaseUrl = "https://api.fireworks.ai/inference/v1",
            ApiKeyEnvironmentVariable = "FIREWORKS_API_KEY", DocsUrl = "https://docs.fireworks.ai/",
        },
        new()
        {
            Id = "deepinfra", Name = "DeepInfra", BaseUrl = "https://api.deepinfra.com/v1/openai",
            ApiKeyEnvironmentVariable = "DEEPINFRA_API_KEY", DocsUrl = "https://deepinfra.com/docs",
        },
        new()
        {
            Id = "openrouter", Name = "OpenRouter", BaseUrl = "https://openrouter.ai/api/v1",
            ApiKeyEnvironmentVariable = "OPENROUTER_API_KEY", DocsUrl = "https://openrouter.ai/docs",
            ModelsPath = "models?output_modalities=all",
            Notes = "Rich model metadata: modalities, supported parameters, pricing. Lists every output modality, video included.",
        },
        new()
        {
            Id = "cheaperinference", Name = "CheaperInference", BaseUrl = "https://api.cheaperinference.com/v1",
            CatalogUrl = "https://api.cheaperinference.com/public/models",
            ApiKeyEnvironmentVariable = "CHEAPER_INFERENCE_API_KEY", DocsUrl = "https://cheaperinference.com",
            Notes = "Marketplace / gateway. The public catalog adds model types, features and pricing.",
        },
        new()
        {
            Id = "martllm", Name = "MartLLM", BaseUrl = "https://api.martllm.com/v1",
            ApiKeyEnvironmentVariable = "MARTLLM_API_KEY", DocsUrl = "https://martllm.com/docs",
            ModelsPath = "models?type=all", VideoGenerationPath = "video/generations",
            Notes = "Marketplace with OpenAI- and Anthropic-compatible endpoints; metadata includes modalities and pricing. Lists chat, image, video and audio models.",
        },
        new()
        {
            Id = "xai", Name = "xAI", BaseUrl = "https://api.x.ai/v1",
            ApiKeyEnvironmentVariable = "XAI_API_KEY", DocsUrl = "https://docs.x.ai/",
        },
        new()
        {
            Id = "deepseek", Name = "DeepSeek", BaseUrl = "https://api.deepseek.com/v1",
            ApiKeyEnvironmentVariable = "DEEPSEEK_API_KEY", DocsUrl = "https://api-docs.deepseek.com/",
        },
        new()
        {
            Id = "perplexity", Name = "Perplexity", BaseUrl = "https://api.perplexity.ai",
            ApiKeyEnvironmentVariable = "PERPLEXITY_API_KEY", DocsUrl = "https://docs.perplexity.ai/",
            Notes = "Search-grounded chat models (Sonar).",
        },
        new()
        {
            Id = "cerebras", Name = "Cerebras", BaseUrl = "https://api.cerebras.ai/v1",
            ApiKeyEnvironmentVariable = "CEREBRAS_API_KEY", DocsUrl = "https://inference-docs.cerebras.ai/",
        },
        new()
        {
            Id = "huggingface", Name = "Hugging Face Router", BaseUrl = "https://router.huggingface.co/v1",
            ApiKeyEnvironmentVariable = "HF_TOKEN", DocsUrl = "https://huggingface.co/docs/inference-providers",
        },
        new()
        {
            Id = "ollama", Name = "Ollama (local)", BaseUrl = "http://localhost:11434/v1",
            RequiresApiKey = false, DocsUrl = "https://ollama.com",
            Notes = "Local models through Ollama's OpenAI-compatible endpoint.",
        },
        new()
        {
            Id = "lmstudio", Name = "LM Studio (local)", BaseUrl = "http://localhost:1234/v1",
            RequiresApiKey = false, DocsUrl = "https://lmstudio.ai/docs",
        },
        new()
        {
            Id = "custom-openai", Name = "Custom (OpenAI-compatible)", BaseUrl = "https://",
            Notes = "Any endpoint that implements the OpenAI REST dialect.",
        },
        new()
        {
            Id = "custom-anthropic", Name = "Custom (Anthropic-compatible)", BaseUrl = "https://", ApiStyle = ApiStyle.Anthropic,
            DefaultHeaders = new Dictionary<string, string> { ["anthropic-version"] = AnthropicVersion },
            Notes = "Any endpoint that implements the Anthropic Messages API.",
        },
    ];

    public static VendorPreset? Find(string? id) =>
        id is null ? null : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
