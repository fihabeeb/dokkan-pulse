using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class CategoriesEditorView : UserControl
{
    private Point? _dragStart;
    private CategoryEntry? _dragItem;

    public CategoriesEditorView() => InitializeComponent();

    private CategoriesEditorViewModel? Vm => DataContext as CategoriesEditorViewModel;

    // ------------------------------------------------------------------ drag to reorder

    private void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        // Not from the ↑ / ↓ / ✕ buttons
        _dragItem = FindParent<ButtonBase>(source) == null ? (FindParent<ListBoxItem>(source)?.DataContext as CategoryEntry) : null;
        _dragStart = _dragItem == null ? null : e.GetPosition(List);
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start || _dragItem == null) return;
        var d = e.GetPosition(List) - start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var item = _dragItem;
        _dragStart = null;
        _dragItem = null;
        DragDrop.DoDragDrop(List, new DataObject(typeof(CategoryEntry), item), DragDropEffects.Move);
    }

    private void List_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(CategoryEntry)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void List_Drop(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || e.Data.GetData(typeof(CategoryEntry)) is not CategoryEntry item) return;
        var target = FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as CategoryEntry;
        var index = target == null ? vm.Items.Count - 1 : vm.Items.IndexOf(target);
        vm.MoveTo(item, index);
        e.Handled = true;
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
