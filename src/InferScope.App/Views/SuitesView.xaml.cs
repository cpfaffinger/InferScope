using System.Windows.Controls;
using InferScope.App.ViewModels;

namespace InferScope.App.Views;

public partial class SuitesView : UserControl
{
    public SuitesView() => InitializeComponent();

    private void OnFailureSelected(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is SuitesViewModel vm && sender is ListBox { SelectedItem: FailureItem item })
        {
            vm.SelectEntryCommand.Execute(item.Entry);
        }
    }
}
