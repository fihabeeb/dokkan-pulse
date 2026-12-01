using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class LeaderSkillEditorView : UserControl
{
    public LeaderSkillEditorView() => InitializeComponent();

    /// <summary>Tells the details panel which field has focus: the nearest element with a string Tag (the column name).</summary>
    private void Form_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is not LeaderSkillEditorViewModel vm) return;
        for (var d = e.NewFocus as DependencyObject; d != null && d != sender; d = ParentOf(d))
        {
            if (d is FrameworkElement { Tag: string field } && (field.Contains('_') || field is LeaderSkillEditorViewModel.FieldSetName or LeaderSkillEditorViewModel.FieldSetDescription))
            {
                vm.FocusField(field);
                return;
            }
        }
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
