using System.Windows;
using System.Windows.Input;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class TemplatesWindow : Window
{
    public TemplatesWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private TemplatesViewModel? Vm => DataContext as TemplatesViewModel;

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.LoadCommand.CanExecute(null) == true) Vm.LoadCommand.Execute(null);
    }

    /// <summary>In the search box, ↓ moves into the list and Enter loads the selected template.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && List.Items.Count > 0)
        {
            List.Focus();
            (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) as UIElement)?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Vm?.LoadCommand.CanExecute(null) == true)
        {
            Vm.LoadCommand.Execute(null);
            e.Handled = true;
        }
    }
}
