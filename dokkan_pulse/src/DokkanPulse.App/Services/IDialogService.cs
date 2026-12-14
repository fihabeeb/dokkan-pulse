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

    /// <summary>Picks a folder; null when cancelled.</summary>
    string? PickFolder(string title, string? startFolder);

    /// <summary>Opens a folder in Explorer.</summary>
    void OpenFolder(string folder);

    /// <summary>Shows the condition builder; true when its conditions should be used.</summary>
    bool ShowConditionBuilder(ConditionBuilderViewModel builder);

    /// <summary>Asks for a line of text (e.g. a template name); null when cancelled.</summary>
    string? AskText(string title, string prompt, string initial);

    /// <summary>Shows the templates list (load / rename / delete); true when a template should be loaded.</summary>
    bool ShowTemplates(TemplatesViewModel templates);

    /// <summary>3.1.0: a Save dialog starting at <paramref name="startPath"/> (its folder and name); null when cancelled.</summary>
    string? PickSaveFile(string title, string filter, string? startPath, bool askOverwrite);

    /// <summary>3.1.0: Save / Don't save / Cancel about unsaved changes.</summary>
    SaveChoice AskSaveChanges(string message);

    /// <summary>3.1.0: the summary after an export.</summary>
    void ShowExportSummary(ExportSummaryViewModel summary);

    /// <summary>Opens Explorer on the file's folder with the file selected.</summary>
    void ShowInFolder(string file);

    /// <summary>Puts text on the clipboard; false if the clipboard was busy.</summary>
    bool CopyText(string text);
}

/// <summary>The answer to <see cref="IDialogService.AskSaveChanges"/>.</summary>
public enum SaveChoice { Save, DontSave, Cancel }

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

    public string? PickFolder(string title, string? startFolder)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (!string.IsNullOrEmpty(startFolder) && System.IO.Directory.Exists(startFolder)) dialog.InitialDirectory = startFolder;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public void OpenFolder(string folder) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    public string? AskText(string title, string prompt, string initial)
    {
        var window = new TextPromptWindow(title, prompt, initial) { Owner = ActiveWindow() };
        return window.ShowDialog() == true ? window.Answer : null;
    }

    public bool ShowTemplates(TemplatesViewModel templates)
    {
        var window = new TemplatesWindow { DataContext = templates, Owner = Application.Current?.MainWindow };
        void Close(bool load) => window.DialogResult = load;
        templates.CloseRequested += Close;
        try { return window.ShowDialog() == true; }
        finally { templates.CloseRequested -= Close; }
    }

    public string? PickSaveFile(string title, string filter, string? startPath, bool askOverwrite)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, OverwritePrompt = askOverwrite, AddExtension = true, DefaultExt = ".sql" };
        if (!string.IsNullOrEmpty(startPath))
        {
            var dir = System.IO.Path.GetDirectoryName(startPath);
            if (dir != null && System.IO.Directory.Exists(dir)) dialog.InitialDirectory = dir;
            dialog.FileName = System.IO.Path.GetFileName(startPath);
        }
        return dialog.ShowDialog(ActiveWindow()) == true ? dialog.FileName : null;
    }

    public SaveChoice AskSaveChanges(string message)
    {
        var window = new SaveChangesWindow(message) { Owner = ActiveWindow() };
        window.ShowDialog();
        return window.Choice;
    }

    public void ShowExportSummary(ExportSummaryViewModel summary)
    {
        var window = new ExportSummaryWindow { DataContext = summary, Owner = ActiveWindow() };
        window.ShowDialog();
    }

    public void ShowInFolder(string file) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });

    public bool CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;       // another program has the clipboard open
        }
    }

    /// <summary>The window in front (e.g. the templates list when renaming from it), else the main window.</summary>
    private static Window? ActiveWindow() =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public bool ShowConditionBuilder(ConditionBuilderViewModel builder)
    {
        var window = new ConditionBuilderWindow { DataContext = builder, Owner = Application.Current?.MainWindow };
        void Close(bool use) => window.DialogResult = use;
        builder.CloseRequested += Close;
        try { return window.ShowDialog() == true; }
        finally { builder.CloseRequested -= Close; }
    }
}
