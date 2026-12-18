namespace InferScope.Core.Models;

/// <summary>A configured connection to an inference vendor.</summary>
public sealed class VendorProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New vendor";

    /// <summary>Id of the <see cref="VendorPreset"/> this profile was created from, if any.</summary>
    public string? PresetId { get; set; }

    public ApiStyle ApiStyle { get; set; } = ApiStyle.OpenAICompatible;

    /// <summary>Base URL including the version segment, e.g. https://api.openai.com/v1.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>API key: a literal key, an environment reference (<c>env:NAME</c>) or, at rest, an encrypted value.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Additional HTTP headers sent with every request.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional public catalog used to enrich the model list with metadata.</summary>
    public string? CatalogUrl { get; set; }

    /// <summary>Send <c>max_completion_tokens</c> instead of <c>max_tokens</c> (required by newer OpenAI models).</summary>
    public bool UseMaxCompletionTokens { get; set; }

    public bool Enabled { get; set; } = true;

    public int TimeoutSeconds { get; set; } = 120;

    public string? Notes { get; set; }

    public VendorProfile Clone()
    {
        var clone = (VendorProfile)MemberwiseClone();
        clone.Headers = new Dictionary<string, string>(Headers, StringComparer.OrdinalIgnoreCase);
        return clone;
    }

    public override string ToString() => Name;
}
