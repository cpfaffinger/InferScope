using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Reporting;
using InferScope.Core.Util;

namespace InferScope.App.ViewModels;

/// <summary>Side-by-side comparison of run results, debug details, diff and export.</summary>
public sealed partial class CompareViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action<PageKind> navigate;

    public CompareViewModel(AppServices services, Action<PageKind> navigate)
    {
        this.services = services;
        this.navigate = navigate;
        CardWidth = services.Workspace.Settings.CardWidth;
        SelectedRun = Runs.FirstOrDefault();
    }

    public ObservableCollection<RunViewModel> Runs => services.Workspace.Runs;

    public IReadOnlyList<string> SortModes { get; } = ["Original order", "Fastest first", "Cheapest first", "Longest output", "Status"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRun))]
    public partial RunViewModel? SelectedRun { get; set; }

    public bool HasRun => SelectedRun is not null;

    [ObservableProperty]
    public partial ICollectionView? ResultsView { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedResult))]
    public partial ResultViewModel? SelectedResult { get; set; }

    public bool HasSelectedResult => SelectedResult is not null;

    [ObservableProperty]
    public partial bool IsTableView { get; set; }

    [ObservableProperty]
    public partial double CardWidth { get; set; }

    [ObservableProperty]
    public partial string SortMode { get; set; } = "Original order";

    [ObservableProperty]
    public partial bool IsDiffOpen { get; set; }

    [ObservableProperty]
    public partial ResultViewModel? DiffLeft { get; set; }

    [ObservableProperty]
    public partial ResultViewModel? DiffRight { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DiffSegment>? DiffSegments { get; set; }

    [ObservableProperty]
    public partial string? DiffSummary { get; set; }

    partial void OnSelectedRunChanged(RunViewModel? value)
    {
        if (value is null)
        {
            ResultsView = null;
            SelectedResult = null;
            return;
        }

        var view = new ListCollectionView(value.Results);
        ResultsView = view;
        ApplySort();
        SelectedResult = value.Results.FirstOrDefault();
        DiffLeft = value.Results.ElementAtOrDefault(0);
        DiffRight = value.Results.ElementAtOrDefault(1);
    }

    partial void OnSortModeChanged(string value) => ApplySort();

    partial void OnCardWidthChanged(double value) => services.Workspace.Settings.CardWidth = value;

    partial void OnDiffLeftChanged(ResultViewModel? value) => UpdateDiff();

    partial void OnDiffRightChanged(ResultViewModel? value) => UpdateDiff();

    partial void OnIsDiffOpenChanged(bool value) => UpdateDiff();

    private void ApplySort()
    {
        if (ResultsView is null)
        {
            return;
        }

        using (ResultsView.DeferRefresh())
        {
            ResultsView.SortDescriptions.Clear();
            switch (SortMode)
            {
                case "Fastest first":
                    ResultsView.SortDescriptions.Add(new SortDescription(nameof(ResultViewModel.SortLatency), ListSortDirection.Ascending));
                    break;
                case "Cheapest first":
                    ResultsView.SortDescriptions.Add(new SortDescription(nameof(ResultViewModel.SortCost), ListSortDirection.Ascending));
                    break;
                case "Longest output":
                    ResultsView.SortDescriptions.Add(new SortDescription(nameof(ResultViewModel.SortLength), ListSortDirection.Descending));
                    break;
                case "Status":
                    ResultsView.SortDescriptions.Add(new SortDescription(nameof(ResultViewModel.Status), ListSortDirection.Ascending));
                    break;
            }
        }
    }

    private void UpdateDiff()
    {
        if (!IsDiffOpen || DiffLeft is null || DiffRight is null)
        {
            DiffSegments = null;
            DiffSummary = null;
            return;
        }

        DiffSegments = TextDiff.Diff(DiffLeft.Text, DiffRight.Text);
        var similarity = TextDiff.Similarity(DiffLeft.Text, DiffRight.Text);
        DiffSummary = $"Similarity {similarity:P1} · red = only in {DiffLeft.Title}, green = only in {DiffRight.Title}";
    }

    /// <summary>Shows a run (called by the playground when a run starts).</summary>
    public void Show(RunViewModel run)
    {
        SelectedRun = run;
        run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RunViewModel.IsRunning) && !run.IsRunning && ReferenceEquals(SelectedRun, run))
            {
                ApplySort();
                UpdateDiff();
            }
        };
    }

    [RelayCommand]
    private void Export(string? format)
    {
        if (SelectedRun is null || !Enum.TryParse<ReportFormat>(format, true, out var f))
        {
            return;
        }

        var ext = RunReports.FileExtension(f);
        var path = services.Dialogs.SaveFile($"{f} (*{ext})|*{ext}|All files (*.*)|*.*",
            $"inferscope-run-{SelectedRun.Session.StartedAt:yyyyMMdd-HHmmss}{ext}", "Export report");
        if (path is null)
        {
            return;
        }

        File.WriteAllText(path, RunReports.Render(SelectedRun.Session, f));
        services.Workspace.StatusText = $"Report written to {path}";
        if (f == ReportFormat.Html)
        {
            DialogService.OpenWithShell(path);
        }
    }

    [RelayCommand]
    private void OpenRun()
    {
        var path = services.Dialogs.OpenFile(DialogService.JsonFilter, "Open run (JSON report)");
        if (path is null)
        {
            return;
        }

        try
        {
            var session = Transfer.DeserializeRun(File.ReadAllText(path));
            var run = new RunViewModel(session);
            Runs.Insert(0, run);
            SelectedRun = run;
        }
        catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException)
        {
            services.Dialogs.Error($"Could not open the run: {ex.Message}");
        }
    }

    [RelayCommand]
    private void DeleteRun()
    {
        if (SelectedRun is { IsRunning: false } run && services.Dialogs.Confirm($"Delete run '{run.Name}' from the history?"))
        {
            services.Workspace.DeleteRun(run);
            SelectedRun = Runs.FirstOrDefault();
        }
    }

    /// <summary>Runs the same prompt again against the same models (as a new run).</summary>
    [RelayCommand]
    private async Task RerunAsync()
    {
        if (SelectedRun is not { IsRunning: false } previous)
        {
            return;
        }

        var targets = new List<RunTarget>();
        foreach (var r in previous.Session.Results)
        {
            var profile = services.Workspace.FindProfile(r.ProfileId);
            if (profile is null)
            {
                continue;
            }

            var model = services.Workspace.Models.FirstOrDefault(m => m.Model.Key == r.ModelKey)?.Model ??
                        new ModelInfo { ProfileId = r.ProfileId, ProfileName = r.ProfileName, Id = r.ModelId, Capabilities = Core.Providers.CapabilityDetector.Detect(null, r.ModelId).Capabilities };
            targets.Add(new RunTarget(profile.Model, model));
        }

        if (targets.Count == 0)
        {
            services.Dialogs.Error("None of the vendors of this run exist anymore.");
            return;
        }

        var session = RunEngine.CreateSession(targets, previous.Session.Prompt, previous.Session.Expectations);
        var run = new RunViewModel(session) { IsRunning = true };
        Runs.Insert(0, run);
        Show(run);
        var options = new RunOptions
        {
            MaxConcurrency = services.Workspace.Settings.DefaultConcurrency,
            Timeout = TimeSpan.FromSeconds(services.Workspace.Settings.DefaultTimeoutSeconds),
            Assertions = previous.Session.Expectations,
        };
        try
        {
            var progress = new Progress<ExecutionResult>(run.Refresh);
            await Task.Run(() => services.Engine.ExecuteSessionAsync(session, targets, options, progress));
        }
        finally
        {
            run.IsRunning = false;
            run.RefreshAll();
            services.Workspace.SaveRun(session);
            var ok = session.Results.Count(r => r.Status == ResultStatus.Succeeded);
            services.Workspace.StatusText = $"Re-run finished in {ResultViewModel.FormatMs(session.DurationMs ?? 0)}: {ok}/{session.Results.Count} succeeded.";
        }
    }

    [RelayCommand]
    private void CompareWithSelected()
    {
        if (SelectedResult is null)
        {
            return;
        }

        DiffRight = DiffLeft is not null && !ReferenceEquals(DiffLeft, SelectedResult) ? SelectedResult : DiffRight;
        IsDiffOpen = true;
    }

    [RelayCommand]
    private void GoToPlayground() => navigate(PageKind.Playground);
}
