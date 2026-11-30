namespace DokkanPulse.Core;

/// <summary>
/// Locates the "Dokkan Pulse" folder (the one holding codes\, the databases
/// and dokkan_pulse\) and the default locations of everything inside it.
/// </summary>
public sealed class AppPaths
{
    public const string SourceFolderName = "dokkan_pulse";
    public const string CodesFolderName = "codes";
    public const string AppDataFolderName = "app_data";
    public const string BackupsFolderName = "backups";
    public const string DefaultPatchDbName = "mine 2.sqlite";
    public const string DefaultGameDbName = "database_decrypted.db";

    public AppPaths(string rootFolder)
    {
        RootFolder = Path.GetFullPath(rootFolder);
    }

    /// <summary>The "Dokkan Pulse" folder.</summary>
    public string RootFolder { get; }

    public string AppDataFolder => Path.Combine(RootFolder, AppDataFolderName);
    public string SettingsFile => Path.Combine(AppDataFolder, "settings.json");
    public string ModsFile => Path.Combine(AppDataFolder, "mods.json");
    public string TemplatesFile => Path.Combine(AppDataFolder, "templates.json");

    public string DefaultCodesFolder => Path.Combine(RootFolder, CodesFolderName);
    public string DefaultBackupsFolder => Path.Combine(RootFolder, BackupsFolderName);
    public string DefaultPatchDb => Path.Combine(RootFolder, DefaultPatchDbName);
    public string DefaultGameDb => Path.Combine(RootFolder, DefaultGameDbName);

    /// <summary>
    /// Walks up from <paramref name="startFolder"/> (default: the exe's folder) to the
    /// first folder that contains a dokkan_pulse\ source folder or a codes\ folder.
    /// Works from bin\Debug\..., from dokkan_pulse\publish\, or when the exe is copied
    /// straight into the Dokkan Pulse folder. Falls back to the start folder.
    /// </summary>
    public static AppPaths Discover(string? startFolder = null)
    {
        var start = Path.GetFullPath(startFolder ?? AppContext.BaseDirectory);

        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, SourceFolderName)) ||
                Directory.Exists(Path.Combine(dir.FullName, CodesFolderName)))
            {
                return new AppPaths(dir.FullName);
            }
        }

        return new AppPaths(start);
    }
}
