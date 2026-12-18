using System.Net.Http;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Models;
using InferScope.Core.Persistence;

namespace InferScope.App.ViewModels;

/// <summary>Vendor profile management.</summary>
public sealed partial class VendorsViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action<PageKind> navigate;

    public VendorsViewModel(AppServices services, Action<PageKind> navigate)
    {
        this.services = services;
        this.navigate = navigate;
        SelectedPreset = Presets[0];
        SelectedProfile = Profiles.FirstOrDefault();
    }

    public Workspace Workspace => services.Workspace;

    public ObservableCollection<ProfileViewModel> Profiles => services.Workspace.Profiles;

    public IReadOnlyList<VendorPreset> Presets => VendorPresets.All;

    public IReadOnlyList<ApiStyle> ApiStyles { get; } = Enum.GetValues<ApiStyle>();

    [ObservableProperty]
    public partial VendorPreset SelectedPreset { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ProfileViewModel? SelectedProfile { get; set; }

    public bool HasSelection => SelectedProfile is not null;

    [ObservableProperty]
    public partial bool IsTesting { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ExchangeViewModel> TestExchanges { get; set; } = [];

    [ObservableProperty]
    public partial ExchangeViewModel? SelectedTestExchange { get; set; }

    [ObservableProperty]
    public partial bool IsKeyRevealed { get; set; }

    [RelayCommand]
    private void AddFromPreset()
    {
        var preset = SelectedPreset ?? Presets[0];
        var profile = preset.CreateProfile();
        var baseName = profile.Name;
        var n = 2;
        while (Profiles.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
        {
            profile.Name = $"{baseName} ({n++})";
        }

        if (preset.ApiKeyEnvironmentVariable is { } env && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(env)))
        {
            profile.ApiKey = SecretResolver.EnvPrefix + env;
        }

        var vm = new ProfileViewModel(profile) { IsDirty = true };
        Profiles.Add(vm);
        SelectedProfile = vm;
        services.Workspace.SaveProfiles();
        vm.IsDirty = false;
        services.Workspace.StatusText = $"Added {profile.Name}. Enter the API key and test the connection.";
    }

    [RelayCommand]
    private void Duplicate()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var clone = SelectedProfile.Model.Clone();
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " (copy)";
        var vm = new ProfileViewModel(clone);
        Profiles.Add(vm);
        SelectedProfile = vm;
        services.Workspace.SaveProfiles();
    }

    [RelayCommand]
    private void Delete()
    {
        var profile = SelectedProfile;
        if (profile is null || !services.Dialogs.Confirm($"Delete vendor '{profile.Name}' and its cached models?"))
        {
            return;
        }

        var index = Profiles.IndexOf(profile);
        Profiles.Remove(profile);
        services.Workspace.RemoveModelsOfProfile(profile.Id);
        services.Workspace.SaveProfiles();
        services.Workspace.SaveModelCache();
        SelectedProfile = Profiles.Count == 0 ? null : Profiles[Math.Clamp(index, 0, Profiles.Count - 1)];
    }

    [RelayCommand]
    private void Save()
    {
        services.Workspace.SaveProfiles();
        foreach (var p in Profiles)
        {
            p.IsDirty = false;
        }

        // Keep display names of cached models in sync with renamed profiles.
        foreach (var m in services.Workspace.Models)
        {
            if (services.Workspace.FindProfile(m.Model.ProfileId) is { } p)
            {
                m.Model.ProfileName = p.Name;
            }
        }

        services.Workspace.StatusText = "Vendors saved.";
    }

    [RelayCommand]
    private void UseEnvironmentVariable()
    {
        if (SelectedProfile?.PresetEnvVar is { } env)
        {
            SelectedProfile.ApiKey = SecretResolver.EnvPrefix + env;
        }
    }

    [RelayCommand]
    private void OpenDocs()
    {
        if (SelectedProfile?.DocsUrl is { } url)
        {
            DialogService.OpenWithShell(url);
        }
    }

    [RelayCommand]
    private void ApplyPresetDefaults()
    {
        if (SelectedProfile?.Preset is not { } preset)
        {
            return;
        }

        SelectedProfile.BaseUrl = preset.BaseUrl;
        SelectedProfile.ApiStyle = preset.ApiStyle;
        SelectedProfile.CatalogUrl = preset.CatalogUrl;
        SelectedProfile.ModelsPath = preset.ModelsPath;
        SelectedProfile.VideoGenerationPath = preset.VideoGenerationPath;
        SelectedProfile.UseMaxCompletionTokens = preset.UseMaxCompletionTokens;
        SelectedProfile.HeadersText = ProfileViewModel.FormatHeaders(new Dictionary<string, string>(preset.DefaultHeaders));
    }

    /// <summary>Lists the models of the selected vendor and merges them into the catalog.</summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        IsTesting = true;
        profile.LastStatus = "Connecting…";
        profile.LastStatusOk = null;
        try
        {
            var result = await services.Catalog.ListAsync(profile.Model);
            TestExchanges = result.Exchanges.Select((x, i) => new ExchangeViewModel(x, i)).ToList();
            SelectedTestExchange = TestExchanges.FirstOrDefault();
            if (result.IsSuccess)
            {
                services.Workspace.ReplaceModels(profile, result.Models);
                services.Workspace.SaveModelCache();
                profile.LastStatusOk = true;
                profile.LastStatus = $"Connected · {result.Models.Count} models{(result.Warning is null ? string.Empty : $" · {result.Warning}")}";
                services.Workspace.StatusText = $"{profile.Name}: {result.Models.Count} models loaded.";
            }
            else
            {
                profile.LastStatusOk = false;
                profile.LastStatus = result.Error;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            profile.LastStatusOk = false;
            profile.LastStatus = ex.Message;
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void ShowModels()
    {
        navigate(PageKind.Models);
    }

    [RelayCommand]
    private void Import()
    {
        var path = services.Dialogs.OpenFile(DialogService.JsonFilter, "Import vendor profiles");
        if (path is null)
        {
            return;
        }

        try
        {
            var imported = Transfer.ImportProfiles(File.ReadAllText(path), services.Secrets);
            var wrappers = Profiles.ToList();
            var added = 0;
            var replaced = 0;
            foreach (var profile in imported)
            {
                var existing = wrappers.FirstOrDefault(p => p.Id == profile.Id);
                if (existing is not null)
                {
                    // Keep the local key if the import carries none.
                    profile.ApiKey ??= existing.Model.ApiKey;
                    Profiles[Profiles.IndexOf(existing)] = new ProfileViewModel(profile);
                    replaced++;
                }
                else
                {
                    Profiles.Add(new ProfileViewModel(profile));
                    added++;
                }
            }

            services.Workspace.SaveProfiles();
            services.Workspace.RefreshModelCounts();
            SelectedProfile = Profiles.LastOrDefault();
            services.Dialogs.Info($"Imported {imported.Count} profile(s): {added} added, {replaced} replaced.");
        }
        catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            services.Dialogs.Error($"Import failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void Export(string? scope)
    {
        var all = scope == "all";
        var profiles = all ? Profiles.Select(p => p.Model).ToList() : SelectedProfile is null ? [] : [SelectedProfile.Model];
        if (profiles.Count == 0)
        {
            return;
        }

        var includeSecrets = services.Dialogs.ConfirmWithCancel(
            "Include API keys in the export?\n\nYes = keys are written in PLAIN TEXT (keep the file private).\nNo = keys are removed (env: references are kept).",
            "Export profiles");
        if (includeSecrets is null)
        {
            return;
        }

        var fileName = all ? "inferscope-profiles.json" : $"inferscope-profile-{ResultViewModel.SafeFileName(profiles[0].Name)}.json";
        var path = services.Dialogs.SaveFile(DialogService.JsonFilter, fileName, "Export vendor profiles");
        if (path is null)
        {
            return;
        }

        File.WriteAllText(path, Transfer.ExportProfiles(profiles, includeSecrets.Value));
        services.Workspace.StatusText = $"Exported {profiles.Count} profile(s) to {path}";
    }
}
