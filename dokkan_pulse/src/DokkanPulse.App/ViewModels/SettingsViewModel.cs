using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;

namespace DokkanPulse.App.ViewModels;

/// <summary>
/// The Settings screen: the patches DB, game DB and codes folder, backups to keep, and the theme.
/// Saved in settings.json (paths inside the Dokkan Pulse folder relative, as before). Paths given
/// with --patch-db / --game-db are used for this run only and aren't saved; with --sandbox the
/// settings file is the sandbox folder's.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action _reloaded;
    private readonly Action _back;

    /// <param name="reloaded">Called after a change reloaded the DBs or codes (the top bar and error bar refresh).</param>
    public SettingsViewModel(AppServices services, IDialogService dialogs, Action reloaded, Action back)
    {
        _services = services;
        _dialogs = dialogs;
        _reloaded = reloaded;
        _back = back;
        BackupCountText = services.BackupCount.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>"Dokkan Pulse 1.0.0" (the version in the .exe's file properties).</summary>
    public static string VersionText { get; } = "Dokkan Pulse " + AppVersion();

    private static string AppVersion()
    {
        var assembly = typeof(SettingsViewModel).Assembly;
        var info = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion;
        return string.IsNullOrEmpty(info) ? assembly.GetName().Version?.ToString(3) ?? "" : info.Split('+')[0];
    }

    public bool IsSandbox => _services.IsSandbox;
    public string SettingsFile => _services.Store.FilePath;

    // ------------------------------------------------------------------ paths

    public string PatchDbPath => _services.PatchDbPath;
    public string GameDbPath => _services.GameDbPath;
    public string CodesFolder => _services.CodesFolder;
    public string BackupsFolder => _services.BackupsFolder;

    public string PatchDbNote => Note(_services.PatchDbFromCommandLine, PatchDbPath);
    public string GameDbNote => Note(_services.GameDbFromCommandLine, GameDbPath);
    public string CodesFolderNote => Note(false, CodesFolder);
    public string BackupsFolderNote => IsSandbox
        ? "In the sandbox folder (--sandbox)."
        : "Set in settings.json: " + _services.StoredForm(BackupsFolder);

    private string Note(bool fromCommandLine, string path) => fromCommandLine
        ? "From the command line – used for this run only, not saved."
        : "Saved in settings.json as: " + _services.StoredForm(path);

    [RelayCommand]
    private void OpenPatchDb()
    {
        var path = _dialogs.PickFile("Open patches database", "SQLite database (*.sqlite;*.db)|*.sqlite;*.db|All files|*.*", PatchDbPath);
        if (path == null) return;
        _services.UsePatchDb(path);
        Changed();
    }

    [RelayCommand]
    private void ChooseGameDb()
    {
        var path = _dialogs.PickFile("Choose the game database (opened read-only)", "SQLite database (*.db;*.sqlite)|*.db;*.sqlite|All files|*.*", GameDbPath);
        if (path == null) return;
        _services.UseGameDb(path);
        Changed();
    }

    [RelayCommand]
    private void ChooseCodesFolder()
    {
        var folder = _dialogs.PickFolder("Choose the codes folder (with the codes .txt files)", CodesFolder);
        if (folder == null) return;
        try
        {
            _services.UseCodesFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show($"Couldn't save settings.json: {ex.Message}", isError: true);
            return;
        }
        Changed();
    }

    // ------------------------------------------------------------------ 3.1.0: export file

    /// <summary>The file Export writes; blank until chosen.</summary>
    public string ExportPath => _services.ExportPath;

    public string ExportPathNote => string.IsNullOrWhiteSpace(ExportPath)
        ? "Not chosen yet – the first Export (Ctrl+E) asks where to save, or choose it here."
        : (IsSandbox ? "Saved in the sandbox's settings.json as: " : "Saved in settings.json as: ") + _services.StoredForm(ExportPath) +
          ". Export overwrites it; Export as… doesn't change it.";

    [RelayCommand]
    private void ChooseExportPath()
    {
        var start = string.IsNullOrWhiteSpace(ExportPath)
            ? Path.Combine(Path.GetDirectoryName(PatchDbPath) ?? _services.Paths.RootFolder, MainViewModel.DefaultExportName)
            : ExportPath;
        var path = _dialogs.PickSaveFile("Export file – where Export saves the SQL file", MainViewModel.SqlFilter, start, askOverwrite: false);
        if (path == null) return;
        try
        {
            _services.SetExportPath(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show($"Couldn't save settings.json: {ex.Message}", isError: true);
            return;
        }
        OnPropertyChanged(nameof(ExportPath));
        OnPropertyChanged(nameof(ExportPathNote));
        Show("Export file saved.", isError: false);
    }

    // ------------------------------------------------------------------ backups

    [ObservableProperty] public partial string BackupCountText { get; set; } = "";

    public int MaxBackupCount => AppServices.MaxBackupCount;

    [RelayCommand]
    private void SaveBackupCount()
    {
        if (!int.TryParse(BackupCountText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ||
            count < 1 || count > AppServices.MaxBackupCount)
        {
            Show($"Backups to keep must be a whole number from 1 to {AppServices.MaxBackupCount}.", isError: true);
            return;
        }
        if (count == _services.BackupCount)
        {
            Show($"Already keeping {count} backups.", isError: false);
            return;
        }
        try
        {
            _services.SetBackupCount(count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show($"Couldn't save settings.json: {ex.Message}", isError: true);
            return;
        }
        BackupCountText = count.ToString(CultureInfo.InvariantCulture);
        _reloaded();
        Show($"Keeping the newest {count} backups from the next save.", isError: false);
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        try
        {
            Directory.CreateDirectory(BackupsFolder);
            _dialogs.OpenFolder(BackupsFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Show($"Couldn't open the backups folder: {ex.Message}", isError: true);
        }
    }

    // ------------------------------------------------------------------ theme

    public bool IsThemeSystem
    {
        get => _services.Theme == DokkanPulse.Core.Themes.System;
        set { if (value) SetTheme(DokkanPulse.Core.Themes.System); }
    }

    public bool IsThemeLight
    {
        get => _services.Theme == DokkanPulse.Core.Themes.Light;
        set { if (value) SetTheme(DokkanPulse.Core.Themes.Light); }
    }

    public bool IsThemeDark
    {
        get => _services.Theme == DokkanPulse.Core.Themes.Dark;
        set { if (value) SetTheme(DokkanPulse.Core.Themes.Dark); }
    }

    private void SetTheme(string theme)
    {
        _services.SetTheme(theme);
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
    }

    // ------------------------------------------------------------------ messages / navigation

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    public IReadOnlyList<string> Problems => _services.Problems;

    [RelayCommand]
    private void Back() => _back();

    /// <summary>After a path change: refresh this screen and the top bar; problems show in the error bar.</summary>
    private void Changed()
    {
        foreach (var name in new[]
                 {
                     nameof(PatchDbPath), nameof(GameDbPath), nameof(CodesFolder), nameof(BackupsFolder),
                     nameof(PatchDbNote), nameof(GameDbNote), nameof(CodesFolderNote), nameof(BackupsFolderNote), nameof(Problems),
                 })
            OnPropertyChanged(name);
        _reloaded();
        if (_services.Problems.Count == 0) Show("Saved and reloaded.", isError: false);
        else Show("Saved, but something doesn't work – see the red bar.", isError: true);
    }

    private void Show(string message, bool isError)
    {
        MessageIsError = isError;
        Message = message;
    }
}
