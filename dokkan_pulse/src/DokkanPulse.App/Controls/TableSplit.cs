using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DokkanPulse.App.Controls;

/// <summary>Where the tables' heights are remembered (settings.json; <see cref="Services.AppServices"/>).</summary>
public interface ITableHeightStore
{
    double? TableHeight(string key);
    void SaveTableHeight(string key, double height);
}

/// <summary>
/// 2.0.2: the drag handle between a tab's form and its table. Put on a <see cref="GridSplitter"/> in the
/// row between them: the form's row (above) is star-sized and scrolls, the table's row (below) gets a
/// height in pixels, which is restored from settings.json when the tab is shown and saved when a drag ends.
/// The rows' MinHeight keep both usable. While the table is hidden (e.g. no effects yet) its row shrinks
/// to fit and the handle hides.
/// </summary>
public static class TableSplit
{
    /// <summary>Set once at start-up (the app's services); null in tests that don't need saving.</summary>
    public static ITableHeightStore? Store { get; set; }

    /// <summary>Used when nothing is saved and the form's height can't be measured yet.</summary>
    public const double FallbackTableHeight = 260;

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(TableSplit), new PropertyMetadata(null, OnKeyChanged));

    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not GridSplitter splitter || e.OldValue != null) return;
        splitter.ResizeDirection = GridResizeDirection.Rows;
        splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        splitter.Loaded += (_, _) => Attach(splitter);
        splitter.DragCompleted += (_, _) => Save(splitter);
    }

    /// <summary>The grid's form row (above the handle), table row (below) and the table element.</summary>
    private static (Grid Grid, RowDefinition Form, RowDefinition Table, FrameworkElement? TableElement)? Parts(GridSplitter splitter)
    {
        if (splitter.Parent is not Grid grid) return null;
        var row = Grid.GetRow(splitter);
        if (row < 1 || row + 1 >= grid.RowDefinitions.Count) return null;
        var table = grid.Children.OfType<FrameworkElement>().FirstOrDefault(c => c != splitter && Grid.GetRow(c) == row + 1);
        return (grid, grid.RowDefinitions[row - 1], grid.RowDefinitions[row + 1], table);
    }

    /// <summary>Table heights set while no store is attached (tests), so a tab shown again keeps its split.</summary>
    private static readonly Dictionary<string, double> Unsaved = [];

    private static double? Saved(string key) =>
        Store?.TableHeight(key) ?? (Unsaved.TryGetValue(key, out var h) ? h : null);

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(TableSplit), new PropertyMetadata(false));

    private static void Attach(GridSplitter splitter)
    {
        if (Parts(splitter) is not { } p) return;
        if (p.TableElement is { } table && !(bool)table.GetValue(HookedProperty))
        {
            table.SetValue(HookedProperty, true);
            table.IsVisibleChanged += (_, _) => Apply(splitter);
        }
        // After layout, so the form's natural height is known for the default split.
        splitter.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Apply(splitter));
    }

    /// <summary>Puts the saved (or default) table height on the table row; hides the handle with the table.</summary>
    public static void Apply(GridSplitter splitter)
    {
        if (Parts(splitter) is not { } p || GetKey(splitter) is not { } key) return;
        var shown = p.TableElement?.Visibility == Visibility.Visible;
        splitter.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            p.Table.Height = GridLength.Auto;
            return;
        }
        var height = Saved(key) ?? DefaultHeight(splitter, p.Grid, p.Form, p.Table);
        p.Table.Height = new GridLength(Math.Max(height, p.Table.MinHeight));
    }

    /// <summary>Nothing saved: the form keeps its natural height and the table gets the rest (at least its minimum).</summary>
    private static double DefaultHeight(GridSplitter splitter, Grid grid, RowDefinition formRow, RowDefinition tableRow)
    {
        var formIndex = grid.RowDefinitions.IndexOf(formRow);
        var form = grid.Children.OfType<FrameworkElement>().FirstOrDefault(c => Grid.GetRow(c) == formIndex);
        var formHeight = form switch
        {
            ScrollViewer { ExtentHeight: > 0 } sv => sv.ExtentHeight + sv.Margin.Top + sv.Margin.Bottom,
            { DesiredSize.Height: > 0 } f => f.DesiredSize.Height,
            _ => 0,
        };
        if (grid.ActualHeight <= 0 || formHeight <= 0) return FallbackTableHeight;
        var rest = grid.ActualHeight - formHeight - splitter.ActualHeight;
        return Math.Max(rest, Math.Max(tableRow.MinHeight, FallbackTableHeight));
    }

    /// <summary>A drag ended: remember the table's height.</summary>
    public static void Save(GridSplitter splitter)
    {
        if (Parts(splitter) is not { } p || GetKey(splitter) is not { } key) return;
        var height = p.Table.ActualHeight;
        if (height <= 0) return;
        // Keep the row in pixels (GridSplitter may have turned the form row into pixels too: star it again).
        p.Table.Height = new GridLength(height);
        p.Form.Height = new GridLength(1, GridUnitType.Star);
        if (Store != null) Store.SaveTableHeight(key, height);
        else Unsaved[key] = height;
    }
}
