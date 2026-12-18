using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Testing;
using InferScope.Core.Util;

namespace InferScope.App.ViewModels;

/// <summary>A selected target as shown in the playground.</summary>
public sealed record TargetRow(ModelItemViewModel Item, string KindText, bool IsExecutable);

/// <summary>Prompt composition and fan-out runs.</summary>
public sealed partial class PlaygroundViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action<PageKind> navigate;
    private readonly CompareViewModel compare;
    private CancellationTokenSource? cts;

    public PlaygroundViewModel(AppServices services, Action<PageKind> navigate, CompareViewModel compare)
    {
        this.services = services;
        this.navigate = navigate;
        this.compare = compare;

        var settings = services.Workspace.Settings;
        var draft = settings.DraftPrompt ?? new PromptDefinition
        {
            Name = "Quick comparison",
            SystemPrompt = "You are a concise assistant.",
            UserPrompt = "Explain in two sentences why the sky is blue.",
        };
        Editor = new PromptEditorViewModel(draft, services.Dialogs);
        Expectations = new AssertionListViewModel(settings.DraftExpectations);
        Concurrency = settings.DefaultConcurrency;
        TimeoutSeconds = settings.DefaultTimeoutSeconds;

        services.Workspace.SelectionChanged += (_, _) => RebuildTargets();
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PromptEditorViewModel.SelectedKind) or "")
            {
                RebuildTargets();
            }
        };
        RebuildTargets();
    }

    public Workspace Workspace => services.Workspace;

    public PromptEditorViewModel Editor { get; }

    public AssertionListViewModel Expectations { get; }

    public ObservableCollection<PromptDefinition> Library => services.Workspace.Prompts;

    public ObservableCollection<SuiteViewModel> Suites => services.Workspace.Suites;

    public ObservableCollection<TargetRow> Targets { get; } = [];

    [ObservableProperty]
    public partial PromptDefinition? SelectedLibraryPrompt { get; set; }

    [ObservableProperty]
    public partial SuiteViewModel? SelectedSuite { get; set; }

    [ObservableProperty]
    public partial int Concurrency { get; set; }

    [ObservableProperty]
    public partial int TimeoutSeconds { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string? ValidationMessage { get; set; }

    public string TargetSummary
    {
        get
        {
            var kinds = Targets.GroupBy(t => t.KindText).Select(g => $"{g.Count()} {g.Key}");
            return Targets.Count == 0 ? "No models selected" : $"{Targets.Count} models · {string.Join(", ", kinds)}";
        }
    }

    private void RebuildTargets()
    {
        Targets.Clear();
        foreach (var item in services.Workspace.SelectedModels.OrderBy(m => m.Vendor).ThenBy(m => m.Id))
        {
            var kind = ExecutionKindResolver.Resolve(item.Model, Editor.Model);
            Targets.Add(new TargetRow(item, ExecutionKindResolver.Describe(kind), kind != ExecutionKind.Unsupported));
        }

        OnPropertyChanged(nameof(TargetSummary));
        RunCommand.NotifyCanExecuteChanged();
    }

    private bool CanRun() => !IsRunning && Targets.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        ValidationMessage = Validate();
        if (ValidationMessage is not null)
        {
            return;
        }

        var targets = services.Workspace.GetSelectedTargets();
        var expectations = Expectations.Snapshot();
        var session = RunEngine.CreateSession(targets, Editor.Model, expectations);
        var run = new RunViewModel(session) { IsRunning = true };
        services.Workspace.Runs.Insert(0, run);
        compare.Show(run);
        navigate(PageKind.Compare);

        IsRunning = true;
        cts = new CancellationTokenSource();
        services.Workspace.StatusText = $"Running '{Editor.Name}' against {targets.Count} models…";
        var options = new RunOptions
        {
            MaxConcurrency = Math.Clamp(Concurrency, 1, 64),
            Timeout = TimeSpan.FromSeconds(Math.Clamp(TimeoutSeconds, 5, 3600)),
            Assertions = expectations,
        };

        try
        {
            var progress = new Progress<ExecutionResult>(run.Refresh);
            await Task.Run(() => services.Engine.ExecuteSessionAsync(session, targets, options, progress, cts.Token));
        }
        finally
        {
            run.IsRunning = false;
            run.RefreshAll();
            IsRunning = false;
            cts.Dispose();
            cts = null;
            services.Workspace.SaveRun(session);
            var ok = session.Results.Count(r => r.Status == ResultStatus.Succeeded);
            services.Workspace.StatusText = $"Run finished in {ResultViewModel.FormatMs(session.DurationMs ?? 0)}: {ok}/{session.Results.Count} succeeded.";
        }
    }

    private string? Validate()
    {
        if (Editor.ExtraBodyError is { } error)
        {
            return error;
        }

        if (string.IsNullOrWhiteSpace(Editor.UserPrompt) && Editor.AudioPath is null)
        {
            return "Enter a prompt first.";
        }

        if (Targets.Any(t => t.KindText == "STT") && string.IsNullOrWhiteSpace(Editor.AudioPath))
        {
            return "Speech-to-text models need an audio file (Attachments).";
        }

        return null;
    }

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => cts?.Cancel();

    [RelayCommand]
    private void Unselect(TargetRow? row)
    {
        if (row is not null)
        {
            row.Item.IsSelected = false;
        }
    }

    [RelayCommand]
    private void ChooseModels() => navigate(PageKind.Models);

    [RelayCommand]
    private void LoadFromLibrary()
    {
        if (SelectedLibraryPrompt is { } p)
        {
            Editor.Load(p.Clone());
            RebuildTargets();
        }
    }

    [RelayCommand]
    private void SaveToLibrary()
    {
        var copy = Editor.Model.Clone();
        var existing = Library.FirstOrDefault(p => p.Id == copy.Id) ?? Library.FirstOrDefault(p => string.Equals(p.Name, copy.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!services.Dialogs.Confirm($"Overwrite prompt '{existing.Name}' in the library?"))
            {
                return;
            }

            copy.Id = existing.Id;
            Library[Library.IndexOf(existing)] = copy;
        }
        else
        {
            Library.Add(copy);
        }

        SelectedLibraryPrompt = copy;
        services.Workspace.SavePrompts();
        services.Workspace.StatusText = $"Prompt '{copy.Name}' saved to the library.";
    }

    [RelayCommand]
    private void DeleteFromLibrary()
    {
        if (SelectedLibraryPrompt is { } p && services.Dialogs.Confirm($"Delete prompt '{p.Name}' from the library?"))
        {
            Library.Remove(p);
            services.Workspace.SavePrompts();
        }
    }

    [RelayCommand]
    private void NewPrompt()
    {
        Editor.Load(new PromptDefinition { Name = "New prompt" });
        Expectations.Clear();
        RebuildTargets();
    }

    /// <summary>Saves the current prompt + expectations as a test case (and adds the selected models as targets).</summary>
    [RelayCommand]
    private void SaveAsTestCase()
    {
        var suite = SelectedSuite;
        if (suite is null)
        {
            suite = new SuiteViewModel(new TestSuite { Name = "New test suite" });
            Suites.Add(suite);
            SelectedSuite = suite;
        }

        var prompt = Editor.Model.Clone();
        prompt.Id = Guid.NewGuid().ToString("N");
        var assertions = Expectations.Snapshot();
        if (assertions.Count == 0)
        {
            assertions.Add(new AssertionDefinition { Type = AssertionType.Succeeded });
        }

        suite.Cases.Add(new CaseViewModel(new TestCase { Name = prompt.Name, Prompt = prompt, Assertions = assertions }));
        foreach (var target in services.Workspace.SelectedModels)
        {
            if (!suite.Targets.Any(t => t.Key == target.Model.Key))
            {
                suite.Targets.Add(ModelReference.From(target.Model));
            }
        }

        services.Workspace.SaveSuites();
        services.Workspace.StatusText = $"Saved as test case in '{suite.Name}' ({suite.Cases.Count} cases, {suite.Targets.Count} models).";
    }

    public void SaveDraft()
    {
        services.Workspace.Settings.DraftPrompt = Editor.Model.Clone();
        services.Workspace.Settings.DraftExpectations = Expectations.Snapshot();
        services.Workspace.Settings.DefaultConcurrency = Concurrency;
        services.Workspace.Settings.DefaultTimeoutSeconds = TimeoutSeconds;
    }

    [RelayCommand]
    private void InsertSample(string? kind)
    {
        switch (kind)
        {
            case "json":
                Editor.SystemPrompt = "Respond with JSON only. No prose, no code fences.";
                Editor.UserPrompt = "Return {\"capital\": <capital of France>, \"population_millions\": <number>}";
                Expectations.Clear();
                Expectations.AddCommand.Execute(nameof(AssertionType.IsJson));
                Expectations.AddCommand.Execute(nameof(AssertionType.JsonPathEquals));
                if (Expectations.Items.LastOrDefault() is { } last)
                {
                    last.Value = "$.capital";
                    last.Value2 = "Paris";
                }

                break;
            case "reasoning":
                Editor.SystemPrompt = null;
                Editor.UserPrompt = "A bat and a ball cost $1.10 in total. The bat costs $1.00 more than the ball. How much does the ball cost? Answer with the amount only.";
                Expectations.Clear();
                Expectations.AddCommand.Execute(nameof(AssertionType.ContainsAny));
                if (Expectations.Items.LastOrDefault() is { } r)
                {
                    r.Value = "0.05\n5 cents\n$0.05";
                }

                break;
            case "image":
                Editor.SystemPrompt = null;
                Editor.UserPrompt = "A minimalist flat illustration of a lighthouse at dusk, teal and orange palette.";
                Editor.ImageSize = "1024x1024";
                break;
            case "tts":
                Editor.SystemPrompt = "Speak calmly and clearly.";
                Editor.UserPrompt = "Welcome to InferScope. This sentence was synthesised by the selected model.";
                break;
        }
    }

    public string ExtraBodyHelp => "Merged into every request body, e.g. {\"seed\": 42, \"response_format\": {\"type\": \"json_object\"}}";

    public static bool IsJson(string? text) => JsonTools.IsValidJson(text);
}
