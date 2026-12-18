using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace InferScope.App.Services;

/// <summary>File dialogs, confirmations and shell helpers.</summary>
public sealed class DialogService
{
    public const string JsonFilter = "JSON files (*.json)|*.json|All files (*.*)|*.*";
    public const string ImageFilter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.gif|All files (*.*)|*.*";
    public const string AudioFilter = "Audio (*.mp3;*.wav;*.m4a;*.ogg;*.flac;*.webm)|*.mp3;*.wav;*.m4a;*.ogg;*.flac;*.webm|All files (*.*)|*.*";

    public string? OpenFile(string filter, string? title = null)
    {
        var dialog = new OpenFileDialog { Filter = filter, Title = title ?? "Open" };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }

    public string? SaveFile(string filter, string defaultFileName, string? title = null)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = defaultFileName, Title = title ?? "Save", AddExtension = true };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }

    public bool Confirm(string message, string title = "InferScope") =>
        MessageBox.Show(Application.Current.MainWindow!, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public bool? ConfirmWithCancel(string message, string title = "InferScope") =>
        MessageBox.Show(Application.Current.MainWindow!, message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    public void Error(string message, string title = "InferScope") =>
        MessageBox.Show(Application.Current.MainWindow!, message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public void Info(string message, string title = "InferScope") =>
        MessageBox.Show(Application.Current.MainWindow!, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public static void OpenWithShell(string pathOrUrl)
    {
        try
        {
            Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            MessageBox.Show($"Could not open {pathOrUrl}:\n{ex.Message}", "InferScope", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Writes bytes to a temp file (stable name per content key) and returns its path.</summary>
    public static string WriteTempFile(byte[] bytes, string extension, string key)
    {
        var dir = Path.Combine(Path.GetTempPath(), "InferScope");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{key}{extension}");
        if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
        {
            File.WriteAllBytes(path, bytes);
        }

        return path;
    }

    public static void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Clipboard busy: ignore.
        }
    }
}
