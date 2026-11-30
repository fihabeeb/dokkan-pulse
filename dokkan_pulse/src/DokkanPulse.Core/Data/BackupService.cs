using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// Copies the patches DB to backups\&lt;name&gt;_&lt;yyyy-MM-dd_HHmmss&gt;.sqlite before each save,
/// and keeps only the newest <see cref="KeepCount"/> backups of that DB.
/// </summary>
public sealed class BackupService(string backupsFolder, int keepCount, IClock clock)
{
    public const string StampFormat = "yyyy-MM-dd_HHmmss";

    public string BackupsFolder { get; } = backupsFolder;
    public int KeepCount { get; } = Math.Max(1, keepCount);

    /// <summary>Makes a backup and returns its path. Throws if it can't, so the save doesn't go ahead.</summary>
    public string Backup(string dbPath)
    {
        Directory.CreateDirectory(BackupsFolder);
        var name = Path.GetFileNameWithoutExtension(dbPath);
        var stamp = clock.Now.ToString(StampFormat, CultureInfo.InvariantCulture);

        var target = Path.Combine(BackupsFolder, $"{name}_{stamp}.sqlite");
        for (var n = 2; File.Exists(target); n++)   // two saves in the same second
            target = Path.Combine(BackupsFolder, $"{name}_{stamp}_{n}.sqlite");

        // SQLite's own backup API gives a consistent copy even if another program has the DB open.
        using (var source = Sql.Open(dbPath, readOnly: true))
        using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = target, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
        {
            dest.Open();
            source.BackupDatabase(dest);
        }

        Prune(name);
        return target;
    }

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
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
