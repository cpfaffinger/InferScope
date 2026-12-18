using System.Windows;
using System.Windows.Threading;
using InferScope.App.Services;
using InferScope.App.ViewModels;
using InferScope.App.Views;

namespace InferScope.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var services = AppServices.Create();
        ThemeService.Apply(services.Workspace.Settings.Theme);

        var main = new MainViewModel(services);
        var window = new MainWindow { DataContext = main };
        MainWindow = window;
        window.Show();
        main.OnStarted();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"An unexpected error occurred:\n\n{e.Exception.Message}\n\n{e.Exception.GetType().FullName}",
            "InferScope",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
