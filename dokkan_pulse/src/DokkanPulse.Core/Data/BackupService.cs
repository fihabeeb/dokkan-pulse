using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// Copies the patches DB to backups\&lt;name&gt;_&lt;yyyy-MM-dd_HHmmss&gt;.sqlite before each save,
/// together with companion files (mods.json) saved next to it as
/// &lt;name&gt;_&lt;stamp&gt;.mods.json, so a DB backup and the matching mod list restore together.
/// Keeps only the newest <see cref="KeepCount"/> backups of that DB (companions go with them).
/// </summary>
public sealed class BackupService(string backupsFolder, int keepCount, IClock clock)
{
    public const string StampFormat = "yyyy-MM-dd_HHmmss";

    public string BackupsFolder { get; } = backupsFolder;
    public int KeepCount { get; } = Math.Max(1, keepCount);

    /// <summary>
    /// Makes a backup and returns the DB backup's path. Companion files that don't exist yet
    /// are skipped. Throws if it can't, so the save doesn't go ahead.
    /// </summary>
    public string Backup(string dbPath, params string[] companionFiles)
    {
        Directory.CreateDirectory(BackupsFolder);
        var name = Path.GetFileNameWithoutExtension(dbPath);
        var stamp = clock.Now.ToString(StampFormat, CultureInfo.InvariantCulture);

        var baseName = $"{name}_{stamp}";
        for (var n = 2; File.Exists(Path.Combine(BackupsFolder, baseName + ".sqlite")); n++)   // same-second saves
            baseName = $"{name}_{stamp}_{n}";
        var target = Path.Combine(BackupsFolder, baseName + ".sqlite");

        // SQLite's own backup API gives a consistent copy even if another program has the DB open.
        using (var source = Sql.Open(dbPath, readOnly: true))
        using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = target, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
        {
            dest.Open();
            Sql.Guard(dbPath, () => source.BackupDatabase(dest));
        }

        foreach (var file in companionFiles.Where(File.Exists))
            File.Copy(file, CompanionPath(target, file), overwrite: true);

        Prune(name);
        return target;
    }

    /// <summary>Where a companion file of a DB backup is stored: "mine 2_2026-11-30_170900.mods.json".</summary>
    public static string CompanionPath(string backupPath, string companionFile) =>
        Path.Combine(Path.GetDirectoryName(backupPath)!,
            Path.GetFileNameWithoutExtension(backupPath) + "." + Path.GetFileName(companionFile));

    /// <summary>Backups of the given DB, newest first.</summary>
    public IReadOnlyList<string> BackupsOf(string dbPath) => List(Path.GetFileNameWithoutExtension(dbPath));

    private IReadOnlyList<string> List(string name)
    {
        if (!Directory.Exists(BackupsFolder)) return [];
        var prefix = name + "_";
        return Directory.GetFiles(BackupsFolder, "*.sqlite")
            .Where(f => IsBackupOf(Path.GetFileNameWithoutExtension(f), prefix))
            .OrderByDescending(f => Path.GetFileNameWithoutExtension(f)[prefix.Length..], StringComparer.Ordinal)
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    // "<name>_2026-11-30_170900" or "<name>_2026-11-30_170900_2"
    private static bool IsBackupOf(string fileName, string prefix)
    {
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = fileName[prefix.Length..];
        var stamp = rest.Length >= StampFormat.Length ? rest[..StampFormat.Length] : rest;
        return DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
               && (rest.Length == StampFormat.Length || rest[StampFormat.Length] == '_');
    }

    private void Prune(string name)
    {
        foreach (var old in List(name).Skip(KeepCount))
        {
            var companions = Directory.GetFiles(BackupsFolder, Path.GetFileNameWithoutExtension(old) + ".*")
                                      .Where(f => !f.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase));
            foreach (var f in companions.Append(old))
            {
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
