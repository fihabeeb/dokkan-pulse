using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using DokkanPulse.App.Controls;

namespace DokkanPulse.App.Views;

/// <summary>
/// 2.0.2: a large, maximised editor for a long text (passive / SA / leader / active descriptions), opened with
/// the ⤢ button next to the field. The text goes in and comes back exactly as it is (line breaks untouched,
/// word wrap only for display). OK (Ctrl+Enter) gives the text back; Cancel / Esc discards it.
/// </summary>
public partial class TextEditorWindow : Window
{
    public TextEditorWindow(string title, string text, TextFormatting formatting = TextFormatting.None)
    {
        InitializeComponent();
        Formatting = formatting;
        FormatBar.Target = Editor;
        if (formatting == TextFormatting.Passive)
        {
            FormatBar.Visibility = Visibility.Visible;
            Hint.Text += $" {PassiveFormatBar.StarGesture.DisplayString} = ★ Line · {PassiveFormatBar.AutoFormatGesture.DisplayString} = Auto format · Ctrl+Z = undo.";
        }
        // The app's icon (set here: the pack URI only resolves inside the running app, not in tests).
        if (Application.Current != null) Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/DokkanPulse.ico"));
        Title = title;
        Heading.Text = title;
        Editor.Text = text;
        Loaded += (_, _) =>
        {
            Editor.Focus();
            Editor.CaretIndex = Editor.Text.Length;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Accept();
                e.Handled = true;
            }
        };
    }

    /// <summary>The formatting tools shown (3.0.1).</summary>
    public TextFormatting Formatting { get; }

    /// <summary>The text as edited now.</summary>
    public string Text
    {
        get => Editor.Text;
        set => Editor.Text = value;
    }

    /// <summary>The text to put back in the field after OK; null after Cancel / Esc or closing the window.</summary>
    public string? Result { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e) => Accept();

    /// <summary>OK: keeps the text and closes.</summary>
    public void Accept()
    {
        Result = Editor.Text;
        if (IsModal()) DialogResult = true;
        else Close();
    }

    /// <summary>Cancel: drops the text and closes.</summary>
    public void Cancel()
    {
        Result = null;
        if (IsModal()) DialogResult = false;
        else Close();
    }

    private bool _modal;

    private bool IsModal() => _modal;

    /// <summary>Opens the editor over <paramref name="owner"/>; the edited text after OK, null after Cancel.</summary>
    public static string? Edit(Window? owner, string title, string text, TextFormatting formatting = TextFormatting.None)
    {
        var window = new TextEditorWindow(title, text, formatting);
        if (owner is { IsVisible: true }) window.Owner = owner;
        window._modal = true;
        return window.ShowDialog() == true ? window.Result : null;
    }
}
