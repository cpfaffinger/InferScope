using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Execution;
using InferScope.Core.Models;

namespace InferScope.App.ViewModels;

/// <summary>A toggleable capability chip.</summary>
public sealed partial class CapabilityFilterItem : ObservableObject
{
    public CapabilityFilterItem(CapabilityDescriptor descriptor, Action changed)
    {
        Descriptor = descriptor;
        this.changed = changed;
    }

    private readonly Action changed;

    public CapabilityDescriptor Descriptor { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    [ObservableProperty]
    public partial int Count { get; set; }

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>Option in the vendor filter.</summary>
public sealed record VendorFilterOption(string? ProfileId, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Unified, filterable model catalog across all vendors.</summary>
public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action<PageKind> navigate;
    private readonly DispatcherTimer searchDebounce;

    public ModelsViewModel(AppServices services, Action<PageKind> navigate)
    {
        this.services = services;
        this.navigate = navigate;
        CapabilityFilters = new ObservableCollection<CapabilityFilterItem>(
            CapabilityCatalog.All.Select(d => new CapabilityFilterItem(d, ApplyFilter)));

        ModelsView = CollectionViewSource.GetDefaultView(services.Workspace.Models);
        ModelsView.Filter = Matches;
        ModelsView.SortDescriptions.Add(new SortDescription(nameof(ModelItemViewModel.Vendor), ListSortDirection.Ascending));
        ModelsView.SortDescriptions.Add(new SortDescription(nameof(ModelItemViewModel.Id), ListSortDirection.Ascending));

        searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        searchDebounce.Tick += (_, _) =>
        {
            searchDebounce.Stop();
            ApplyFilter();
        };

        services.Workspace.Models.CollectionChanged += (_, _) => RefreshMeta();
        services.Workspace.Profiles.CollectionChanged += (_, _) => RebuildVendorOptions();
        services.Workspace.SelectionChanged += (_, _) =>
        {
            if (ShowSelectedOnly)
            {
                ApplyFilter();
            }
        };
        RebuildVendorOptions();
        RefreshMeta();
    }

    public Workspace Workspace => services.Workspace;

    public ICollectionView ModelsView { get; }

    public ObservableCollection<CapabilityFilterItem> CapabilityFilters { get; }

    public ObservableCollection<VendorFilterOption> VendorOptions { get; } = [];

    [ObservableProperty]
    public partial VendorFilterOption? SelectedVendor { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool MatchAll { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowSelectedOnly { get; set; }

    [ObservableProperty]
    public partial int VisibleCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial ModelItemViewModel? CurrentModel { get; set; }

    public bool HasCurrent => CurrentModel is not null;

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    public partial string? RefreshReport { get; set; }

    [ObservableProperty]
    public partial bool RefreshHadErrors { get; set; }

    partial void OnSearchTextChanged(string value)
    {
        searchDebounce.Stop();
        searchDebounce.Start();
    }

    partial void OnSelectedVendorChanged(VendorFilterOption? value) => ApplyFilter();

    partial void OnMatchAllChanged(bool value) => ApplyFilter();

    partial void OnShowSelectedOnlyChanged(bool value) => ApplyFilter();

    private void RebuildVendorOptions()
    {
        var current = SelectedVendor?.ProfileId;
        VendorOptions.Clear();
        VendorOptions.Add(new VendorFilterOption(null, "All vendors"));
        foreach (var p in services.Workspace.Profiles)
        {
            VendorOptions.Add(new VendorFilterOption(p.Id, p.Name));
        }

        SelectedVendor = VendorOptions.FirstOrDefault(o => o.ProfileId == current) ?? VendorOptions[0];
    }

    private void RefreshMeta()
    {
        foreach (var filter in CapabilityFilters)
        {
            filter.Count = services.Workspace.Models.Count(m => m.Model.Has(filter.Descriptor.Capability));
        }

        UpdateVisibleCount();
    }

    private bool Matches(object item)
    {
        if (item is not ModelItemViewModel m)
        {
            return false;
        }

        if (ShowSelectedOnly && !m.IsSelected)
        {
            return false;
        }

        if (SelectedVendor?.ProfileId is { } vendor && m.Model.ProfileId != vendor)
        {
            return false;
        }

        var required = CapabilityFilters.Where(f => f.IsChecked).Select(f => f.Descriptor.Capability).ToList();
        if (required.Count > 0)
        {
            var ok = MatchAll ? required.All(m.Model.Has) : required.Any(m.Model.Has);
            if (!ok)
            {
                return false;
            }
        }

        var search = SearchText?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            foreach (var term in search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!m.SearchText.Contains(term, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void ApplyFilter()
    {
        ModelsView.Refresh();
        UpdateVisibleCount();
    }

    private void UpdateVisibleCount() => VisibleCount = ModelsView.Cast<object>().Count();

    private IEnumerable<ModelItemViewModel> Visible => ModelsView.Cast<ModelItemViewModel>();

    [RelayCommand]
    private void SelectVisible() => SetSelection(Visible.ToList(), true);

    [RelayCommand]
    private void DeselectVisible() => SetSelection(Visible.ToList(), false);

    [RelayCommand]
    private void ClearSelection() => SetSelection(services.Workspace.Models.ToList(), false);

    private void SetSelection(IReadOnlyList<ModelItemViewModel> items, bool selected)
    {
        foreach (var item in items)
        {
            item.IsSelectedSilently = selected;
        }

        services.Workspace.OnModelSelectionChanged();
        if (ShowSelectedOnly)
        {
            ApplyFilter();
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        foreach (var f in CapabilityFilters)
        {
            f.IsChecked = false;
        }

        SearchText = string.Empty;
        ShowSelectedOnly = false;
        SelectedVendor = VendorOptions.FirstOrDefault();
        ApplyFilter();
    }

    [RelayCommand]
    private void CopyId() => DialogService.CopyText(CurrentModel?.Id);

    [RelayCommand]
    private void GoToPlayground() => navigate(PageKind.Playground);

    [RelayCommand]
    private void GoToVendors() => navigate(PageKind.Vendors);

    /// <summary>Fetches model lists of all enabled vendors in parallel.</summary>
    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        var profiles = services.Workspace.Profiles.Where(p => p.Enabled).ToList();
        if (profiles.Count == 0)
        {
            RefreshReport = "No enabled vendors. Add one on the Vendors page.";
            RefreshHadErrors = true;
            return;
        }

        IsRefreshing = true;
        RefreshReport = $"Fetching models from {profiles.Count} vendor(s)…";
        RefreshHadErrors = false;
        var lines = new List<string>();
        try
        {
            var progress = new Progress<CatalogRefreshResult>(item =>
            {
                var vm = services.Workspace.FindProfile(item.Profile.Id);
                if (vm is null)
                {
                    return;
                }

                if (item.Result.IsSuccess)
                {
                    services.Workspace.ReplaceModels(vm, item.Result.Models);
                    vm.LastStatusOk = true;
                    vm.LastStatus = $"Connected · {item.Result.Models.Count} models";
                    lines.Add($"✔ {vm.Name}: {item.Result.Models.Count} models{(item.Result.Warning is null ? string.Empty : $" ({item.Result.Warning})")}");
                }
                else
                {
                    vm.LastStatusOk = false;
                    vm.LastStatus = item.Result.Error;
                    lines.Add($"✘ {vm.Name}: {item.Result.Error}");
                    RefreshHadErrors = true;
                }

                RefreshReport = string.Join("\n", lines);
            });

            await services.Catalog.RefreshAsync(profiles.Select(p => p.Model), progress);
            services.Workspace.SaveModelCache();
            services.Workspace.StatusText = $"Catalog refreshed: {services.Workspace.Models.Count} models from {profiles.Count} vendor(s).";
        }
        finally
        {
            IsRefreshing = false;
            RefreshMeta();
        }
    }
}
