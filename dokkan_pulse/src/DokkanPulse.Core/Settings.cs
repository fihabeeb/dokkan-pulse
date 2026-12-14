using System.Text.Json;
using System.Text.Json.Serialization;

namespace DokkanPulse.Core;

/// <summary>Contents of app_data\settings.json.</summary>
public sealed class AppSettings
{
    public const int DefaultBackupCount = 20;

    /// <summary>The patches DB the app writes to (remembers the last one chosen).</summary>
    public string PatchDbPath { get; set; } = "";

    /// <summary>The game's decrypted DB, always opened read-only.</summary>
    public string GameDbPath { get; set; } = "";

    /// <summary>Folder with the codes\*.txt lookup files.</summary>
    public string CodesFolder { get; set; } = "";

    /// <summary>Where automatic DB backups go.</summary>
    public string BackupsFolder { get; set; } = "";

    /// <summary>How many backups to keep (newest first).</summary>
    public int BackupCount { get; set; } = DefaultBackupCount;

    /// <summary>Colours: "system" (follow Windows, the default), "light" or "dark".</summary>
    public string Theme { get; set; } = Themes.System;

    /// <summary>Main window size and position from the last run; null = never saved.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>
    /// 2.0.2: the height of the table under the form on each tab ("passive", "leader", "superAttacks",
    /// "activeSkill"), as dragged with the handle between them; a tab not in here uses its default.
    /// </summary>
    public Dictionary<string, double>? TableHeights { get; set; }

    /// <summary>3.1.0: the SQL file Export writes (blank = the first Export asks where).</summary>
    public string ExportPath { get; set; } = "";

    /// <summary>3.1.0: the last file chosen with Export as… (its Save dialog starts there); blank = never used.</summary>
    public string ExportAsPath { get; set; } = "";

    public static AppSettings CreateDefault(AppPaths paths) => new()
    {
        PatchDbPath = paths.DefaultPatchDb,
        GameDbPath = paths.DefaultGameDb,
        CodesFolder = paths.DefaultCodesFolder,
        BackupsFolder = paths.DefaultBackupsFolder,
        BackupCount = DefaultBackupCount,
    };
}

