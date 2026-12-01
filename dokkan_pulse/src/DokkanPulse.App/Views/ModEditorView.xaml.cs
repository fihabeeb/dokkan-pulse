using System.Windows;
using System.Windows.Controls;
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
