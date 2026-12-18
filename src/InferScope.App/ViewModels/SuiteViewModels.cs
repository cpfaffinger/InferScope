using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.App.Services;
using InferScope.Core.Models;
using InferScope.Core.Reporting;
using InferScope.Core.Testing;

namespace InferScope.App.ViewModels;

/// <summary>Observable wrapper for a <see cref="TestSuite"/>; collections are written back by <see cref="Commit"/>.</summary>
public sealed partial class SuiteViewModel : ObservableObject
{
    public SuiteViewModel(TestSuite model)
    {
        Model = model;
        foreach (var c in model.Cases)
        {
            Cases.Add(new CaseViewModel(c));
        }

        foreach (var t in model.Targets)
        {
            Targets.Add(t);
        }
    }

    public TestSuite Model { get; }

    public ObservableCollection<CaseViewModel> Cases { get; } = [];

    public ObservableCollection<ModelReference> Targets { get; } = [];

    public string Name
    {
        get => Model.Name;
        set
        {
            Model.Name = value;
            OnPropertyChanged();
        }
    }

    public string? Description
    {
        get => Model.Description;
        set
        {
            Model.Description = value;
            OnPropertyChanged();
        }
    }

    public int Repetitions
    {
        get => Model.Repetitions;
        set
        {
            Model.Repetitions = Math.Clamp(value, 1, 100);
            OnPropertyChanged();
        }
    }

    public int MaxConcurrency
    {
        get => Model.MaxConcurrency;
        set
        {
            Model.MaxConcurrency = Math.Clamp(value, 1, 64);
            OnPropertyChanged();
        }
    }

    public string TimeoutText
    {
        get => Model.TimeoutSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            Model.TimeoutSeconds = int.TryParse(value, out var t) && t > 0 ? t : null;
            OnPropertyChanged();
        }
    }

    public string Summary => $"{Cases.Count} cases · {Targets.Count} models";

    public void Commit()
    {
        Model.Cases = Cases.Select(c => c.Model).ToList();
        Model.Targets = Targets.ToList();
        OnPropertyChanged(nameof(Summary));
    }
}

/// <summary>Observable wrapper for a <see cref="TestCase"/>.</summary>
public sealed partial class CaseViewModel : ObservableObject
{
    public CaseViewModel(TestCase model)
    {
        Model = model;
    }

    public TestCase Model { get; }

    public string Name
    {
        get => Model.Name;
        set
        {
            Model.Name = value;
            OnPropertyChanged();
        }
    }

    public bool Enabled
    {
        get => Model.Enabled;
        set
        {
            Model.Enabled = value;
            OnPropertyChanged();
        }
    }

    public string Summary => $"{Model.Assertions.Count} checks · {(Model.Prompt.UserPrompt.Length > 60 ? Model.Prompt.UserPrompt[..60] + "…" : Model.Prompt.UserPrompt).ReplaceLineEndings(" ")}";

    public void RaiseSummary() => OnPropertyChanged(nameof(Summary));
}

/// <summary>A cell of the result matrix.</summary>
public sealed class MatrixCellViewModel
{
    public required string CaseId { get; init; }

    public required string ModelKey { get; init; }

    public int Passed { get; init; }

    public int Total { get; init; }

    public bool? IsPass => Total == 0 ? null : Passed == Total;

    public string Text => Total == 0 ? "–" : Total == 1 ? (Passed == 1 ? "PASS" : "FAIL") : $"{Passed}/{Total}";

    public IReadOnlyList<SuiteEntry> Entries { get; init; } = [];
}

/// <summary>A matrix row: one case across models.</summary>
public sealed class MatrixRowViewModel
{
    public required string CaseName { get; init; }

    public required IReadOnlyList<MatrixCellViewModel> Cells { get; init; }
}

/// <summary>A suite run prepared for display.</summary>
public sealed partial class SuiteRunViewModel : ObservableObject
{
    public SuiteRunViewModel(SuiteRunResult run)
    {
        Run = run;
        Rebuild();
    }

    public SuiteRunResult Run { get; }

    public string Title => $"{Run.SuiteName} · {Run.StartedAt:dd.MM. HH:mm:ss}";

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial int Completed { get; set; }

    public int Total => Run.Entries.Count;

    public double ProgressPercent => Total == 0 ? 0 : 100d * Completed / Total;

    public string VerdictText => IsRunning ? $"Running {Completed}/{Total}" : Run.AllPassed ? "PASSED" : Run.Total == 0 ? "NO TESTS" : "FAILED";

    public bool? Passed => IsRunning || Run.Total == 0 ? null : Run.AllPassed;

    public string Summary => string.Create(CultureInfo.InvariantCulture,
        $"{Run.PassedCount}/{Run.Total} passed ({Run.PassRate:P0}) · {(Run.DurationMs ?? 0) / 1000:0.0} s");

    public IReadOnlyList<string> ModelHeaders { get; private set; } = [];

    public IReadOnlyList<MatrixRowViewModel> Rows { get; private set; } = [];

    public IReadOnlyList<FailureItem> Failures => Run.Entries.Where(e => e.Result.IsFinished && !e.Passed).Select(e => new FailureItem(e)).ToList();

    public void Rebuild()
    {
        var models = Run.Models();
        ModelHeaders = models.Select(m => m.Label.Replace(" / ", "\n", StringComparison.Ordinal)).ToList();
        Rows = Run.Cases().Select(c => new MatrixRowViewModel
        {
            CaseName = c.Name,
            Cells = models.Select(m =>
            {
                var entries = Run.Entries.Where(e => e.CaseId == c.Id && e.Result.ModelKey == m.Key).ToList();
                var finished = entries.Where(e => e.Result.IsFinished).ToList();
                return new MatrixCellViewModel
                {
                    CaseId = c.Id,
                    ModelKey = m.Key,
                    Passed = finished.Count(e => e.Passed),
                    Total = finished.Count,
                    Entries = entries,
                };
            }).ToList(),
        }).ToList();
        Completed = Run.Entries.Count(e => e.Result.IsFinished);
        OnPropertyChanged(string.Empty);
    }

    public string Render(ReportFormat format) => SuiteReports.Render(Run, format);
}

/// <summary>A failed suite entry with a one-line reason.</summary>
public sealed class FailureItem
{
    public FailureItem(SuiteEntry entry)
    {
        Entry = entry;
        Reason = entry.Result.Error
            ?? string.Join(" · ", entry.Result.Assertions.Where(a => !a.Passed).Select(a => $"{a.Description}: {a.Message}"));
    }

    public SuiteEntry Entry { get; }

    public string Title => $"{Entry.CaseName}{(Entry.Iteration > 1 ? $" #{Entry.Iteration}" : string.Empty)}  ·  {Entry.Result.ProfileName} / {Entry.Result.ModelId}";

    public string Reason { get; }
}
