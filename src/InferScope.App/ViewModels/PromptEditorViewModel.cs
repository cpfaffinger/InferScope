using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.App.ViewModels;

/// <summary>An option in the execution-kind override picker.</summary>
public sealed record KindOption(string Label, ExecutionKind? Value)
{
    public static IReadOnlyList<KindOption> All { get; } =
    [
        new("Auto (per model)", null),
        new("Chat", ExecutionKind.Chat),
        new("Text completion", ExecutionKind.TextCompletion),
        new("Image generation", ExecutionKind.ImageGeneration),
        new("Text to speech", ExecutionKind.TextToSpeech),
        new("Speech to text", ExecutionKind.SpeechToText),
        new("Embedding", ExecutionKind.Embedding),
        new("Rerank", ExecutionKind.Rerank),
        new("Moderation", ExecutionKind.Moderation),
        new("Video generation", ExecutionKind.VideoGeneration),
    ];

    public override string ToString() => Label;
}

/// <summary>Write-through editor for a <see cref="PromptDefinition"/>. Numeric fields are edited as text ("" = not set).</summary>
public sealed partial class PromptEditorViewModel : ObservableObject
{
    private readonly DialogService dialogs;
    private PromptDefinition model;

    public PromptEditorViewModel(PromptDefinition model, DialogService dialogs)
    {
        this.model = model;
        this.dialogs = dialogs;
    }

    public PromptDefinition Model => model;

    public IReadOnlyList<KindOption> KindOptions => KindOption.All;

    public IReadOnlyList<string> EffortOptions { get; } = ["", "minimal", "low", "medium", "high", "xhigh", "max"];

    public IReadOnlyList<string> VoiceOptions { get; } = ["alloy", "ash", "ballad", "coral", "echo", "fable", "nova", "onyx", "sage", "shimmer", "verse"];

    public IReadOnlyList<string> AudioFormatOptions { get; } = ["mp3", "wav", "opus", "aac", "flac", "pcm"];

    public IReadOnlyList<string> ImageSizeOptions { get; } = ["", "256x256", "512x512", "1024x1024", "1024x1536", "1536x1024", "1792x1024", "1024x1792", "auto"];

    /// <summary>Replaces the edited prompt (e.g. when loading from the library).</summary>
    public void Load(PromptDefinition prompt)
    {
        model = prompt;
        OnPropertyChanged(string.Empty);
    }

    public string Name
    {
        get => model.Name;
        set => Set(model.Name, value, v => model.Name = v);
    }

    public string? SystemPrompt
    {
        get => model.SystemPrompt;
        set => Set(model.SystemPrompt, value, v => model.SystemPrompt = v);
    }

    public string UserPrompt
    {
        get => model.UserPrompt;
        set => Set(model.UserPrompt, value ?? string.Empty, v => model.UserPrompt = v);
    }

    public string TemperatureText
    {
        get => Format(model.Temperature);
        set => SetDouble(value, v => model.Temperature = v);
    }

    public string TopPText
    {
        get => Format(model.TopP);
        set => SetDouble(value, v => model.TopP = v);
    }

