using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferScope.App.Services;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Testing;
using InferScope.Core.Util;

namespace InferScope.App.ViewModels;

/// <summary>A captured exchange prepared for display.</summary>
public sealed class ExchangeViewModel
{
    public ExchangeViewModel(HttpExchange exchange, int index)
    {
        Exchange = exchange;
        IsComplete = exchange.StatusCode is not null || exchange.Error is not null;
        Title = $"#{index + 1}  {exchange.Method} {exchange.Url}";
        StatusText = exchange.Error is not null
            ? $"Error: {exchange.Error}"
            : $"HTTP {exchange.StatusCode} {exchange.ReasonPhrase}";
        TimingText = string.Create(CultureInfo.InvariantCulture,
            $"headers {exchange.HeadersMs:0} ms · total {exchange.DurationMs:0} ms · {exchange.ResponseBytes:N0} bytes · {exchange.StartedAt:HH:mm:ss.fff}");
        RequestHeaders = $"{exchange.Method} {exchange.Url}\n" + string.Join("\n", exchange.RequestHeaders.Select(h => $"{h.Key}: {h.Value}"));
        ResponseHeaders = $"{StatusText}\n" + string.Join("\n", exchange.ResponseHeaders.Select(h => $"{h.Key}: {h.Value}"));
        RequestBody = exchange.RequestBody ?? string.Empty;
        ResponseBody = exchange.ResponseBody ?? exchange.Error ?? string.Empty;
    }

    public HttpExchange Exchange { get; }

    /// <summary>Whether the exchange had finished when this snapshot was taken.</summary>
    public bool IsComplete { get; }

    public string Title { get; }

    public string StatusText { get; }

    public string TimingText { get; }

    public string RequestHeaders { get; }

    public string ResponseHeaders { get; }

    public string RequestBody { get; }

    public string ResponseBody { get; }

    public bool IsSuccess => Exchange.IsSuccess;

    public string Curl
    {
        get
        {
            var lines = new List<string> { $"curl -X {Exchange.Method} \"{Exchange.Url}\"" };
            lines.AddRange(Exchange.RequestHeaders.Select(h => $"  -H \"{h.Key}: {h.Value}\""));
            if (!string.IsNullOrEmpty(Exchange.RequestBody) && JsonTools.IsValidJson(Exchange.RequestBody))
            {
                lines.Add($"  -d '{Exchange.RequestBody.ReplaceLineEndings(" ").Replace("'", "'\\''")}'");
            }

            return string.Join(" \\\n", lines);
        }
    }
}

/// <summary>An image in a result, decoded for display.</summary>
public sealed class ImageItemViewModel
{
    public ImageItemViewModel(MediaArtifact artifact, BitmapSource? bitmap)
    {
        Artifact = artifact;
        Bitmap = bitmap;
        Caption = bitmap is null
            ? $"{artifact.MimeType} · {artifact.Url ?? "unavailable"}"
            : $"{bitmap.PixelWidth}×{bitmap.PixelHeight} · {artifact.MimeType} · {artifact.ByteLength / 1024d:0} KB";
    }

    public MediaArtifact Artifact { get; }

    public BitmapSource? Bitmap { get; }

    public string Caption { get; }
}

/// <summary>Observable view of an <see cref="ExecutionResult"/>; call <see cref="Refresh"/> after the result changes.</summary>
public sealed partial class ResultViewModel : ObservableObject
{
    public ResultViewModel(ExecutionResult result)
    {
        Result = result;
        Refresh();
    }

    public ExecutionResult Result { get; }

    public string Vendor => Result.ProfileName;

    public string ModelId => Result.ModelId;

    public string Title => Result.ModelName;

    public string KindText => ExecutionKindResolver.Describe(Result.Kind);

    public ResultStatus Status => Result.Status;

    public bool IsRunning => Result.Status is ResultStatus.Running or ResultStatus.Pending;

    /// <summary>Running asynchronous job (video): status and progress are shown instead of the spinner.</summary>
    public bool HasJobProgress => Result.Status == ResultStatus.Running && Result.JobStatus is not null;

    public bool IsIndeterminate => IsRunning && Result.JobProgress is null;

    public double JobProgressPercent => (Result.JobProgress ?? 0) * 100;

    public string JobText
    {
        get
        {
            if (Result.JobStatus is null)
            {
                return string.Empty;
            }

            var elapsed = Result.StartedAt is { } started ? $" · {(DateTimeOffset.Now - started).TotalSeconds:0} s" : string.Empty;
            var percent = Result.JobProgress is { } p ? $" · {p * 100:0} %" : string.Empty;
            var expected = Result.JobExpectedSeconds is { } e ? $" (vendor expects ~{e} s)" : string.Empty;
            return $"Job {Result.JobStatus.Replace('_', ' ')}{percent}{elapsed}{expected}";
        }
    }

    public string StatusText => Result.Status switch
    {
        ResultStatus.Pending => "Queued",
        ResultStatus.Running when Result.JobStatus is not null => $"Job {Result.JobStatus.Replace('_', ' ')}",
        ResultStatus.Running => "Running…",
        ResultStatus.Succeeded => "OK",
        ResultStatus.Failed => "Failed",
        ResultStatus.Cancelled => "Cancelled",
        _ => Result.Status.ToString(),
    };

    public double SortLatency => Result.LatencyMs ?? double.MaxValue;

    public decimal SortCost => Result.CostUsd ?? decimal.MaxValue;