/// <summary>Loads and saves app_data\settings.json (or another file, e.g. in a sandbox folder).</summary>
public sealed class SettingsStore(AppPaths paths, string? settingsFile = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public AppPaths Paths { get; } = paths;

    public string FilePath { get; } = settingsFile ?? paths.SettingsFile;

    /// <summary>
    /// Loads settings. If the file doesn't exist it is created with the default paths.
    /// If it can't be read, it's renamed to settings.json.bad (so nothing is lost)
    /// and a fresh default file is written. Missing/blank values are filled with defaults.
    /// </summary>
    public AppSettings LoadOrCreate()
    {
        var defaults = AppSettings.CreateDefault(Paths);

        if (!File.Exists(FilePath))
        {
            Save(defaults);
            return defaults;
        }

        AppSettings? loaded;
        try
        {
            loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
        }
        catch (JsonException)
        {
            loaded = null;
        }

        if (loaded == null)
        {
            File.Move(FilePath, FilePath + ".bad", overwrite: true);
            Save(defaults);
            return defaults;
        }

        var changed = FillBlanks(loaded, defaults);
        // Older files with absolute paths inside the root get rewritten in relative form.
        changed |= StoredPaths(loaded).Any(p => p != ToStored(p));
        ConvertPaths(loaded, ToAbsolute);
        if (changed) Save(loaded);
        return loaded;
    }

    /// <summary>
    /// Saves settings. Paths inside the Dokkan Pulse folder are written relative to it
    /// (e.g. "mine 2.sqlite", "codes"), so moving the whole folder doesn't break them.
    /// Paths outside it stay absolute. In memory, paths are always absolute.
    /// </summary>
    public void Save(AppSettings settings)
    {
        var onDisk = new AppSettings
        {
            PatchDbPath = settings.PatchDbPath,
            GameDbPath = settings.GameDbPath,
            CodesFolder = settings.CodesFolder,
            BackupsFolder = settings.BackupsFolder,
            BackupCount = settings.BackupCount,
            Theme = settings.Theme,
            Window = settings.Window,
            TableHeights = settings.TableHeights,
            ExportPath = settings.ExportPath,
            ExportAsPath = settings.ExportAsPath,
        };
        ConvertPaths(onDisk, ToStored);

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // Write to a temp file first so a crash mid-write can't corrupt settings.json.
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(onDisk, JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>Relative path if <paramref name="path"/> is inside the root folder, else absolute.</summary>
    public string ToStored(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        var full = Path.GetFullPath(path, Paths.RootFolder);
        var relative = Path.GetRelativePath(Paths.RootFolder, full);
        var outside = relative == ".." ||
                      relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                      Path.IsPathRooted(relative); // different drive
        return outside ? full : relative;
    }

    /// <summary>Absolute path; relative paths are resolved against the root folder.</summary>
    public string ToAbsolute(string path) =>
        string.IsNullOrWhiteSpace(path) ? path : Path.GetFullPath(path, Paths.RootFolder);

    private static string[] StoredPaths(AppSettings s) =>
        [s.PatchDbPath, s.GameDbPath, s.CodesFolder, s.BackupsFolder, s.ExportPath, s.ExportAsPath];

    private static void ConvertPaths(AppSettings s, Func<string, string> convert)
    {
        s.PatchDbPath = convert(s.PatchDbPath);
        s.GameDbPath = convert(s.GameDbPath);
        s.CodesFolder = convert(s.CodesFolder);
        s.BackupsFolder = convert(s.BackupsFolder);
        s.ExportPath = convert(s.ExportPath ?? "");
        s.ExportAsPath = convert(s.ExportAsPath ?? "");
    }

    private static bool FillBlanks(AppSettings s, AppSettings d)
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(s.PatchDbPath)) { s.PatchDbPath = d.PatchDbPath; changed = true; }
        if (string.IsNullOrWhiteSpace(s.GameDbPath)) { s.GameDbPath = d.GameDbPath; changed = true; }
        if (string.IsNullOrWhiteSpace(s.CodesFolder)) { s.CodesFolder = d.CodesFolder; changed = true; }
        if (string.IsNullOrWhiteSpace(s.BackupsFolder)) { s.BackupsFolder = d.BackupsFolder; changed = true; }
        if (s.BackupCount < 1) { s.BackupCount = d.BackupCount; changed = true; }
        var theme = Themes.Normalize(s.Theme);
        if (theme != s.Theme) { s.Theme = theme; changed = true; }
        return changed;
    }
}

/// <summary>The theme choices stored in settings.json.</summary>
public static class Themes
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    /// <summary>One of the three choices; anything else (blank, typo) means follow Windows.</summary>
    public static string Normalize(string? theme) => theme?.Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };
}

/// <summary>A screen's usable area (without the taskbar), in the same units as the window placement.</summary>
public readonly record struct ScreenArea(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>The main window's normal (not maximised) bounds, and whether it was maximised.</summary>
public sealed class WindowPlacement
{
    /// <summary>How much of the window's title bar must be on a screen for the saved position to be used.</summary>
    public const double MinVisibleWidth = 120, TitleBarHeight = 32;

    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }

    /// <summary>
    /// True when the saved bounds are usable: sensible numbers, and enough of the title bar is on
    /// one of <paramref name="screens"/> to grab it. False e.g. when that monitor was unplugged;
    /// the window is then centred on the main screen instead.
    /// </summary>
    public bool IsOnScreen(IEnumerable<ScreenArea> screens)
    {
        if (!HasSize) return false;
        if (!double.IsFinite(Left) || !double.IsFinite(Top)) return false;
        var titleBottom = Top + TitleBarHeight;
        foreach (var screen in screens)
        {
            var visible = Math.Min(Left + Width, screen.Right) - Math.Max(Left, screen.Left);
            var titleOnScreen = Top >= screen.Top - 1 && titleBottom <= screen.Bottom + 1;
            if (visible >= Math.Min(MinVisibleWidth, Width) && titleOnScreen) return true;
        }
        return false;
    }

    /// <summary>Width and height are real, positive numbers.</summary>
    [JsonIgnore]
    public bool HasSize => double.IsFinite(Width) && double.IsFinite(Height) && Width > 0 && Height > 0;
}
