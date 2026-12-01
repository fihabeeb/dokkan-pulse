using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;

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

    partial void OnCurrentPageChanged(object? oldValue, object? newValue)
    {
        if (oldValue is ModEditorViewModel oldEditor) oldEditor.PropertyChanged -= Editor_PropertyChanged;
        if (newValue is ModEditorViewModel newEditor) newEditor.PropertyChanged += Editor_PropertyChanged;
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void Editor_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModEditorViewModel.WindowName)) OnPropertyChanged(nameof(WindowTitle));
    }

    // ------------------------------------------------------------------ settings: theme

    /// <summary>"system" (follow Windows), "light" or "dark".</summary>
    public string Theme => Services.Theme;
    public bool IsThemeSystem => Theme == DokkanPulse.Core.Themes.System;
    public bool IsThemeLight => Theme == DokkanPulse.Core.Themes.Light;
    public bool IsThemeDark => Theme == DokkanPulse.Core.Themes.Dark;

    /// <summary>Saves the choice in settings.json; the app recolours straight away.</summary>
    [RelayCommand]
    private void SetTheme(string theme)
    {
        Services.SetTheme(theme);
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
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

    public void ShowModsList() => CurrentPage = new ModsListViewModel(Services, _dialogs, OpenMod);

    public void OpenMod(long modId)
    {
        if (Services.Db == null) return;
        try
        {
            CurrentPage = new ModEditorViewModel(Services, _dialogs, modId, ShowModsList);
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
        ShowModsList();
    }
}