    public int SortLength => Result.OutputLength;

    public string LatencyText => Result.LatencyMs is { } ms ? FormatMs(ms) : "–";

    public string HeadersLatencyText => Result.HeadersLatencyMs is { } ms ? FormatMs(ms) : "–";

    public string InputTokensText => Result.Usage.InputTokens?.ToString("N0", CultureInfo.InvariantCulture) ?? "–";

    public string OutputTokensText
    {
        get
        {
            var output = Result.Usage.OutputTokens?.ToString("N0", CultureInfo.InvariantCulture) ?? "–";
            return Result.Usage.ReasoningTokens is > 0 ? $"{output} ({Result.Usage.ReasoningTokens:N0} reasoning)" : output;
        }
    }

    public string TokensText => $"{InputTokensText} → {OutputTokensText}";

    public string TokensPerSecondText => Result.TokensPerSecond is { } t ? t.ToString("0.0", CultureInfo.InvariantCulture) : "–";

    public string CostText => Result.CostUsd is { } c ? "$" + c.ToString(c < 0.01m ? "0.######" : "0.####", CultureInfo.InvariantCulture) : "–";

    public string LengthText => Result.OutputLength.ToString("N0", CultureInfo.InvariantCulture);

    public string? FinishReason => Result.FinishReason;

    public string? Text => Result.Text;

    public string FirstLine
    {
        get
        {
            var t = (Result.Text ?? Result.Error ?? string.Empty).ReplaceLineEndings(" ");
            return t.Length > 160 ? t[..160] + "…" : t;
        }
    }

    public bool HasText => !string.IsNullOrEmpty(Result.Text);

    public string? ReasoningText => Result.ReasoningText;

    public bool HasReasoning => !string.IsNullOrWhiteSpace(Result.ReasoningText);

    public string? Error => Result.Error;

    public bool HasError => Result.Error is not null;

    public MediaArtifact? Audio => Result.Audio;

    public bool HasAudio => Result.Audio?.Base64Data is not null;

    public MediaArtifact? Video => Result.Video;

    public bool HasVideo => Result.Video?.Base64Data is not null;

    [ObservableProperty]
    public partial IReadOnlyList<ImageItemViewModel> Images { get; set; } = [];

    public bool HasImages => Images.Count > 0;

    public IReadOnlyList<AssertionResult> Assertions => Result.Assertions;

    public bool HasAssertions => Result.Assertions.Count > 0;

    public bool? ChecksPassed => Result.Assertions.Count == 0 ? null : Result.AllAssertionsPassed;

    public string ChecksText => Result.Assertions.Count == 0 ? string.Empty : $"{Result.AssertionsPassed}/{Result.Assertions.Count} checks";

    [ObservableProperty]
    public partial IReadOnlyList<ExchangeViewModel> Exchanges { get; set; } = [];

    [ObservableProperty]
    public partial ExchangeViewModel? SelectedExchange { get; set; }

    public void Refresh()
    {
        if (Images.Count != Result.Images.Count)
        {
            Images = Result.Images.Select(a => new ImageItemViewModel(a, Decode(a))).ToList();
        }

        List<HttpExchange> exchanges;
        lock (Result.Exchanges)
        {
            exchanges = Result.Exchanges.ToList();
        }

        if (Exchanges.Count != exchanges.Count || Exchanges.Any(x => !x.IsComplete && (x.Exchange.StatusCode is not null || x.Exchange.Error is not null)))
        {
            Exchanges = exchanges.Select((x, i) => new ExchangeViewModel(x, i)).ToList();
            SelectedExchange = Exchanges.LastOrDefault(x => x.Exchange.Method == "POST") ?? Exchanges.LastOrDefault();
        }

        OnPropertyChanged(string.Empty);
    }

    private static BitmapSource? Decode(MediaArtifact artifact)
    {
        var bytes = artifact.GetBytes();
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string FormatMs(double ms) =>
        ms >= 10_000 ? (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s" : ms.ToString("N0", CultureInfo.InvariantCulture) + " ms";

    [RelayCommand]
    private void CopyText() => DialogService.CopyText(Result.Text);

    [RelayCommand]
    private void CopyCurl() => DialogService.CopyText(SelectedExchange?.Curl);

    [RelayCommand]
    private void CopyRequest() => DialogService.CopyText(SelectedExchange?.RequestBody);

    [RelayCommand]
    private void CopyResponse() => DialogService.CopyText(SelectedExchange?.ResponseBody);

    [RelayCommand]
    private static void OpenImage(ImageItemViewModel? image)
    {
        var bytes = image?.Artifact.GetBytes();
        if (bytes is not null)
        {
            var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes))[..16];
            DialogService.OpenWithShell(DialogService.WriteTempFile(bytes, image!.Artifact.FileExtension, key));
        }
        else if (image?.Artifact.Url is { } url)
        {
            DialogService.OpenWithShell(url);
        }
    }

    [RelayCommand]
    private void SaveImage(ImageItemViewModel? image)
    {
        var bytes = image?.Artifact.GetBytes();
        if (bytes is null)
        {
            return;
        }

        var ext = image!.Artifact.FileExtension;
        var path = new DialogService().SaveFile($"Image (*{ext})|*{ext}|All files (*.*)|*.*", $"{SafeFileName(Result.ModelId)}{ext}");
        if (path is not null)
        {
            File.WriteAllBytes(path, bytes);
        }
    }

    internal static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
