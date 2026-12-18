using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.Core.Models;

namespace InferScope.App.ViewModels;

/// <summary>A run session with observable results.</summary>
public sealed partial class RunViewModel : ObservableObject
{
    public RunViewModel(RunSession session)
    {
        Session = session;
        foreach (var result in session.Results)
        {
            Results.Add(new ResultViewModel(result));
        }
    }

    public RunSession Session { get; }

    public ObservableCollection<ResultViewModel> Results { get; } = [];

    public string Name => Session.Name;

    public string PromptPreview
    {
        get
        {
            var t = Session.Prompt.UserPrompt.ReplaceLineEndings(" ");
            return t.Length > 90 ? t[..90] + "…" : t;
        }
    }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    public int CompletedCount => Session.Results.Count(r => r.IsFinished);

    public int Total => Session.Results.Count;

    public double ProgressPercent => Total == 0 ? 0 : 100d * CompletedCount / Total;

    public string Summary
    {
        get
        {
            var ok = Session.Results.Count(r => r.Status == ResultStatus.Succeeded);
            var failed = Session.Results.Count(r => r.Status == ResultStatus.Failed);
            var text = string.Create(CultureInfo.InvariantCulture, $"{Session.StartedAt:dd.MM. HH:mm} · {Total} models · {ok} ok");
            if (failed > 0)
            {
                text += $" · {failed} failed";
            }

            if (IsRunning)
            {
                text += $" · running {CompletedCount}/{Total}";
            }

            return text;
        }
    }

    public void Refresh(ExecutionResult result)
    {
        Results.FirstOrDefault(r => ReferenceEquals(r.Result, result))?.Refresh();
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(Summary));
    }

    public void RefreshAll()
    {
        foreach (var r in Results)
        {
            r.Refresh();
        }

        OnPropertyChanged(string.Empty);
    }
}
