using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.App.Views;

public partial class ModEditorView : UserControl
{
    public ModEditorView()
    {
        InitializeComponent();
    }

    private ModEditorViewModel? Vm => DataContext as ModEditorViewModel;

    // ------------------------------------------------------------------ keyboard shortcuts

    /// <summary>
    /// Ctrl+S save (or add, for a new row), Ctrl+N new passive, Ctrl+Enter add as new row,
    /// Ctrl+B condition builder. Not while a dropdown list is open: Enter / Esc keep their meaning there.
    /// </summary>
    private void Shortcuts_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key is not (Key.S or Key.N or Key.Enter or Key.B)) return;
        if (IsInOpenDropdown(e.OriginalSource as DependencyObject)) return;

        // Values typed into a box are normally saved when it loses focus: save them now.
        if (Keyboard.FocusedElement is TextBox box)
            BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();

        // Active Skill tab: Ctrl+S saves the set and the effect, Ctrl+B opens the conditions builder.
        if (vm.SelectedTab == ModEditorViewModel.ActiveTab)
        {
            if (e.Key == Key.S) { vm.Active.SaveAll(); e.Handled = true; }
            else if (e.Key == Key.B) { vm.Active.OpenConditionBuilderCommand.Execute(null); e.Handled = true; }
            return;
        }

        // Super Attacks tab: Ctrl+S saves the SA and the effect, Ctrl+B opens the focused conditions' builder.
        if (vm.SelectedTab == ModEditorViewModel.SuperAttacksTab)
        {
            if (e.Key == Key.S) { vm.SuperAttacks.SaveAll(); e.Handled = true; }
            else if (e.Key == Key.B) { vm.SuperAttacks.OpenFocusedBuilder(); e.Handled = true; }
            return;
        }

        // Leader Skill tab: Ctrl+S saves (name/description, then the row), Ctrl+B opens the condition builder.
        if (vm.SelectedTab == ModEditorViewModel.LeaderTab)
        {
            if (e.Key == Key.S) { vm.Leader.SaveAll(); e.Handled = true; }
            else if (e.Key == Key.B) { Run(vm.Leader.OpenConditionBuilderCommand); e.Handled = true; }
            return;
        }

        // Card / Categories tab: Ctrl+S saves that tab; the passive shortcuts don't apply there.
        if (vm.SelectedTab != ModEditorViewModel.PassiveTab)
        {
            if (e.Key == Key.S)
            {
                Run(vm.SelectedTab == ModEditorViewModel.CardTab ? vm.Card.SaveCommand : vm.Categories.SaveCommand);
                e.Handled = true;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.S: vm.SaveOrAdd(); break;
            case Key.N: Run(vm.ClearCommand); break;
            case Key.Enter: Run(vm.AddNewCommand); break;
            case Key.B: Run(vm.OpenConditionBuilderCommand); break;
        }
        e.Handled = true;
    }

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    /// <summary>True inside a code picker or combo box whose list is open.</summary>
    private static bool IsInOpenDropdown(DependencyObject? element)
    {
        for (var e = element; e != null; e = UpParent(e))
        {
            if (e is Controls.CodePicker { IsListOpen: true }) return true;
            if (e is ComboBox { IsDropDownOpen: true }) return true;
            if (e is ComboBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is ComboBox { IsDropDownOpen: true }) return true;
        }
        return false;
    }

    private static DependencyObject? UpParent(DependencyObject e) =>
        (e is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(e) : null) ?? LogicalTreeHelper.GetParent(e);

    /// <summary>Tells the details panel which field has focus: the nearest element with a string Tag.</summary>
    private void Form_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        for (var d = e.NewFocus as DependencyObject; d != null && d != Form; d = ParentOf(d))
        {
            if (d is FrameworkElement { Tag: string field } && field.Contains('_'))
            {
                Vm?.FocusField(field);
                return;
            }
        }
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>An option picked next to eff_value1/2/3 fills that value, then the picker resets.</summary>
    private void OptionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: CodeOption option, Tag: string which } box || Vm == null) return;
        var command = which switch
        {
            "1" => Vm.PickEffValue1Command,
            "2" => Vm.PickEffValue2Command,
            _ => Vm.PickEffValue3Command,
        };
        command.Execute(option);
        box.SelectedItem = null;
    }
}
