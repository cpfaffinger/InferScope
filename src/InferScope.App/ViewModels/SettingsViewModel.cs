using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;

namespace InferScope.App.ViewModels;

/// <summary>Preferences and about information.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsViewModel(AppServices services)
    {
        this.services = services;
    }

    public IReadOnlyList<string> Themes => ThemeService.Themes;

    public string Theme
    {
        get => services.Workspace.Settings.Theme;
        set
        {
            services.Workspace.Settings.Theme = value;
            ThemeService.Apply(value);
            services.Workspace.SaveSettings();
            OnPropertyChanged();
        }
    }

    public int DefaultConcurrency
    {
        get => services.Workspace.Settings.DefaultConcurrency;
        set
        {
            services.Workspace.Settings.DefaultConcurrency = Math.Clamp(value, 1, 64);
            OnPropertyChanged();
        }
    }

    public int DefaultTimeoutSeconds
    {
        get => services.Workspace.Settings.DefaultTimeoutSeconds;
        set
        {
            services.Workspace.Settings.DefaultTimeoutSeconds = Math.Clamp(value, 5, 3600);
            OnPropertyChanged();
        }
    }

    public bool PersistRunHistory
    {
        get => services.Workspace.Settings.PersistRunHistory;
        set
        {
            services.Workspace.Settings.PersistRunHistory = value;
            OnPropertyChanged();
        }
    }

    public int MaxRunHistory
    {
        get => services.Workspace.Settings.MaxRunHistory;
        set
        {
            services.Workspace.Settings.MaxRunHistory = Math.Clamp(value, 1, 1000);
            OnPropertyChanged();
        }
    }

    public string DataDirectory => services.Workspace.DataDirectory;

    public string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public string Runtime => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

    [RelayCommand]
    private void OpenDataDirectory() => DialogService.OpenWithShell(DataDirectory);

    [RelayCommand]
    private void OpenRepository() => DialogService.OpenWithShell("https://github.com/cpfaffinger/InferScope");

    [RelayCommand]
    private void Save()
    {
        services.Workspace.SaveSettings();
        services.Workspace.StatusText = "Settings saved.";
    }
}
