using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class SuperAttacksEditorView : UserControl
{
    public SuperAttacksEditorView() => InitializeComponent();

    /// <summary>Tells the details panel which field has focus: the nearest element whose Tag is a column name.</summary>
    private void Form_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is not SuperAttacksEditorViewModel vm) return;
        for (var d = e.NewFocus as DependencyObject; d != null && d != Form; d = ParentOf(d))
        {
            if (d is FrameworkElement { Tag: string field } && (field.Contains('_') || field is "style" or "type" or "priority"))
            {
                vm.FocusField(field);
                return;
            }
        }
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
