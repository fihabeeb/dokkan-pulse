using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.IO;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Data;
using DokkanPulse.Core.Export;

namespace DokkanPulse.App.ViewModels;

/// <summary>The window: top bar (which DBs are open), problem banner, and the current page.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;

    public MainViewModel(AppServices services, IDialogService dialogs)
    {
        Services = services;
        _dialogs = dialogs;
        ShowModsList();
    }

    public AppServices Services { get; }

    [ObservableProperty]
    public partial object? CurrentPage { get; set; }

    /// <summary>"Dokkan Pulse" on the mods list, "Dokkan Pulse – name (mod ID)" in the mod editor.</summary>
    public string WindowTitle => CurrentPage is ModEditorViewModel editor ? $"Dokkan Pulse – {editor.WindowName}" : "Dokkan Pulse";

    partial void OnCurrentPageChanging(object? oldValue, object? newValue)
    {
        // Opening Settings from a mod or the mods list: remember it to come back to.
        if (newValue is SettingsViewModel && oldValue is not (SettingsViewModel or CodesViewModel)) _returnTo = oldValue;
    }

    partial void OnCurrentPageChanged(object? oldValue, object? newValue)
    {
        OnPropertyChanged(nameof(IsOnSettings));
        OnPropertyChanged(nameof(IsOnCodes));
        if (oldValue is ModEditorViewModel oldEditor) oldEditor.PropertyChanged -= Editor_PropertyChanged;
        if (newValue is ModEditorViewModel newEditor) newEditor.PropertyChanged += Editor_PropertyChanged;
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void Editor_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModEditorViewModel.WindowName)) OnPropertyChanged(nameof(WindowTitle));
    }

    // ------------------------------------------------------------------ Settings and Codes screens

    /// <summary>The page to go back to from Settings / Codes (kept as it was, e.g. a mod with unsaved edits).</summary>
    private object? _returnTo;

    public bool IsOnSettings => CurrentPage is SettingsViewModel;
    public bool IsOnCodes => CurrentPage is CodesViewModel;

    [RelayCommand]
    private void ShowSettings()
    {
        if (CurrentPage is SettingsViewModel) return;
        if (CurrentPage is not CodesViewModel codes || LeaveCodes(codes))
            CurrentPage = new SettingsViewModel(Services, _dialogs, Reloaded, GoBack);
    }

    [RelayCommand]
    private void ShowCodes()
    {
        if (CurrentPage is CodesViewModel) return;
        if (CurrentPage is not SettingsViewModel) _returnTo = CurrentPage;
        CurrentPage = new CodesViewModel(Services, _dialogs, GoBack);
    }

    /// <summary>Leaving the Codes screen: asks about unsaved changes; true = go ahead.</summary>
    private bool LeaveCodes(CodesViewModel codes)
    {
        if (codes.HasUnsavedChanges && !_dialogs.Confirm("This code has unsaved changes. Discard them?", "Unsaved changes")) return false;
        if (codes.CodesChanged && _returnTo is ModEditorViewModel editor) editor.RefreshCodes();
        return true;
    }

    /// <summary>Back from Settings / Codes to the page before (the mods list if there wasn't one, or after a reload).</summary>
    private void GoBack()
    {
        if (CurrentPage is CodesViewModel { CodesChanged: true } && _returnTo is ModEditorViewModel editor) editor.RefreshCodes();
        var page = _returnTo;
        _returnTo = null;
        if (page != null) CurrentPage = page;
        else ShowModsList();
    }

    /// <summary>
    /// After Settings reloaded the DBs or codes: refresh the top bar and error bar. The page we came from
    /// used the old DB / codes, so going back shows the mods list.
    /// </summary>
    private void Reloaded()
    {
        RefreshStatus();
        _returnTo = null;
    }

    // ------------------------------------------------------------------ 3.1.0: Export

    public const string SqlFilter = "SQL file (*.sql)|*.sql|All files|*.*";
    public const string DefaultExportName = "patch.sql";

    /// <summary>
    /// Export (Ctrl+E): the patches DB to the Settings' <i>Export file</i>. Not chosen yet → a Save dialog, and the
    /// choice is saved in settings (the sandbox's own with --sandbox).
    /// </summary>
    [RelayCommand]
    private void Export()
    {
        if (!ReadyToExport()) return;
        var path = Services.ExportPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = _dialogs.PickSaveFile("Export – where to save the SQL file (remembered for the next Export)", SqlFilter,
                Path.Combine(Path.GetDirectoryName(Services.PatchDbPath) ?? Services.Paths.RootFolder, DefaultExportName), askOverwrite: true);
            if (path == null) return;
            try
            {
                Services.SetExportPath(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _dialogs.Error($"Couldn't save the export file in settings.json ({ex.Message}). Exporting anyway; the next Export will ask again.");
            }
        }
        RunExport(path);
    }

    /// <summary>Export as…: a Save dialog every time, starting at the last one; doesn't change the Export file.</summary>
    [RelayCommand]
    private void ExportAs()
    {
        if (!ReadyToExport()) return;
        var start = !string.IsNullOrWhiteSpace(Services.ExportAsPath) ? Services.ExportAsPath
            : !string.IsNullOrWhiteSpace(Services.ExportPath) ? Services.ExportPath
            : Path.Combine(Path.GetDirectoryName(Services.PatchDbPath) ?? Services.Paths.RootFolder, DefaultExportName);
        var path = _dialogs.PickSaveFile("Export as", SqlFilter, start, askOverwrite: true);
        if (path == null) return;
        Services.SetExportAsPath(path);
        RunExport(path);
    }

    /// <summary>The patches DB is open, and unsaved changes are saved or left (Save / Don't save / Cancel).</summary>
    private bool ReadyToExport()
    {
        if (Services.Db == null)
        {
            _dialogs.Error("The patches DB isn't open (see the red bar). Open it with Open… or in Settings, then export.");
            return false;
        }
        // The mod on screen, or the one Settings / Codes will go back to.
        var editor = CurrentPage as ModEditorViewModel ?? _returnTo as ModEditorViewModel;
        if (editor == null) return true;
        var tabs = editor.UnsavedTabs();
        if (tabs.Count == 0) return true;

        var what = editor.IsForm ? "form" : "mod";
        var choice = _dialogs.AskSaveChanges(
            $"The {what} {editor.WindowName} has unsaved changes ({string.Join(", ", tabs)}).\n\n" +
            "The export reads the patches DB, so changes that aren't saved won't be in the file.");
        switch (choice)
        {
            case SaveChoice.Cancel:
                return false;
            case SaveChoice.DontSave:
                return true;
            default:
                if (editor.SaveAllChanges()) return true;
                _dialogs.Error($"Not exported: some changes couldn't be saved ({string.Join(", ", editor.UnsavedTabs())}). " +
                               "The tab says what to fix; fix it and export again, or choose Don't save.");
                if (CurrentPage != editor && (CurrentPage is not CodesViewModel codes || LeaveCodes(codes))) GoBack();
                return false;
        }
    }

    /// <summary>Exports, then shows the summary; any problem is a message saying what to do (nothing half-written).</summary>
    private void RunExport(string path)
    {
        ExportSummary summary;
        try
        {
            summary = SqlExporter.Export(Services.PatchDbPath, path);
        }
        catch (ExportException ex)
        {
            _dialogs.Error(ex.Message);
            return;
        }
        catch (DatabaseLockedException ex)
        {
            _dialogs.Error($"{ex.Message} Nothing was exported.");
            return;
        }
        catch (Exception ex) when (ex is PatchDbException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            _dialogs.Error($"Couldn't export: {ex.Message} Nothing was written; check the patches DB opens (Settings) and try again.");
            return;
        }
        _dialogs.ShowExportSummary(new ExportSummaryViewModel(summary, _dialogs));
    }

    public string PatchDbPath => Services.PatchDbPath;
    public string GameDbPath => Services.GameDbPath;
    public string PatchDbFileName => System.IO.Path.GetFileName(PatchDbPath);
    public string GameDbFileName => System.IO.Path.GetFileName(GameDbPath);
    /// <summary>Status dots: true = opened fine.</summary>
    public bool PatchDbOk => Services.Db != null;
    public bool GameDbOk => Services.Game != null;
    /// <summary>The status in words, for the chips' tooltips (the dot alone is colour only).</summary>
    public string PatchDbStatus => PatchDbOk ? "Opened" : "Problem – see the red bar";
    public string GameDbStatus => GameDbOk ? "Opened (read-only)" : "Problem – see the red bar";
    public string SandboxNote => Services.IsSandbox ? "SANDBOX – settings, mods.json and backups are kept in the sandbox folder" : "";
    public IReadOnlyList<string> Problems => Services.Problems;
    public bool HasProblems => Services.Problems.Count > 0;

    public void ShowModsList()
    {
        _returnTo = null;
        CurrentPage = new ModsListViewModel(Services, _dialogs, OpenMod, OpenNewMod);
    }

    /// <summary>
    /// Opens a mod (or one of its forms) on a tab: a mod just created (Card after a copy or from scratch), the
    /// editor's form switcher, or a form just added.
    /// </summary>
    public void OpenNewMod(NewModResult result)
    {
        OpenMod(result.ModId);
        if (CurrentPage is ModEditorViewModel editor && editor.ModId == result.ModId) editor.ShowNewMod(result);
    }

    public void OpenMod(long modId)
    {
        if (Services.Db == null) return;
        try
        {
            CurrentPage = new ModEditorViewModel(Services, _dialogs, modId, ShowModsList, OpenNewMod);
        }
        catch (Core.Data.PatchDbException ex)
        {
            _dialogs.Error(ex.Message);
        }
    }

    [RelayCommand]
    private void ChoosePatchDb()
    {
        var path = _dialogs.PickFile("Open patches database", "SQLite database (*.sqlite;*.db)|*.sqlite;*.db|All files|*.*", PatchDbPath);
        if (path == null) return;
        Services.UsePatchDb(path);
        Refresh();
    }

    [RelayCommand]
    private void ChooseGameDb()
    {
        var path = _dialogs.PickFile("Choose the game database (opened read-only)", "SQLite database (*.db;*.sqlite)|*.db;*.sqlite|All files|*.*", GameDbPath);
        if (path == null) return;
        Services.UseGameDb(path);
        Refresh();
    }

    private void Refresh()
    {
        RefreshStatus();
        ShowModsList();
    }

    /// <summary>The top bar chips and the error bar.</summary>
    private void RefreshStatus()
    {
        OnPropertyChanged(nameof(PatchDbPath));
        OnPropertyChanged(nameof(GameDbPath));
        OnPropertyChanged(nameof(PatchDbFileName));
        OnPropertyChanged(nameof(GameDbFileName));
        OnPropertyChanged(nameof(PatchDbOk));
        OnPropertyChanged(nameof(GameDbOk));
        OnPropertyChanged(nameof(PatchDbStatus));
        OnPropertyChanged(nameof(GameDbStatus));
        OnPropertyChanged(nameof(Problems));
        OnPropertyChanged(nameof(HasProblems));
    }
}
