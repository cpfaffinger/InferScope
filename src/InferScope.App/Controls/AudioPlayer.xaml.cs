using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using InferScope.App.Services;
using InferScope.Core.Models;
using Wpf.Ui.Controls;

namespace InferScope.App.Controls;

/// <summary>Minimal audio player for TTS output.</summary>
public partial class AudioPlayer : UserControl
{
    public static readonly DependencyProperty ArtifactProperty = DependencyProperty.Register(
        nameof(Artifact), typeof(MediaArtifact), typeof(AudioPlayer), new PropertyMetadata(null, (d, _) => ((AudioPlayer)d).Load()));

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool isPlaying;
    private string? filePath;

    public AudioPlayer()
    {
        InitializeComponent();
        timer.Tick += (_, _) => UpdatePosition();
    }

    public MediaArtifact? Artifact
    {
        get => (MediaArtifact?)GetValue(ArtifactProperty);
        set => SetValue(ArtifactProperty, value);
    }

    private void Load()
    {
        Stop();
        filePath = null;
        var bytes = Artifact?.GetBytes();
        if (bytes is null || bytes.Length == 0)
        {
            Media.Source = null;
            return;
        }

        var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes))[..16];
        filePath = DialogService.WriteTempFile(bytes, Artifact!.FileExtension, key);
        Media.Source = new Uri(filePath);
    }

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
            Media.Play();
            isPlaying = true;
            timer.Start();
        }

        PlayButton.Icon = new SymbolIcon(isPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24);
    }

    private void OnStop(object sender, RoutedEventArgs e) => Stop();

    private void Stop()
    {
        Media.Stop();
        isPlaying = false;
        timer.Stop();
        PlayButton.Icon = new SymbolIcon(SymbolRegular.Play24);
        Position.Value = 0;
        UpdatePosition();
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (Media.NaturalDuration.HasTimeSpan)
        {
            Position.Maximum = Math.Max(0.1, Media.NaturalDuration.TimeSpan.TotalSeconds);
        }

        UpdatePosition();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e) => Stop();

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        TimeText.Text = "Cannot play this format";
        Stop();
    }

    private void OnSeek(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        Media.Position = TimeSpan.FromSeconds(Position.Value);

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

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var bytes = Artifact?.GetBytes();
        if (bytes is null)
        {
            return;
        }

        var ext = Artifact!.FileExtension;
        var path = new DialogService().SaveFile($"Audio (*{ext})|*{ext}|All files (*.*)|*.*", $"speech{ext}");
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
    }
}
