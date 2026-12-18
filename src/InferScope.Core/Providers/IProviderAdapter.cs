using InferScope.Core.Models;

namespace InferScope.Core.Providers;

/// <summary>Result of listing a vendor's models.</summary>
public sealed class ModelListResult
{
    public List<ModelInfo> Models { get; } = [];

    public List<HttpExchange> Exchanges { get; } = [];

    public string? Error { get; set; }

    public string? Warning { get; set; }

    public bool IsSuccess => Error is null;
}

/// <summary>Talks to one API style (OpenAI-compatible, Anthropic, ...).</summary>
public interface IProviderAdapter
{
    ApiStyle Style { get; }

    /// <summary>Execution kinds this adapter can run.</summary>
    IReadOnlySet<ExecutionKind> SupportedKinds { get; }

    Task<ModelListResult> ListModelsAsync(VendorProfile profile, CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="prompt"/> against <paramref name="model"/> and fills <paramref name="result"/>
    /// (text, media, usage, exchanges). Throws <see cref="ProviderException"/> on vendor errors.
    /// </summary>
    Task ExecuteAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionKind kind, ExecutionResult result, CancellationToken cancellationToken);
}

/// <summary>A vendor returned an error or an unusable response.</summary>
public sealed class ProviderException : Exception
{
    public ProviderException(string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }

    public int? StatusCode { get; }
}
