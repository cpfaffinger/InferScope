using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Reporting;
using InferScope.Core.Testing;

namespace InferScope.App.ViewModels;

/// <summary>Test suites ("control instances"): definition, execution, matrix and reports.</summary>
public sealed partial class SuitesViewModel : ObservableObject
{
    private readonly AppServices services;
    private CancellationTokenSource? cts;

    public SuitesViewModel(AppServices services)
    {
        this.services = services;
        CaseEditor = new PromptEditorViewModel(new PromptDefinition(), services.Dialogs);
        CaseAssertions = new AssertionListViewModel([]);
        SelectedSuite = Suites.FirstOrDefault();
        SelectedRun = SuiteRuns.FirstOrDefault();
    }

    public ObservableCollection<SuiteViewModel> Suites => services.Workspace.Suites;

    public ObservableCollection<SuiteRunViewModel> SuiteRuns => services.Workspace.SuiteRuns;

    public PromptEditorViewModel CaseEditor { get; }

    public AssertionListViewModel CaseAssertions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuite))]
    [NotifyCanExecuteChangedFor(nameof(RunSuiteCommand))]
    public partial SuiteViewModel? SelectedSuite { get; set; }

    public bool HasSuite => SelectedSuite is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCase))]
    public partial CaseViewModel? SelectedCase { get; set; }

    public bool HasCase => SelectedCase is not null;

    [ObservableProperty]
    public partial ModelReference? SelectedTarget { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRun))]
    public partial SuiteRunViewModel? SelectedRun { get; set; }

    public bool HasRun => SelectedRun is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEntry))]
    public partial ResultViewModel? SelectedEntry { get; set; }

    public bool HasEntry => SelectedEntry is not null;

    [ObservableProperty]
    public partial string? SelectedEntryTitle { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunSuiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial double RunProgress { get; set; }

    [ObservableProperty]
    public partial string? RunProgressText { get; set; }

    /// <summary>0 = definition tab, 1 = results tab.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    partial void OnSelectedSuiteChanged(SuiteViewModel? value) => SelectedCase = value?.Cases.FirstOrDefault();

    partial void OnSelectedCaseChanged(CaseViewModel? oldValue, CaseViewModel? newValue)
    {
        oldValue?.RaiseSummary();
        if (newValue is null)
        {
            return;
        }

        CaseEditor.Load(newValue.Model.Prompt);
        CaseAssertions.Attach(newValue.Model.Assertions);
    }

    [RelayCommand]
    private void NewSuite()
    {
        var suite = new SuiteViewModel(new TestSuite { Name = $"Test suite {Suites.Count + 1}" });
        suite.Cases.Add(new CaseViewModel(new TestCase
        {
            Name = "Answers the capital of France",
            Prompt = new PromptDefinition { Name = "Capital", UserPrompt = "What is the capital of France? Answer with one word." },
            Assertions =
            [
                new AssertionDefinition { Type = AssertionType.Succeeded },
                new AssertionDefinition { Type = AssertionType.Contains, Value = "Paris" },
                new AssertionDefinition { Type = AssertionType.MaxLength, Value = "40" },
            ],
        }));
        foreach (var m in services.Workspace.SelectedModels)
        {
            suite.Targets.Add(ModelReference.From(m.Model));
        }

        Suites.Add(suite);
        SelectedSuite = suite;
        Save();
    }

    [RelayCommand]
    private void DuplicateSuite()
    {
        if (SelectedSuite is null)
        {
            return;
        }

        SelectedSuite.Commit();
        var json = Transfer.ExportSuites([SelectedSuite.Model]);
        var copy = Transfer.ImportSuites(json)[0];
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name += " (copy)";
        foreach (var c in copy.Cases)
        {
            c.Id = Guid.NewGuid().ToString("N");
        }

        var vm = new SuiteViewModel(copy);
        Suites.Add(vm);
        SelectedSuite = vm;
        Save();
    }

    [RelayCommand]
    private void DeleteSuite()
    {
        if (SelectedSuite is { } suite && services.Dialogs.Confirm($"Delete test suite '{suite.Name}'?"))
        {
            Suites.Remove(suite);
            SelectedSuite = Suites.FirstOrDefault();
            Save();
        }
    }

    [RelayCommand]
    private void AddCase()
    {
        if (SelectedSuite is null)
        {
            return;
        }

        var c = new CaseViewModel(new TestCase
        {
            Name = $"Case {SelectedSuite.Cases.Count + 1}",
            Prompt = new PromptDefinition { Name = $"Case {SelectedSuite.Cases.Count + 1}" },
        });
        SelectedSuite.Cases.Add(c);
        SelectedCase = c;
    }

    [RelayCommand]
    private void DuplicateCase()
    {
        if (SelectedSuite is null || SelectedCase is null)
        {
            return;
        }

        var source = SelectedCase.Model;
        var c = new CaseViewModel(new TestCase
        {
            Name = source.Name + " (copy)",
            Enabled = source.Enabled,
            Prompt = source.Prompt.Clone(),
            Assertions = source.Assertions.Select(a => a.Clone()).ToList(),
        });
        c.Model.Prompt.Id = Guid.NewGuid().ToString("N");
        SelectedSuite.Cases.Insert(SelectedSuite.Cases.IndexOf(SelectedCase) + 1, c);
        SelectedCase = c;
    }

    [RelayCommand]
    private void DeleteCase()
    {
        if (SelectedSuite is null || SelectedCase is null)
        {
            return;
        }

        var index = SelectedSuite.Cases.IndexOf(SelectedCase);
        SelectedSuite.Cases.Remove(SelectedCase);
        SelectedCase = SelectedSuite.Cases.ElementAtOrDefault(Math.Max(0, index - 1));
    }

    [RelayCommand]
    private void AddSelectedModels()
    {
        if (SelectedSuite is null)
        {
            return;
        }

        var added = 0;
        foreach (var m in services.Workspace.SelectedModels)
        {
            if (!SelectedSuite.Targets.Any(t => t.Key == m.Model.Key))
            {
                SelectedSuite.Targets.Add(ModelReference.From(m.Model));
                added++;
            }
        }

        SelectedSuite.Commit();
        services.Workspace.StatusText = added == 0 ? "No new models (select models on the Models page first)." : $"Added {added} model(s) to the suite.";
    }

    [RelayCommand]
    private void RemoveTarget(ModelReference? target)
    {
        target ??= SelectedTarget;
        if (SelectedSuite is not null && target is not null)
        {
            SelectedSuite.Targets.Remove(target);
            SelectedSuite.Commit();
        }
    }

    [RelayCommand]
    private void Save()
    {
        services.Workspace.SaveSuites();
        SelectedCase?.RaiseSummary();
        services.Workspace.StatusText = "Test suites saved.";
    }

    private bool CanRunSuite() => !IsRunning && SelectedSuite is not null;

    [RelayCommand(CanExecute = nameof(CanRunSuite))]
    private async Task RunSuiteAsync()
    {
        var suite = SelectedSuite;
        if (suite is null)
        {
            return;
        }

        services.Workspace.SaveSuites();
        if (suite.Targets.Count == 0 || suite.Cases.All(c => !c.Enabled))
        {
            services.Dialogs.Info("The suite needs at least one enabled case and one target model.");
            return;
        }

        IsRunning = true;
        cts = new CancellationTokenSource();
        try
        {
            var profiles = services.Workspace.Profiles.Select(p => p.Model).ToList();
            var models = services.Workspace.Models.Select(m => m.Model).ToList();
            var passed = 0;
            RunProgress = 0;
            RunProgressText = "Starting…";
            var progress = new Progress<SuiteProgress>(p =>
            {
                if (p.Entry?.Passed == true)
                {
                    passed++;
                }

                RunProgress = p.Total == 0 ? 0 : 100d * p.Completed / p.Total;
                RunProgressText = $"{p.Completed}/{p.Total} done · {passed} passed";
                services.Workspace.StatusText = $"Suite '{suite.Name}': {p.Completed}/{p.Total}";
            });

            var result = await Task.Run(() => services.SuiteRunner.RunAsync(suite.Model, profiles, models, progress, cts.Token));
            var runVm = new SuiteRunViewModel(result);
            SuiteRuns.Insert(0, runVm);
            SelectedRun = runVm;
            SelectedTab = 1;
            services.Workspace.SaveSuiteRun(result);
            services.Workspace.StatusText = $"Suite '{suite.Name}' {(result.AllPassed ? "PASSED" : "FAILED")}: {result.PassedCount}/{result.Total} in {ResultViewModel.FormatMs(result.DurationMs ?? 0)}.";
        }
        finally
        {
            IsRunning = false;
            cts.Dispose();
            cts = null;
        }
    }

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => cts?.Cancel();

    [RelayCommand]
    private void SelectCell(MatrixCellViewModel? cell)
    {
        var entry = cell?.Entries.FirstOrDefault(e => !e.Passed) ?? cell?.Entries.FirstOrDefault();
        SelectEntry(entry);
    }

    [RelayCommand]
    private void SelectEntry(SuiteEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        SelectedEntry = new ResultViewModel(entry.Result);
        SelectedEntryTitle = $"{entry.CaseName}{(entry.Iteration > 1 ? $" #{entry.Iteration}" : string.Empty)} · {entry.Result.ProfileName} / {entry.Result.ModelName}";
    }

    [RelayCommand]
    private void ExportRun(string? format)
    {
        if (SelectedRun is null || !Enum.TryParse<ReportFormat>(format, true, out var f))
        {
            return;
        }

        var ext = RunReports.FileExtension(f);
        var path = services.Dialogs.SaveFile($"{f} (*{ext})|*{ext}|All files (*.*)|*.*",
            $"inferscope-suite-{ResultViewModel.SafeFileName(SelectedRun.Run.SuiteName)}-{SelectedRun.Run.StartedAt:yyyyMMdd-HHmmss}{ext}", "Export suite report");
        if (path is null)
        {
            return;
        }

        File.WriteAllText(path, SelectedRun.Render(f));
        services.Workspace.StatusText = $"Suite report written to {path}";
        if (f == ReportFormat.Html)
        {
            DialogService.OpenWithShell(path);
        }
    }

    [RelayCommand]
    private void ImportSuites()
    {
        var path = services.Dialogs.OpenFile(DialogService.JsonFilter, "Import test suites");
        if (path is null)
        {
            return;
        }

        try
        {
            var imported = Transfer.ImportSuites(File.ReadAllText(path));
            foreach (var suite in imported)
            {
                var existing = Suites.FirstOrDefault(s => s.Model.Id == suite.Id);
                if (existing is not null)
                {
                    Suites[Suites.IndexOf(existing)] = new SuiteViewModel(suite);
                }
                else
                {
                    Suites.Add(new SuiteViewModel(suite));
                }
            }

            Save();
            SelectedSuite = Suites.LastOrDefault();
            services.Dialogs.Info($"Imported {imported.Count} suite(s).");
        }
        catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException)
        {
            services.Dialogs.Error($"Import failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ExportSuites(string? scope)
    {
        services.Workspace.SaveSuites();
        var suites = scope == "all" ? Suites.Select(s => s.Model).ToList() : SelectedSuite is null ? [] : [SelectedSuite.Model];
        if (suites.Count == 0)
        {
            return;
        }

        var name = scope == "all" ? "inferscope-suites.json" : $"inferscope-suite-{ResultViewModel.SafeFileName(suites[0].Name)}.json";
        var path = services.Dialogs.SaveFile(DialogService.JsonFilter, name, "Export test suites");
        if (path is not null)
        {
            File.WriteAllText(path, Transfer.ExportSuites(suites));
            services.Workspace.StatusText = $"Exported {suites.Count} suite(s). Run headless with: inferscope run-suite \"{path}\" --profiles <profiles.json>";
        }
    }
}
