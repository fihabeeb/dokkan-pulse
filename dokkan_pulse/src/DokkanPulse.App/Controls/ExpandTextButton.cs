using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using DokkanPulse.App.Views;

namespace DokkanPulse.App.Controls;

/// <summary>
/// 2.0.2: the ⤢ button next to a long text field. Opens the shared full-screen editor
/// (<see cref="TextEditorWindow"/>) with the field's text; OK puts the edited text back in the field (and so
/// in the view model, marking it unsaved as typing would), Cancel / Esc changes nothing. Nothing is written
/// to the DB here: the tab's usual Save does that.
/// </summary>
public sealed class ExpandTextButton : Button
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(TextBox), typeof(ExpandTextButton));

    public static readonly DependencyProperty EditorTitleProperty = DependencyProperty.Register(
        nameof(EditorTitle), typeof(string), typeof(ExpandTextButton), new PropertyMetadata("Edit text"));

    /// <summary>The formatting tools the editor shows (3.0.1: <see cref="TextFormatting.Passive"/> for the passive's description).</summary>
    public static readonly DependencyProperty FormattingProperty = DependencyProperty.Register(
        nameof(Formatting), typeof(TextFormatting), typeof(ExpandTextButton), new PropertyMetadata(TextFormatting.None));

    public TextFormatting Formatting
    {
        get => (TextFormatting)GetValue(FormattingProperty);
        set => SetValue(FormattingProperty, value);
    }

    public ExpandTextButton()
    {
        Content = "⤢";
        ToolTip = "Open in a large editor";
        MinWidth = 0;
        Padding = new Thickness(6, 0, 6, 0);
        Focusable = false;
        AutomationProperties.SetName(this, "Open in a large editor");
    }

    /// <summary>The text field the editor works on.</summary>
    public TextBox? Target
    {
        get => (TextBox?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>The editor's title, e.g. "In-game description (itemized_description)".</summary>
    public string EditorTitle
    {
        get => (string)GetValue(EditorTitleProperty);
        set => SetValue(EditorTitleProperty, value);
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (Target is not { } box) return;
        if (TextEditorWindow.Edit(Window.GetWindow(this), EditorTitle, box.Text, Formatting) is { } edited) Apply(box, edited);
    }

    /// <summary>Puts the edited text in the field and pushes it to the bound view model property straight away.</summary>
    public static void Apply(TextBox box, string text)
    {
        if (box.Text == text) return;
        box.SetCurrentValue(TextBox.TextProperty, text);
        BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();
    }
}