    public string MaxTokensText
    {
        get => model.MaxTokens?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            model.MaxTokens = int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i > 0 ? i : null;
            OnPropertyChanged();
        }
    }

    public string ReasoningEffort
    {
        get => model.ReasoningEffort ?? string.Empty;
        set => Set(model.ReasoningEffort, string.IsNullOrWhiteSpace(value) ? null : value, v => model.ReasoningEffort = v);
    }

    public KindOption SelectedKind
    {
        get => KindOption.All.FirstOrDefault(k => k.Value == model.KindOverride) ?? KindOption.All[0];
        set
        {
            model.KindOverride = value?.Value;
            OnPropertyChanged();
        }
    }

    public string? ImagePath
    {
        get => model.ImagePath;
        set => Set(model.ImagePath, string.IsNullOrWhiteSpace(value) ? null : value, v => model.ImagePath = v);
    }

    public string? AudioPath
    {
        get => model.AudioPath;
        set => Set(model.AudioPath, string.IsNullOrWhiteSpace(value) ? null : value, v => model.AudioPath = v);
    }

    public string Voice
    {
        get => model.Voice ?? "alloy";
        set => Set(model.Voice, value, v => model.Voice = v);
    }

    public string AudioFormat
    {
        get => model.AudioFormat ?? "mp3";
        set => Set(model.AudioFormat, value, v => model.AudioFormat = v);
    }

    public string ImageSize
    {
        get => model.ImageSize ?? string.Empty;
        set => Set(model.ImageSize, string.IsNullOrWhiteSpace(value) ? null : value, v => model.ImageSize = v);
    }

    public IReadOnlyList<string> VideoResolutionOptions { get; } = ["", "480p", "720p", "1080p", "4K"];

    public IReadOnlyList<string> VideoAspectRatioOptions { get; } = ["", "16:9", "9:16", "1:1", "4:3", "3:4", "21:9"];

    public IReadOnlyList<string> VideoAudioOptions { get; } = ["Vendor default", "With audio", "Silent"];

    public string VideoDurationText
    {
        get => model.VideoDurationSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            model.VideoDurationSeconds = int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i > 0 ? i : null;
            OnPropertyChanged();
        }
    }

    public string VideoResolution
    {
        get => model.VideoResolution ?? string.Empty;
        set => Set(model.VideoResolution, string.IsNullOrWhiteSpace(value) ? null : value.Trim(), v => model.VideoResolution = v);
    }

    public string VideoAspectRatio
    {
        get => model.VideoAspectRatio ?? string.Empty;
        set => Set(model.VideoAspectRatio, string.IsNullOrWhiteSpace(value) ? null : value.Trim(), v => model.VideoAspectRatio = v);
    }

    public string VideoAudio
    {
        get => model.VideoGenerateAudio switch { true => VideoAudioOptions[1], false => VideoAudioOptions[2], _ => VideoAudioOptions[0] };
        set
        {
            model.VideoGenerateAudio = value == VideoAudioOptions[1] ? true : value == VideoAudioOptions[2] ? false : null;
            OnPropertyChanged();
        }
    }

    public string VideoMaxCostText
    {
        get => model.VideoMaxCostUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            var t = value?.Trim().Replace(',', '.');
            model.VideoMaxCostUsd = decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;
            OnPropertyChanged();
        }
    }

    public string VideoTimeoutText
    {
        get => model.VideoTimeoutSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            model.VideoTimeoutSeconds = int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i > 0 ? i : null;
            OnPropertyChanged();
        }
    }

    public string? RerankDocuments
    {
        get => model.RerankDocuments;
        set => Set(model.RerankDocuments, value, v => model.RerankDocuments = v);
    }

    public string? ExtraBodyJson
    {
        get => model.ExtraBodyJson;
        set
        {
            Set(model.ExtraBodyJson, value, v => model.ExtraBodyJson = v);
            OnPropertyChanged(nameof(ExtraBodyError));
        }
    }

    public string? ExtraBodyError
    {
        get
        {
            try
            {
                JsonTools.ParseObjectOrNull(model.ExtraBodyJson);
                return null;
            }
            catch (FormatException ex)
            {
                return ex.Message;
            }
        }
    }

    [RelayCommand]
    private void BrowseImage()
    {
        var path = dialogs.OpenFile(DialogService.ImageFilter, "Attach image (vision)");
        if (path is not null)
        {
            ImagePath = path;
        }
    }

    [RelayCommand]
    private void ClearImage() => ImagePath = null;

    [RelayCommand]
    private void BrowseAudio()
    {
        var path = dialogs.OpenFile(DialogService.AudioFilter, "Attach audio (speech to text)");
        if (path is not null)
        {
            AudioPath = path;
        }
    }

    [RelayCommand]
    private void ClearAudio() => AudioPath = null;

    [RelayCommand]
    private void FormatExtraBody()
    {
        if (!string.IsNullOrWhiteSpace(ExtraBodyJson) && JsonTools.IsValidJson(ExtraBodyJson))
        {
            ExtraBodyJson = JsonTools.Pretty(ExtraBodyJson);
        }
    }

    private void Set<T>(T current, T value, Action<T> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(current, value))
        {
            apply(value);
            OnPropertyChanged(name);
        }
    }

    private void SetDouble(string? text, Action<double?> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var t = text?.Trim().Replace(',', '.');
        apply(double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null);
        OnPropertyChanged(name);
    }

    private static string Format(double? v) => v?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty;
}
