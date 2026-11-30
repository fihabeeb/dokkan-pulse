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
        [s.PatchDbPath, s.GameDbPath, s.CodesFolder, s.BackupsFolder];

    private static void ConvertPaths(AppSettings s, Func<string, string> convert)
    {
        s.PatchDbPath = convert(s.PatchDbPath);
        s.GameDbPath = convert(s.GameDbPath);
        s.CodesFolder = convert(s.CodesFolder);
        s.BackupsFolder = convert(s.BackupsFolder);
    }

    private static bool FillBlanks(AppSettings s, AppSettings d)
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(s.PatchDbPath)) { s.PatchDbPath = d.PatchDbPath; changed = true; }
        if (string.IsNullOrWhiteSpace(s.GameDbPath)) { s.GameDbPath = d.GameDbPath; changed = true; }
        if (string.IsNullOrWhiteSpace(s.CodesFolder)) { s.CodesFolder = d.CodesFolder; changed = true; }
        if (string.IsNullOrWhiteSpace(s.BackupsFolder)) { s.BackupsFolder = d.BackupsFolder; changed = true; }
        if (s.BackupCount < 1) { s.BackupCount = d.BackupCount; changed = true; }
        return changed;
    }
}
