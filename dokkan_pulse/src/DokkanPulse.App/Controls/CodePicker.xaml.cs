using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.Core;

namespace DokkanPulse.App.Controls;

/// <summary>
/// Searchable dropdown for a code list or a game DB lookup: shows "78 – Guard Against All Attacks".
/// Click or tab in to see the whole list; type a number or words to filter
/// ("guard" finds 78); ↑/↓ to move, Enter/Tab to pick, Esc to cancel.
/// Typing a number that isn't in the list and pressing Enter uses it anyway
/// (for codes not yet in the codes file). Obsolete codes are greyed out.
/// </summary>
public partial class CodePicker : UserControl
{
    public static readonly DependencyProperty ListProperty = DependencyProperty.Register(
        nameof(List), typeof(IPickList), typeof(CodePicker), new PropertyMetadata(null, (d, e) => ((CodePicker)d).ListChanged(e.OldValue as IPickList, e.NewValue as IPickList)));

    public static readonly DependencyProperty SelectedIdProperty = DependencyProperty.Register(
        nameof(SelectedId), typeof(long?), typeof(CodePicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CodePicker)d).ShowSelected()));

    private bool _settingText;
    private bool _typed;

    // The list is a Popup with StaysOpen="True": with StaysOpen="False" the mouse-up that ends
    // the click opening it counts as a click outside and closes it straight away. So we close it
    // ourselves: Esc, picking an item, the box losing keyboard focus, the window being
    // deactivated/moved/resized, a click anywhere in the window outside the box, or a click on
    // the box while the list is open (like a normal dropdown).
    private Window? _window;

    public CodePicker()
    {
        InitializeComponent();
        Pop.Closed += (_, _) => { if (!Box.IsKeyboardFocusWithin) _typed = false; };
        Loaded += (_, _) => { HookWindow(Window.GetWindow(this)); Watch(List); };
        Unloaded += (_, _) => { Close(); HookWindow(null); Watch(null); };
    }

    // The code list being watched for edits (Codes screen), only while the picker is on screen.
    private IPickList? _watched;

    private void ListChanged(IPickList? oldList, IPickList? newList)
    {
        if (IsLoaded) Watch(newList);
        ShowSelected();
    }

    private void Watch(IPickList? list)
    {
        if (_watched == list) return;
        if (_watched != null) _watched.Changed -= List_Changed;
        _watched = list;
        if (_watched != null) _watched.Changed += List_Changed;
    }

    /// <summary>A code was edited or added: show its new name (unless the user is typing in the box).</summary>
    private void List_Changed(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => List_Changed(sender, e)); return; }
        if (!_typed && !Pop.IsOpen) ShowSelected();
    }

    /// <summary>True while the list is showing.</summary>
    internal bool IsListOpen => Pop.IsOpen;

    private void HookWindow(Window? window)
    {
        if (_window == window) return;
        if (_window != null)
        {
            _window.PreviewMouseDown -= Window_PreviewMouseDown;
            _window.PreviewMouseWheel -= Window_PreviewMouseWheel;
            _window.Deactivated -= Window_Closes;
            _window.LocationChanged -= Window_Closes;
            _window.SizeChanged -= Window_Closes;
            _window.StateChanged -= Window_Closes;
        }
        _window = window;
        if (_window != null)
        {
            _window.PreviewMouseDown += Window_PreviewMouseDown;
            _window.PreviewMouseWheel += Window_PreviewMouseWheel;
            _window.Deactivated += Window_Closes;
            _window.LocationChanged += Window_Closes;
            _window.SizeChanged += Window_Closes;
            _window.StateChanged += Window_Closes;
        }
    }

    private void Close() => Pop.IsOpen = false;

    private void Window_Closes(object? sender, EventArgs e) => Close();

    /// <summary>
    /// True when the element is the box or the list. Clicks in the list (its own popup window)
    /// are routed on through the window too, so the list must count as inside.
    /// </summary>
    internal bool IsInPicker(DependencyObject? element)
    {
        for (var d = element; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D
                 ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == Box || d == Pop.Child) return true;
        return false;
    }

    /// <summary>A click anywhere in the window outside the box and the list closes the list (the box's own clicks toggle it).</summary>
    internal void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Pop.IsOpen && !IsInPicker(e.OriginalSource as DependencyObject)) Close();
    }

    /// <summary>
    /// Scrolling the page would leave the list floating away from its box, so a wheel outside the
    /// picker closes it. Wheeling inside the list (routed on through the window too) scrolls the list.
    /// </summary>
    internal void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Pop.IsOpen && !IsInPicker(e.OriginalSource as DependencyObject)) Close();
    }

    public IPickList? List
    {
        get => (IPickList?)GetValue(ListProperty);
        set => SetValue(ListProperty, value);
    }

    public long? SelectedId
    {
        get => (long?)GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    private string DisplayFor(long? id) =>
        id is not long v ? "" : List?.FindItem(v)?.Display ?? $"{v} – {List?.MissingText ?? "(not in the list)"}";

    private void ShowSelected()
    {
        _settingText = true;
        Box.Text = DisplayFor(SelectedId);
        _settingText = false;
        _typed = false;
    }

    private void Open(string query)
    {
        var items = List?.SearchItems(query) ?? [];
        Items.ItemsSource = items;
        var current = query.Length == 0 && SelectedId is long id ? items.FirstOrDefault(e => e.Id == id) : null;
        Items.SelectedItem = current ?? items.FirstOrDefault();
        if (Items.SelectedItem != null) Items.ScrollIntoView(Items.SelectedItem);
        Pop.IsOpen = items.Count > 0;
    }

    private void Commit()
    {
        var text = Box.Text.Trim();
        if (text.Length == 0)
        {
            SelectedId = null;
        }
        else if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var typedNumber))
        {
            SelectedId = typedNumber;                         // exact number, even if not in the file
        }
        else if (Items.SelectedItem is IPickItem pick)
        {
            SelectedId = pick.Id;
        }
        Pop.IsOpen = false;
        ShowSelected();                                       // also reverts text that matched nothing
    }

    private void Box_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(Box.SelectAll);
        Open("");
    }

    private void Box_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => ClickBox(e);

    /// <summary>
    /// First click: focus + select all (which opens the list). Later clicks toggle the list,
    /// like a normal dropdown, and still place the caret.
    /// </summary>
    internal void ClickBox(RoutedEventArgs? e = null)
    {
        if (Box.IsKeyboardFocusWithin)
        {
            if (Pop.IsOpen) Close();
            else Open(_typed ? Box.Text.Trim() : "");
            return;
        }
        Box.Focus();
        if (e != null) e.Handled = true;
    }

    private void Box_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_typed) Commit();
        else Pop.IsOpen = false;
    }

    private void Box_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingText) return;
        _typed = true;
        Open(Box.Text.Trim());
    }

    private void Box_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up or Key.PageDown or Key.PageUp:
                if (!Pop.IsOpen) { Open(_typed ? Box.Text.Trim() : ""); e.Handled = true; return; }
                var step = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, _ => -10 };
                var i = Math.Clamp(Items.SelectedIndex + step, 0, Items.Items.Count - 1);
                Items.SelectedIndex = i;
                Items.ScrollIntoView(Items.SelectedItem);
                _typed = true;        // moving through the list counts as choosing
                e.Handled = true;
                break;

            case Key.Enter:
                Commit();
                Dispatcher.BeginInvoke(Box.SelectAll);
                e.Handled = true;
                break;

            case Key.Escape:
                if (Pop.IsOpen || _typed)
                {
                    Pop.IsOpen = false;
                    ShowSelected();
                    Box.SelectAll();
                    e.Handled = true;
                }
                break;
        }
    }

    private void Items_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Items, (DependencyObject)e.OriginalSource) is ListBoxItem item &&
            item.DataContext is IPickItem entry)
        {
            SelectedId = entry.Id;
            Pop.IsOpen = false;
            ShowSelected();
            Box.Focus();
            Box.SelectAll();
        }
    }
}
