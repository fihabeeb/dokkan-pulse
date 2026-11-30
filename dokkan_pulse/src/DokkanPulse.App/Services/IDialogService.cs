using System.Windows;
using DokkanPulse.App.ViewModels;
using DokkanPulse.App.Views;
using Microsoft.Win32;

namespace DokkanPulse.App.Services;

/// <summary>Message boxes and file pickers, behind an interface so view models can be tested.</summary>
public interface IDialogService
{
    bool Confirm(string message, string title);
    void Error(string message);
    string? PickFile(string title, string filter, string? startPath);

    /// <summary>Shows the condition builder; true when its conditions should be used.</summary>
    bool ShowConditionBuilder(ConditionBuilderViewModel builder);
}

public sealed class WpfDialogService : IDialogService
{
    public bool Confirm(string message, string title) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
        == MessageBoxResult.Yes;

    public void Error(string message) =>
        MessageBox.Show(message, "Dokkan Pulse", MessageBoxButton.OK, MessageBoxImage.Warning);

    public string? PickFile(string title, string filter, string? startPath)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        if (!string.IsNullOrEmpty(startPath))
        {
            var dir = System.IO.Path.GetDirectoryName(startPath);
            if (dir != null && System.IO.Directory.Exists(dir)) dialog.InitialDirectory = dir;
        }
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool ShowConditionBuilder(ConditionBuilderViewModel builder)
    {
        var window = new ConditionBuilderWindow { DataContext = builder, Owner = Application.Current?.MainWindow };
        void Close(bool use) => window.DialogResult = use;
        builder.CloseRequested += Close;
        try { return window.ShowDialog() == true; }
        finally { builder.CloseRequested -= Close; }
    }
}
