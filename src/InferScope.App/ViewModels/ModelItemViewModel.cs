using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.App.Services;
using InferScope.Core.Execution;
using InferScope.Core.Models;

namespace InferScope.App.ViewModels;

/// <summary>A row in the model catalog.</summary>
public sealed class ModelItemViewModel : ObservableObject
{
    private readonly Workspace workspace;
    private bool isSelected;

    public ModelItemViewModel(ModelInfo model, Workspace workspace)
    {
        Model = model;
        this.workspace = workspace;
        Badges = CapabilityCatalog.All.Where(d => model.Has(d.Capability)).ToList();
        SearchText = $"{model.Id} {model.DisplayName} {model.OwnedBy} {model.ProfileName} {model.Description}".ToLowerInvariant();
    }

    public ModelInfo Model { get; }

    public IReadOnlyList<CapabilityDescriptor> Badges { get; }

    public string SearchText { get; }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (SetProperty(ref isSelected, value))
            {
                workspace.OnModelSelectionChanged();
            }
        }
    }

    /// <summary>Sets selection without notifying the workspace (bulk operations notify once).</summary>
    internal bool IsSelectedSilently
    {
        set => SetProperty(ref isSelected, value, nameof(IsSelected));
    }

    public string Vendor => Model.ProfileName;

    public string Id => Model.Id;

    public string Name => Model.Name;

    public string? OwnedBy => Model.OwnedBy;

    public string Kind => ExecutionKindResolver.Describe(Model.DefaultKind);

    public int SortContext => Model.ContextLength ?? -1;

    public string ContextText => Model.ContextLength is { } c ? FormatTokens(c) : "–";

    public string MaxOutputText => Model.MaxOutputTokens is { } c ? FormatTokens(c) : "–";

    public decimal SortInputPrice => Model.InputPricePerMTok ?? decimal.MaxValue;

    public string PriceText =>
        Model.InputPricePerMTok is null && Model.OutputPricePerMTok is null
            ? "–"
            : $"{Price(Model.InputPricePerMTok)} / {Price(Model.OutputPricePerMTok)}";

    public string CreatedText => Model.Created?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "–";

    public string CapabilitySource => Model.CapabilitiesFromMetadata ? "vendor metadata" : "name heuristics";

    private static string Price(decimal? v) => v is null ? "?" : "$" + v.Value.ToString(v < 1 ? "0.###" : "0.##", CultureInfo.InvariantCulture);

    internal static string FormatTokens(int tokens) => tokens switch
    {
        >= 1_000_000 => (tokens / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (tokens / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K",
        _ => tokens.ToString(CultureInfo.InvariantCulture),
    };
}
