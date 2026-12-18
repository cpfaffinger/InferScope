using System.Text.Json.Serialization;
using InferScope.Core.Execution;

namespace InferScope.Core.Models;

/// <summary>A model offered by a vendor profile.</summary>
public sealed class ModelInfo
{
    public string ProfileId { get; set; } = string.Empty;

    public string ProfileName { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string? OwnedBy { get; set; }

    public string? Description { get; set; }

    public ModelCapability Capabilities { get; set; }

    /// <summary>True when the capabilities were derived from vendor metadata rather than name heuristics.</summary>
    public bool CapabilitiesFromMetadata { get; set; }

    public int? ContextLength { get; set; }

    public int? MaxOutputTokens { get; set; }

    /// <summary>USD per one million input tokens, if known.</summary>
    public decimal? InputPricePerMTok { get; set; }

    /// <summary>USD per one million output tokens, if known.</summary>
    public decimal? OutputPricePerMTok { get; set; }

    public DateTimeOffset? Created { get; set; }

    /// <summary>The vendor's raw metadata for this model (pretty JSON).</summary>
    public string? RawJson { get; set; }

    [JsonIgnore]
    public string Key => ModelReference.MakeKey(ProfileId, Id);

    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName!;

    [JsonIgnore]
    public ExecutionKind DefaultKind => ExecutionKindResolver.Resolve(Capabilities);

    public bool Has(ModelCapability capability) => (Capabilities & capability) == capability;

    public override string ToString() => $"{ProfileName}/{Id}";
}

/// <summary>A stable reference to a model of a profile (used by test suites and selections).</summary>
public sealed class ModelReference
{
    public ModelReference()
    {
    }

    public ModelReference(string profileId, string profileName, string modelId)
    {
        ProfileId = profileId;
        ProfileName = profileName;
        ModelId = modelId;
    }

    public string ProfileId { get; set; } = string.Empty;

    /// <summary>Fallback for resolution when profile ids differ between machines.</summary>
    public string ProfileName { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    [JsonIgnore]
    public string Key => MakeKey(ProfileId, ModelId);

    public static string MakeKey(string profileId, string modelId) => $"{profileId}::{modelId}";

    public static ModelReference From(ModelInfo model) => new(model.ProfileId, model.ProfileName, model.Id);

    public override string ToString() => $"{ProfileName}/{ModelId}";
}
