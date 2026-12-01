using System.Windows;

namespace DokkanPulse.App.Views;

/// <summary>Asks for one line of text (e.g. a template name). Enter = OK, Esc = Cancel.</summary>
public partial class TextPromptWindow : Window
{
    public TextPromptWindow(string title, string prompt, string initial)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        AnswerBox.Text = initial;
        Loaded += (_, _) =>
        {
            AnswerBox.Focus();
            AnswerBox.SelectAll();
        };
    }

    public string Answer => AnswerBox.Text;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
