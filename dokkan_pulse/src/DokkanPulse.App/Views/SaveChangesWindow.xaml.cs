using System.Windows;
using DokkanPulse.App.Services;

namespace DokkanPulse.App.Views;

/// <summary>Save / Don't save / Cancel about unsaved changes (Esc or closing = Cancel).</summary>
public partial class SaveChangesWindow : Window
{
    public SaveChangesWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        Loaded += (_, _) => SaveButton.Focus();
    }

    public SaveChoice Choice { get; private set; } = SaveChoice.Cancel;

    private void Save_Click(object sender, RoutedEventArgs e) => Close(SaveChoice.Save);

    private void DontSave_Click(object sender, RoutedEventArgs e) => Close(SaveChoice.DontSave);

    private void Close(SaveChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
