using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.Core.Testing;

namespace InferScope.App.ViewModels;

/// <summary>Editable assertion row.</summary>
public sealed class AssertionItemViewModel : ObservableObject
{
    public AssertionItemViewModel(AssertionDefinition model)
    {
        Model = model;
    }

    public AssertionDefinition Model { get; }

    public static IReadOnlyList<AssertionType> Types { get; } = Enum.GetValues<AssertionType>();

    public static IReadOnlyList<AssertionTarget> Targets { get; } = Enum.GetValues<AssertionTarget>();

    public AssertionType Type
    {
        get => Model.Type;
        set
        {
            Model.Type = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(ValueHint));
            OnPropertyChanged(nameof(NeedsValue));
            OnPropertyChanged(nameof(NeedsValue2));
            OnPropertyChanged(nameof(NeedsThreshold));
        }
    }

    public string? Value
    {
        get => Model.Value;
        set
        {
            Model.Value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    public string? Value2
    {
        get => Model.Value2;
        set
        {
            Model.Value2 = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    public bool IgnoreCase
    {
        get => Model.IgnoreCase;
        set
        {
            Model.IgnoreCase = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    public string ThresholdText
    {
        get => Model.Threshold?.ToString("0.##", CultureInfo.InvariantCulture) ?? "0.8";
        set
        {
            Model.Threshold = double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? Math.Clamp(d, 0, 1) : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    public AssertionTarget Target
    {
        get => Model.Target;
        set
        {
            Model.Target = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    public string Summary => Model.Describe();

    public bool NeedsValue => Model.Type is not (AssertionType.Succeeded or AssertionType.IsJson or AssertionType.HasVideo);

    public bool NeedsValue2 => Model.Type == AssertionType.JsonPathEquals;

    public bool NeedsThreshold => Model.Type == AssertionType.Similarity;

    public string ValueHint => Model.Type switch
    {
        AssertionType.Succeeded or AssertionType.IsJson => "(no value needed)",
        AssertionType.ContainsAll or AssertionType.ContainsAny or AssertionType.OneOf => "One value per line",
        AssertionType.Regex or AssertionType.NotRegex => ".NET regular expression",
        AssertionType.JsonPathExists or AssertionType.JsonPathEquals => "JSON path, e.g. $.answer or $.items[0].name",
        AssertionType.MinLength or AssertionType.MaxLength => "Number of characters",
        AssertionType.MaxLatencyMs => "Milliseconds",
        AssertionType.MaxCostUsd => "USD, e.g. 0.01",
        AssertionType.MaxOutputTokens => "Token count",
        AssertionType.HttpStatus => "e.g. 200",
        AssertionType.Similarity => "Reference text",
        _ => "Expected text",
    };
}

/// <summary>An editable list of assertions bound to a model list.</summary>
public sealed partial class AssertionListViewModel : ObservableObject
{
    private List<AssertionDefinition> target;

    public AssertionListViewModel(List<AssertionDefinition> target)
    {
        this.target = target;
        Reload();
    }

    public ObservableCollection<AssertionItemViewModel> Items { get; } = [];

    [ObservableProperty]
    public partial AssertionItemViewModel? SelectedItem { get; set; }

    public void Attach(List<AssertionDefinition> list)
    {
        target = list;
        Reload();
    }

    private void Reload()
    {
        Items.Clear();
        foreach (var a in target)
        {
            Items.Add(new AssertionItemViewModel(a));
        }
    }

    public List<AssertionDefinition> Snapshot() => Items.Select(i => i.Model.Clone()).ToList();

    [RelayCommand]
    private void Add(object? type)
    {
        var assertion = new AssertionDefinition
        {
            Type = type switch
            {
                AssertionType at => at,
                string s when Enum.TryParse<AssertionType>(s, out var t) => t,
                _ => AssertionType.Contains,
            },
        };
        target.Add(assertion);
        var item = new AssertionItemViewModel(assertion);
        Items.Add(item);
        SelectedItem = item;
    }

    [RelayCommand]
    private void Remove(AssertionItemViewModel? item)
    {
        item ??= SelectedItem;
        if (item is null)
        {
            return;
        }

        target.Remove(item.Model);
        Items.Remove(item);
    }

    [RelayCommand]
    public void Clear()
    {
        target.Clear();
        Items.Clear();
    }
}
