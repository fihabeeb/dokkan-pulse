using System.IO;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.Services;

/// <summary>
/// Command-line options.
///   --patch-db "path"   open this patches DB instead of the one in settings (not remembered)
///   --game-db "path"    same for the game DB
///   --sandbox "folder"  keep settings.json, mods.json and backups in this folder instead of
///                       Dokkan Pulse\app_data and \backups (for trying the app on a copy)
/// </summary>
public sealed record StartupOptions(string? PatchDb = null, string? GameDb = null, string? Sandbox = null)
{
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        string? Value(string name)
        {
            for (var i = 0; i < args.Count - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
        return new StartupOptions(Value("--patch-db"), Value("--game-db"), Value("--sandbox"));
    }
}

/// <summary>Everything the screens need: settings, code lists, the game DB and the patches DB.</summary>
public sealed class AppServices : DokkanPulse.App.Controls.ITableHeightStore
{
    private StartupOptions _options;
    private readonly List<string> _problems = [];

    public AppServices(StartupOptions options, AppPaths? paths = null, GameReference? preloadedGame = null)
    {
        _options = options;
        Paths = paths ?? AppPaths.Discover();
        Store = new SettingsStore(Paths, options.Sandbox == null ? null : Path.Combine(options.Sandbox, "settings.json"));
        Settings = Store.LoadOrCreate();
        Game = preloadedGame;
        Reload(reloadGame: preloadedGame == null);
    }

    public AppPaths Paths { get; }
    public SettingsStore Store { get; }
    public AppSettings Settings { get; }

    public CodeLibrary Codes { get; private set; } = null!;
    public GameReference? Game { get; private set; }
    public PatchDb? Db { get; private set; }

    /// <summary>Things that stop parts of the app working (missing files etc.), for the banner.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>A one-off message for the mods list (e.g. the 2.0.1 effect-ID fix); <see cref="TakeNotice"/> clears it.</summary>
    public string? Notice { get; private set; }

    public string? TakeNotice()
    {
        var n = Notice;
        Notice = null;
        return n;
    }

    public bool IsSandbox => _options.Sandbox != null;
    public string PatchDbPath => _options.PatchDb ?? Settings.PatchDbPath;
    public string GameDbPath => _options.GameDb ?? Settings.GameDbPath;
    public string ModsFile => IsSandbox ? Path.Combine(_options.Sandbox!, "mods.json") : Paths.ModsFile;
    public string BackupsFolder => IsSandbox ? Path.Combine(_options.Sandbox!, "backups") : Settings.BackupsFolder;

    /// <summary>Saved passive templates: app_data	emplates.json, or the sandbox folder's.</summary>
    public string TemplatesFile => IsSandbox ? Path.Combine(_options.Sandbox!, "templates.json") : Paths.TemplatesFile;
    public DokkanPulse.Core.Templates.TemplateStore Templates => new(TemplatesFile);

    /// <summary>Opens another patches DB and remembers it (unless it was given on the command line).</summary>
    public void UsePatchDb(string path)
    {
        if (_options.PatchDb != null) _options = _options with { PatchDb = path };
        else { Settings.PatchDbPath = path; Store.Save(Settings); }
        Reload(reloadGame: false);
    }

    public void UseGameDb(string path)
    {
        if (_options.GameDb != null) _options = _options with { GameDb = path };
        else { Settings.GameDbPath = path; Store.Save(Settings); }
        Reload(reloadGame: true);
    }

    /// <summary>True when the path came from --patch-db / --game-db (used for this run only, not saved).</summary>
    public bool PatchDbFromCommandLine => _options.PatchDb != null;
    public bool GameDbFromCommandLine => _options.GameDb != null;

    public string CodesFolder => Settings.CodesFolder;

    /// <summary>3.1.0: the file Export writes; blank = not chosen yet. With --sandbox it's the sandbox's settings.</summary>
    public string ExportPath => Settings.ExportPath;

    /// <summary>3.1.0: the last file chosen with Export as… (blank = never).</summary>
    public string ExportAsPath => Settings.ExportAsPath;

    /// <summary>Saves the Export file in settings.json (throws if settings.json can't be written).</summary>
    public void SetExportPath(string path)
    {
        Settings.ExportPath = Path.GetFullPath(path);
        Store.Save(Settings);
    }

    /// <summary>Remembers the last Export as… file (best effort: a settings.json problem doesn't stop the export).</summary>
    public void SetExportAsPath(string path)
    {
        Settings.ExportAsPath = Path.GetFullPath(path);
        TrySaveSettings();
    }
    public int BackupCount => Settings.BackupCount;

