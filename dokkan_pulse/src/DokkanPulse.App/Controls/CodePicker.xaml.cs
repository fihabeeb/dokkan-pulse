using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.App.Controls;

/// <summary>
/// Searchable dropdown for a code list: shows "78 – Guard Against All Attacks".
/// Click or tab in to see the whole list; type a number or words to filter
/// ("guard" finds 78); ↑/↓ to move, Enter/Tab to pick, Esc to cancel.
/// Typing a number that isn't in the list and pressing Enter uses it anyway
/// (for codes not yet in the codes file). Obsolete codes are greyed out.
/// </summary>
public partial class CodePicker : UserControl
{
    public static readonly DependencyProperty ListProperty = DependencyProperty.Register(
        nameof(List), typeof(CodeList), typeof(CodePicker), new PropertyMetadata(null, (d, _) => ((CodePicker)d).ShowSelected()));

    public static readonly DependencyProperty SelectedIdProperty = DependencyProperty.Register(
        nameof(SelectedId), typeof(long?), typeof(CodePicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CodePicker)d).ShowSelected()));

    private bool _settingText;
    private bool _typed;

    public CodePicker()
    {
        InitializeComponent();
        Pop.Closed += (_, _) => { if (!Box.IsKeyboardFocusWithin) _typed = false; };
    }

    public CodeList? List
    {
        get => (CodeList?)GetValue(ListProperty);
        set => SetValue(ListProperty, value);
    }

    public long? SelectedId
    {
        get => (long?)GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    private string DisplayFor(long? id) =>
        id is not long v ? "" : List?.Find(v)?.Display ?? $"{v} – (not in the codes file)";

    private void ShowSelected()
    {
        _settingText = true;
        Box.Text = DisplayFor(SelectedId);
        _settingText = false;
        _typed = false;
    }

    private void Open(string query)
    {
        var items = List?.Search(query) ?? [];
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
        else if (Items.SelectedItem is CodeEntry pick)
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

    private void Box_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Box.IsKeyboardFocusWithin)
        {
            if (!Pop.IsOpen) Open(_typed ? Box.Text : "");
            return;
        }
        Box.Focus();          // first click: focus + select all instead of placing the caret
        e.Handled = true;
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
            item.DataContext is CodeEntry entry)
        {
            SelectedId = entry.Id;
            Pop.IsOpen = false;
            ShowSelected();
            Box.Focus();
            Box.SelectAll();
        }
    }
}
