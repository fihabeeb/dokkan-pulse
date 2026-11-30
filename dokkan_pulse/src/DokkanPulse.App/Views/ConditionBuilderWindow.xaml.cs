using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.App.Views;

public partial class ConditionBuilderWindow : Window
{
    public ConditionBuilderWindow() => InitializeComponent();

    private ConditionBuilderViewModel? Vm => DataContext as ConditionBuilderViewModel;

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        Vm?.Select(e.NewValue as ConditionTreeItem);

    private void ModList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.AddModConditionCommand.CanExecute(null) == true) Vm.AddModConditionCommand.Execute(null);
    }

    private void BuiltInList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.AddBuiltInCommand.CanExecute(null) == true) Vm.AddBuiltInCommand.Execute(null);
    }

    /// <summary>Enter adds the top match; ↓ moves into the list.</summary>
    private void BuiltInSearch_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm == null) return;
        if (e.Key == Key.Enter && Vm.AddBuiltInCommand.CanExecute(null))
        {
            Vm.AddBuiltInCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && BuiltInList.Items.Count > 0)
        {
            BuiltInList.Focus();
            (BuiltInList.ItemContainerGenerator.ContainerFromItem(BuiltInList.SelectedItem) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void OptionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: CodeOption option, Tag: string which } box || Vm == null) return;
        var command = which switch
        {
            "1" => Vm.PickNewValue1Command,
            "2" => Vm.PickNewValue2Command,
            _ => Vm.PickNewValue3Command,
        };
        command.Execute(option);
        box.SelectedItem = null;
    }
}
