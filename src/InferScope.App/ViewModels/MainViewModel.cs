using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.App.Services;
using Wpf.Ui.Controls;

namespace InferScope.App.ViewModels;

public enum PageKind
{
    Vendors,
    Models,
    Playground,
    Compare,
    Suites,
    Settings,
}

/// <summary>An entry of the navigation rail.</summary>
public sealed class PageItem
{
    public required PageKind Kind { get; init; }

    public required string Title { get; init; }

    public required SymbolRegular Icon { get; init; }

    public required object ViewModel { get; init; }

    public string? ToolTip { get; init; }
}

/// <summary>Shell view model: navigation, status bar and lifecycle.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(AppServices services)
    {
        Services = services;
        Workspace = services.Workspace;

        Vendors = new VendorsViewModel(services, Navigate);
        Models = new ModelsViewModel(services, Navigate);
        Compare = new CompareViewModel(services, Navigate);
        Playground = new PlaygroundViewModel(services, Navigate, Compare);
        Suites = new SuitesViewModel(services);
        Settings = new SettingsViewModel(services);

        Pages =
        [
            new PageItem { Kind = PageKind.Vendors, Title = "Vendors", Icon = SymbolRegular.Server24, ViewModel = Vendors, ToolTip = "Vendor connections and API keys" },
            new PageItem { Kind = PageKind.Models, Title = "Models", Icon = SymbolRegular.Cube24, ViewModel = Models, ToolTip = "Browse, filter and select models" },
            new PageItem { Kind = PageKind.Playground, Title = "Playground", Icon = SymbolRegular.Beaker24, ViewModel = Playground, ToolTip = "Define a prompt and run it" },
            new PageItem { Kind = PageKind.Compare, Title = "Compare", Icon = SymbolRegular.BranchCompare24, ViewModel = Compare, ToolTip = "Compare results side by side" },
            new PageItem { Kind = PageKind.Suites, Title = "Test suites", Icon = SymbolRegular.ShieldCheckmark24, ViewModel = Suites, ToolTip = "Control instances: expectations against AI services" },
            new PageItem { Kind = PageKind.Settings, Title = "Settings", Icon = SymbolRegular.Settings24, ViewModel = Settings, ToolTip = "Preferences and about" },
        ];
        SelectedPage = Pages[0];
    }

    public AppServices Services { get; }

    public Workspace Workspace { get; }

    public VendorsViewModel Vendors { get; }

    public ModelsViewModel Models { get; }

    public PlaygroundViewModel Playground { get; }

    public CompareViewModel Compare { get; }

    public SuitesViewModel Suites { get; }

    public SettingsViewModel Settings { get; }

    public IReadOnlyList<PageItem> Pages { get; }

    [ObservableProperty]
    public partial PageItem SelectedPage { get; set; }

    [ObservableProperty]
    public partial string? Banner { get; set; }

    public void Navigate(PageKind kind) => SelectedPage = Pages.First(p => p.Kind == kind);

    public void OnStarted()
    {
        if (Workspace.LoadWarnings.Count > 0)
        {
            Banner = string.Join("\n", Workspace.LoadWarnings);
        }

        if (Workspace.Profiles.Count == 0)
        {
            Navigate(PageKind.Vendors);
            Workspace.StatusText = "Welcome! Add a vendor from a preset to get started.";
        }
        else
        {
            Workspace.RefreshModelCounts();
            Navigate(Workspace.Models.Count > 0 ? PageKind.Models : PageKind.Vendors);
            Workspace.StatusText = $"{Workspace.Profiles.Count} vendors · {Workspace.Models.Count} cached models";
        }
    }

    public void OnClosing()
    {
        Playground.SaveDraft();
        Workspace.SaveAll();
    }
}
