using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.App.ViewModels;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;

namespace InferScope.App.Services;

/// <summary>Shared application state (profiles, model catalog, prompts, suites, runs) and persistence.</summary>
public sealed partial class Workspace : ObservableObject
{
    private readonly AppDataStore store;

    public Workspace(AppDataStore store)
    {
        this.store = store;
        Settings = store.LoadSettings();

        foreach (var profile in store.LoadProfiles())
        {
            Profiles.Add(new ProfileViewModel(profile));
        }

        var selected = new HashSet<string>(Settings.SelectedModelKeys);
        foreach (var model in store.LoadModelCache())
        {
            if (Profiles.Any(p => p.Id == model.ProfileId))
            {
                Models.Add(new ModelItemViewModel(model, this) { IsSelectedSilently = selected.Contains(model.Key) });
            }
        }

        foreach (var prompt in store.LoadPrompts())
        {
            Prompts.Add(prompt);
        }

        foreach (var suite in store.LoadSuites())
        {
            Suites.Add(new SuiteViewModel(suite));
        }

        if (Settings.PersistRunHistory)
        {
            foreach (var run in store.LoadRuns())
            {
                Runs.Add(new RunViewModel(run));
            }

            foreach (var suiteRun in store.LoadSuiteRuns())
            {
                SuiteRuns.Add(new SuiteRunViewModel(suiteRun));
            }
        }

        UpdateSelectedCount();
    }

    public string DataDirectory => store.RootDirectory;

    public IReadOnlyList<string> LoadWarnings => store.Warnings;

    public AppSettings Settings { get; }

    public ObservableCollection<ProfileViewModel> Profiles { get; } = [];

    public ObservableCollection<ModelItemViewModel> Models { get; } = [];

    public ObservableCollection<PromptDefinition> Prompts { get; } = [];

    public ObservableCollection<SuiteViewModel> Suites { get; } = [];

    public ObservableCollection<RunViewModel> Runs { get; } = [];

    public ObservableCollection<SuiteRunViewModel> SuiteRuns { get; } = [];

    [ObservableProperty]
    public partial int SelectedCount { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Ready";

    public event EventHandler? SelectionChanged;

    public IEnumerable<ModelItemViewModel> SelectedModels => Models.Where(m => m.IsSelected);

    public ProfileViewModel? FindProfile(string id) => Profiles.FirstOrDefault(p => p.Id == id);

    internal void OnModelSelectionChanged()
    {
        UpdateSelectedCount();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSelectedCount() => SelectedCount = Models.Count(m => m.IsSelected);

    /// <summary>Builds run targets for the selected models (skipping models whose profile vanished).</summary>
    public List<RunTarget> GetSelectedTargets() =>
        SelectedModels
            .Select(m => (Model: m.Model, Profile: FindProfile(m.Model.ProfileId)))
            .Where(x => x.Profile is not null)
            .Select(x => new RunTarget(x.Profile!.Model, x.Model))
            .ToList();

    public void ReplaceModels(ProfileViewModel profile, IEnumerable<ModelInfo> models)
    {
        var selected = new HashSet<string>(Models.Where(m => m.IsSelected).Select(m => m.Model.Key));
        for (var i = Models.Count - 1; i >= 0; i--)
        {
            if (Models[i].Model.ProfileId == profile.Id)
            {
                Models.RemoveAt(i);
            }
        }

        foreach (var model in models.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase))
        {
            model.ProfileName = profile.Name;
            Models.Add(new ModelItemViewModel(model, this) { IsSelectedSilently = selected.Contains(model.Key) });
        }

        profile.ModelCount = Models.Count(m => m.Model.ProfileId == profile.Id);
        OnModelSelectionChanged();
    }

    public void RemoveModelsOfProfile(string profileId)
    {
        for (var i = Models.Count - 1; i >= 0; i--)
        {
            if (Models[i].Model.ProfileId == profileId)
            {
                Models.RemoveAt(i);
            }
        }

        OnModelSelectionChanged();
    }

    public void RefreshModelCounts()
    {
        foreach (var p in Profiles)
        {
            p.ModelCount = Models.Count(m => m.Model.ProfileId == p.Id);
        }
    }

    public void SaveProfiles() => store.SaveProfiles(Profiles.Select(p => p.Model));

    public void SavePrompts() => store.SavePrompts(Prompts);

    public void SaveSuites()
    {
        foreach (var suite in Suites)
        {
            suite.Commit();
        }

        store.SaveSuites(Suites.Select(s => s.Model));
    }

    public void SaveModelCache() => store.SaveModelCache(Models.Select(m => m.Model));

    public void SaveSettings()
    {
        Settings.SelectedModelKeys = Models.Where(m => m.IsSelected).Select(m => m.Model.Key).ToList();
        store.SaveSettings(Settings);
    }

    public void SaveRun(RunSession session)
    {
        if (Settings.PersistRunHistory)
        {
            store.SaveRun(session, Settings.MaxRunHistory);
        }
    }

    public void DeleteRun(RunViewModel run)
    {
        Runs.Remove(run);
        store.DeleteRun(run.Session.Id);
    }

    public void SaveSuiteRun(SuiteRunResult run)
    {
        if (Settings.PersistRunHistory)
        {
            store.SaveSuiteRun(run, Settings.MaxRunHistory);
        }
    }

    public void SaveAll()
    {
        SaveProfiles();
        SavePrompts();
        SaveSuites();
        SaveModelCache();
        SaveSettings();
    }
}
