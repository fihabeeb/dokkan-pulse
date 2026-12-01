using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class ModsListView : UserControl
{
    public ModsListView()
    {
        InitializeComponent();
    }

    private ModsListViewModel? Vm => DataContext as ModsListViewModel;

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.OpenSelectedCommand.CanExecute(null) == true) Vm.OpenSelectedCommand.Execute(null);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Vm?.OpenSelectedCommand.CanExecute(null) != true) return;
        Vm.OpenSelectedCommand.Execute(null);
        e.Handled = true;
    }
}
