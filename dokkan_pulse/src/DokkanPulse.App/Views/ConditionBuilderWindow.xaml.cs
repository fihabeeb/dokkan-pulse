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

    /// <summary>The Categories list beside the builder (one, non-modal; closed with the builder).</summary>
    private CategoryListWindow? _categories;

    /// <summary>Remembers which category field was focused last: the Categories list fills that one.</summary>
    private void CategoryField_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string which } && int.TryParse(which, out var n) && Vm != null) Vm.FocusedCategoryField = n;
    }

    /// <summary>Categories…: opens (or brings back) the list of all categories, which stays open while building.</summary>
    private void ShowCategories_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (sender is FrameworkElement { Tag: string which } && int.TryParse(which, out var n)) vm.FocusedCategoryField = n;
        if (_categories is { IsLoaded: true })
        {
            _categories.Activate();
            return;
        }
        _categories = new CategoryListWindow
        {
            Owner = this,
            DataContext = new CategoryListViewModel(vm.Categories?.Categories, vm.UseCategory, Clipboard.SetText),
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Left + Width - 40,
            Top = Top + 40,
        };
        _categories.Closed += (_, _) => _categories = null;
        _categories.Show();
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

    /// <summary>Copy button beside a preview line: the text is in the button's Tag.</summary>
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text } || Vm is null) return;
        if (text.Length == 0)
        {
            Vm.MessageIsError = false;
            Vm.Message = "Nothing to copy – that line is empty.";
            return;
        }
        try
        {
            Clipboard.SetText(text);
            Vm.MessageIsError = false;
            Vm.Message = "Copied.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Vm.MessageIsError = true;
            Vm.Message = "Couldn't copy – the clipboard is busy. Try again.";
        }
    }
}
