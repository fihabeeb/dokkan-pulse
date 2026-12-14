using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class CategoryListView : UserControl
{
    public CategoryListView() => InitializeComponent();

    private CategoryListViewModel? Vm => DataContext as CategoryListViewModel;

    /// <summary>Double-click = Use (from the builder), else Copy ID.</summary>
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (vm.CanUse) { if (vm.UseCommand.CanExecute(null)) vm.UseCommand.Execute(null); }
        else if (vm.CopyIdCommand.CanExecute(null)) vm.CopyIdCommand.Execute(null);
    }

    /// <summary>Enter uses the top match; ↓ moves into the list.</summary>
    private void Search_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (e.Key == Key.Enter && vm.CanUse && vm.UseCommand.CanExecute(null))
        {
            vm.UseCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Grid.Items.Count > 0)
        {
            Grid.Focus();
            if (Grid.SelectedItem != null) Grid.ScrollIntoView(Grid.SelectedItem);
            e.Handled = true;
        }
    }

    public void FocusSearch() => Search.Focus();
}