    /// <summary>Uses another codes folder, remembers it, and reloads everything that uses the codes.</summary>
    public void UseCodesFolder(string folder)
    {
        Settings.CodesFolder = Path.GetFullPath(folder);
        Store.Save(Settings);
        Reload(reloadGame: true);
    }

    /// <summary>How many automatic backups to keep (1–1000); the next save already uses it.</summary>
    public void SetBackupCount(int count)
    {
        if (count is < 1 or > MaxBackupCount)
            throw new ArgumentOutOfRangeException(nameof(count), $"Backups to keep must be 1–{MaxBackupCount}.");
        if (count == Settings.BackupCount) return;
        Settings.BackupCount = count;
        Store.Save(Settings);
        Reload(reloadGame: false);
    }

    public const int MaxBackupCount = 1000;

    /// <summary>How a path is written in settings.json: relative inside the Dokkan Pulse folder, else absolute.</summary>
    public string StoredForm(string path) => Store.ToStored(path);

    /// <summary>"system", "light" or "dark", from settings.json.</summary>
    public string Theme => DokkanPulse.Core.Themes.Normalize(Settings.Theme);

    /// <summary>Raised after the theme changes, so the app can recolour straight away.</summary>
    public event Action<string>? ThemeChanged;

    /// <summary>Remembers the theme in settings.json and tells the app to apply it.</summary>
    public void SetTheme(string theme)
    {
        theme = DokkanPulse.Core.Themes.Normalize(theme);
        if (theme == Theme) return;
        Settings.Theme = theme;
        TrySaveSettings();
        ThemeChanged?.Invoke(theme);
    }

    /// <summary>Remembers the main window's size and position for the next run.</summary>
    public void SaveWindowPlacement(WindowPlacement placement)
    {
        if (!placement.HasSize) return;
        Settings.Window = placement;
        TrySaveSettings();
    }

    /// <summary>The saved height of a tab's table (2.0.2), or null when it was never dragged.</summary>
    public double? TableHeight(string key) =>
        Settings.TableHeights?.TryGetValue(key, out var h) == true && double.IsFinite(h) && h > 0 ? h : null;

    /// <summary>Remembers a tab's table height (dragged with the handle under the form) for the next run.</summary>
    public void SaveTableHeight(string key, double height)
    {
        if (!double.IsFinite(height) || height <= 0) return;
        height = Math.Round(height);
        if (TableHeight(key) == height) return;
        (Settings.TableHeights ??= [])[key] = height;
        TrySaveSettings();
    }

    /// <summary>Theme and window size are nice-to-haves: a settings file that can't be written mustn't stop the app.</summary>
    private void TrySaveSettings()
    {
        try { Store.Save(Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Reload(bool reloadGame = true)
    {
        _problems.Clear();

        Codes = CodeLibrary.Load(Settings.CodesFolder);
        _problems.AddRange(Codes.Problems.Select(p => $"Codes: {p}"));

        if (reloadGame || Game == null)
        {
            Game = null;
            try { Game = new GameReference(GameDbPath, Codes); }
            catch (Exception ex) when (ex is PatchDbException or IOException or Microsoft.Data.Sqlite.SqliteException)
            {
                _problems.Add($"Game DB: {ex.Message} It's needed to check new mod IDs and built-in conditions.");
            }
        }

        Db = null;
        if (Game != null)
        {
            try
            {
                Db = new PatchDb(PatchDbPath, Game, new ModStore(ModsFile),
                    new BackupService(BackupsFolder, Settings.BackupCount, SystemClock.Instance), SystemClock.Instance);
            }
            catch (Exception ex) when (ex is PatchDbException or IOException or Microsoft.Data.Sqlite.SqliteException)
            {
                _problems.Add($"Patches DB: {ex.Message}");
            }
        }
        if (Db != null) FixZeroEffectIds(Db);
    }

    /// <summary>
    /// 2.0.1, once: passive_skill_effect_id 0 → NULL in the app's own mods (one save with a backup). After it,
    /// the app never writes 0 again, so later opens find nothing and change nothing.
    /// </summary>
    private void FixZeroEffectIds(PatchDb db)
    {
        try
        {
            var n = db.FixZeroEffectIds();
            if (n > 0)
                Notice = $"Fixed {n} passive row{(n == 1 ? "" : "s")} in your mods: passive_skill_effect_id 0 is now empty (NULL = no intro effect). A backup was made first.";
        }
        catch (Exception ex) when (ex is PatchDbException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            _problems.Add($"Patches DB: couldn't change passive_skill_effect_id 0 to NULL in your mods: {ex.Message}");
        }
    }
}
