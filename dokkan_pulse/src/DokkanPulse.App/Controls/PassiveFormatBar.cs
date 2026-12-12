using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DokkanPulse.Core;

namespace DokkanPulse.App.Controls;

/// <summary>Which formatting tools a long text gets (3.0.1: only the passive's in-game description has them).</summary>
public enum TextFormatting
{
    None,
    Passive,
}

/// <summary>
/// 3.0.1: the passive text tools for a text box: <b>★ Line</b> (Ctrl+Shift+8) wraps / unwraps the caret's line in
/// <c>*</c>, <b>Auto format</b> (Ctrl+Shift+F) applies <see cref="PassiveTextFormat.AutoFormat"/> to the whole text, with a
/// short toast. Edits go through the box's selection, so Ctrl+Z undoes them like typing, and the binding sees them as
/// typing (nothing is saved until the usual Save). Used in the full-screen editor and next to the Passive tab's field.
/// </summary>
public sealed class PassiveFormatBar : StackPanel
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(TextBox), typeof(PassiveFormatBar), new PropertyMetadata(null, (d, e) => ((PassiveFormatBar)d).Retarget(e)));

    public static readonly KeyGesture StarGesture = new(Key.D8, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+8");
    public static readonly KeyGesture AutoFormatGesture = new(Key.F, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+F");

    private readonly StatusToast _toast = new() { Margin = new Thickness(8, 0, 0, 0) };

    public PassiveFormatBar()
    {
        Orientation = Orientation.Horizontal;
        StarButton = MakeButton("★ Line", $"Wrap the line the cursor is on in * (again: remove them) ({StarGesture.DisplayString})", (_, _) => ToggleStar());
        AutoFormatButton = MakeButton("Auto format",
            $"!1 → {PassiveTextFormat.Once}, perm → {PassiveTextFormat.Forever}, after every % → {PassiveTextFormat.UpG} ({AutoFormatGesture.DisplayString})",
            (_, _) => AutoFormat());
        AutoFormatButton.Margin = new Thickness(6, 0, 0, 0);
        Children.Add(StarButton);
        Children.Add(AutoFormatButton);
        Children.Add(_toast);
    }

    public Button StarButton { get; }
    public Button AutoFormatButton { get; }

    /// <summary>The toast's text ("2 once, 1 forever, 5 up_g", "Nothing to format", …).</summary>
    public string Message => _toast.Message;

    /// <summary>The text box the tools work on (its shortcuts are added to it).</summary>
    public TextBox? Target
    {
        get => (TextBox?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    private static Button MakeButton(string content, string tip, RoutedEventHandler click)
    {
        // Not focusable: clicking keeps the caret (and the focus) in the text.
        var b = new Button { Content = content, ToolTip = tip, Focusable = false, Padding = new Thickness(8, 0, 8, 0), MinWidth = 0 };
        AutomationProperties.SetName(b, content);
        ToolTipService.SetShowOnDisabled(b, true);
        b.Click += click;
        return b;
    }

    private void Retarget(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is TextBox old) old.PreviewKeyDown -= OnKey;
        if (e.NewValue is TextBox box) box.PreviewKeyDown += OnKey;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return;
        if (key is Key.D8 or Key.NumPad8) { ToggleStar(); e.Handled = true; }
        else if (key == Key.F) { AutoFormat(); e.Handled = true; }
    }

    /// <summary>★ Line on the caret's line.</summary>
    public void ToggleStar()
    {
        if (Target is not { IsReadOnly: false } box) return;
        var text = box.Text;
        var (start, end) = PassiveTextFormat.LineAt(text, box.CaretIndex);
        var (formatted, caret) = PassiveTextFormat.ToggleStarLine(text, box.CaretIndex);
        if (formatted == text) return;
        // Only the line changes: replace just it (the text after it is the same).
        var newEnd = end + (formatted.Length - text.Length);
        Replace(box, start, end - start, formatted[start..newEnd], caret);
    }

    /// <summary>Auto format on the whole text, with a toast saying what changed.</summary>
    public void AutoFormat()
    {
        if (Target is not { IsReadOnly: false } box) return;
        var result = PassiveTextFormat.AutoFormat(box.Text);
        if (result.Changed)
        {
            var text = box.Text;
            // Replace only the part that differs (keeps the rest, and the undo step small).
            var prefix = 0;
            while (prefix < text.Length && prefix < result.Text.Length && text[prefix] == result.Text[prefix]) prefix++;
            var suffix = 0;
            while (suffix < text.Length - prefix && suffix < result.Text.Length - prefix &&
                   text[^(suffix + 1)] == result.Text[^(suffix + 1)]) suffix++;
            var caret = box.CaretIndex <= prefix ? box.CaretIndex : Math.Max(prefix, box.CaretIndex + result.Text.Length - text.Length);
            Replace(box, prefix, text.Length - prefix - suffix, result.Text[prefix..^suffix], Math.Clamp(caret, 0, result.Text.Length));
        }
        _toast.Message = "";
        _toast.Message = result.Summary;
    }

    /// <summary>One undoable edit: the range is replaced through the selection, then the caret is put back.</summary>
    private static void Replace(TextBox box, int start, int length, string text, int caret)
    {
        box.BeginChange();
        try
        {
            box.Select(start, length);
            box.SelectedText = text;
        }
        finally { box.EndChange(); }
        box.Select(Math.Clamp(caret, 0, box.Text.Length), 0);
        // As typing would: a binding that waits for focus loss sees the change now.
        BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();
    }
}
