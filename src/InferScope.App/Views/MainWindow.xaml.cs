using System.ComponentModel;
using InferScope.App.ViewModels;
using Wpf.Ui.Controls;

namespace InferScope.App.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.OnClosing();
        }
    }
}
