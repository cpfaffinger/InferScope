using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace InferScope.App.Views;

public partial class CompareView : UserControl
{
    public CompareView() => InitializeComponent();

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } element)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = element;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
