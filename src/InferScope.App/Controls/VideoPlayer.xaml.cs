using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InferScope.App.Services;
using InferScope.Core.Models;
using Wpf.Ui.Controls;

namespace InferScope.App.Controls;

/// <summary>Inline player for generated videos (plays a temp copy through Media Foundation).</summary>
public partial class VideoPlayer : UserControl
{
    public static readonly DependencyProperty ArtifactProperty = DependencyProperty.Register(
        nameof(Artifact), typeof(MediaArtifact), typeof(VideoPlayer), new PropertyMetadata(null, (d, _) => ((VideoPlayer)d).Load()));

    public static readonly DependencyProperty MaxVideoHeightProperty = DependencyProperty.Register(
        nameof(MaxVideoHeight), typeof(double), typeof(VideoPlayer), new PropertyMetadata(320d));

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool isPlaying;
    private string? filePath;

    public VideoPlayer()
    {
        InitializeComponent();
        timer.Tick += (_, _) => UpdatePosition();
    }

    public MediaArtifact? Artifact
    {
        get => (MediaArtifact?)GetValue(ArtifactProperty);
        set => SetValue(ArtifactProperty, value);
    }

    public double MaxVideoHeight
    {
        get => (double)GetValue(MaxVideoHeightProperty);
        set => SetValue(MaxVideoHeightProperty, value);
    }

    private void Load()
    {
        Stop();
        filePath = null;
        FailedText.Visibility = Visibility.Collapsed;
        var bytes = Artifact?.GetBytes();
        if (bytes is null || bytes.Length == 0)
        {
            Media.Source = null;
            return;
        }

        var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes))[..16];
        filePath = DialogService.WriteTempFile(bytes, Artifact!.FileExtension is ".bin" ? ".mp4" : Artifact.FileExtension, key);
        Media.Source = new Uri(filePath);

        // Render the first frame as a poster.
        Media.IsMuted = true;
        Media.Play();
        Media.Pause();
        UpdateButtons();
    }

    private void OnSurfaceClick(object sender, MouseButtonEventArgs e) => OnPlayPause(sender, e);

    private void OnPlayPause(object sender, RoutedEventArgs e)
    {
        if (Media.Source is null)
        {
            return;
        }

        if (isPlaying)
        {
            Media.Pause();
            isPlaying = false;
            timer.Stop();
        }
        else
        {
            Media.IsMuted = MuteButton.Tag is true;
            Media.Play();
            isPlaying = true;
            timer.Start();
        }

        UpdateButtons();
    }

    private void OnMute(object sender, RoutedEventArgs e)
    {
        var muted = MuteButton.Tag is not true;
        MuteButton.Tag = muted;
        if (isPlaying)
        {
            Media.IsMuted = muted;
        }

        MuteButton.Icon = new SymbolIcon(muted ? SymbolRegular.SpeakerMute24 : SymbolRegular.Speaker224);
    }

    private void Stop()
    {
        Media.Stop();
        isPlaying = false;
        timer.Stop();
        Position.Value = 0;
        UpdateButtons();
        UpdatePosition();
    }

    private void UpdateButtons()
    {
        PlayButton.Icon = new SymbolIcon(isPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24);
        PlayOverlay.Visibility = isPlaying || Media.Source is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (Media.NaturalDuration.HasTimeSpan)
        {
            Position.Maximum = Math.Max(0.1, Media.NaturalDuration.TimeSpan.TotalSeconds);
        }

        UpdatePosition();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        Media.Pause();
        Media.Position = TimeSpan.Zero;
        isPlaying = false;
        timer.Stop();
        Position.Value = 0;
        UpdateButtons();
        UpdatePosition();
    }

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        FailedText.Visibility = Visibility.Visible;
        PlayOverlay.Visibility = Visibility.Collapsed;
        isPlaying = false;
        timer.Stop();
    }

    private void OnSeek(object sender, MouseButtonEventArgs e)
    {
        Media.Position = TimeSpan.FromSeconds(Position.Value);
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        var position = Media.Position;
        if (isPlaying)
        {
            Position.Value = position.TotalSeconds;
        }

        var total = Media.NaturalDuration.HasTimeSpan ? Media.NaturalDuration.TimeSpan : TimeSpan.Zero;
        TimeText.Text = $"{position:m\\:ss} / {total:m\\:ss}";
    }

    private void OnOpenExternal(object sender, RoutedEventArgs e)
    {
        if (filePath is not null)
        {
            Media.Pause();
            isPlaying = false;
            timer.Stop();
            UpdateButtons();
            DialogService.OpenWithShell(filePath);
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var bytes = Artifact?.GetBytes();
        if (bytes is null)
        {
            return;
        }

        var ext = Artifact!.FileExtension is ".bin" ? ".mp4" : Artifact.FileExtension;
        var path = new DialogService().SaveFile($"Video (*{ext})|*{ext}|All files (*.*)|*.*", $"video{ext}");
        if (path is not null)
        {
            File.WriteAllBytes(path, bytes);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        Media.Stop();
        isPlaying = false;
        UpdateButtons();
    }
}
