using System.Text.Json;
using DokkanPulse.Core;

namespace DokkanPulse.Tests;

public class ClockTests
{
    [Fact]
    public void Formats_like_existing_db_datetimes()
    {
        var clock = new FixedClock(new DateTime(2026, 11, 30, 17, 9, 0));
        Assert.Equal("2026-11-30 17:09:00", clock.Timestamp());
    }

    [Fact]
    public void Uses_24_hour_time_and_zero_padding()
    {
        Assert.Equal("2026-01-05 08:03:07", Clock.Format(new DateTime(2026, 1, 5, 8, 3, 7)));
        Assert.Equal("2026-01-05 23:59:59", Clock.Format(new DateTime(2026, 1, 5, 23, 59, 59)));
    }

    [Fact]
    public void System_clock_is_local_now()
    {
        var before = DateTime.Now.AddSeconds(-1);
        var now = SystemClock.Instance.Now;
        Assert.InRange(now, before, DateTime.Now.AddSeconds(1));
    }
}

public class AppPathsTests
{
    [Fact]
    public void Discovers_root_from_inside_source_tree()
    {
        using var tmp = new TempFolder();
        Directory.CreateDirectory(tmp.Combine("codes"));
        var deep = tmp.Combine("dokkan_pulse", "src", "DokkanPulse.App", "bin", "Debug");
        Directory.CreateDirectory(deep);

        var paths = AppPaths.Discover(deep);

        Assert.Equal(Path.GetFullPath(tmp.Path), paths.RootFolder);
        Assert.Equal(tmp.Combine("app_data", "settings.json"), paths.SettingsFile);
        Assert.Equal(tmp.Combine("mine 2.sqlite"), paths.DefaultPatchDb);
        Assert.Equal(tmp.Combine("database_decrypted.db"), paths.DefaultGameDb);
        Assert.Equal(tmp.Combine("codes"), paths.DefaultCodesFolder);
        Assert.Equal(tmp.Combine("backups"), paths.DefaultBackupsFolder);
    }

    [Fact]
    public void Real_root_is_the_Dokkan_Pulse_folder()
    {
        var root = TestFiles.RealPaths.RootFolder;
        Assert.True(Directory.Exists(Path.Combine(root, "codes")));
        Assert.True(Directory.Exists(Path.Combine(root, "dokkan_pulse")));
    }
}

public class SettingsTests
{
    private static SettingsStore StoreIn(TempFolder tmp) => new(new AppPaths(tmp.Path));

    [Fact]
    public void Creates_settings_file_with_default_paths_on_first_load()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Assert.False(File.Exists(store.FilePath));

        var s = store.LoadOrCreate();

        Assert.True(File.Exists(store.FilePath));
        Assert.Equal(tmp.Combine("mine 2.sqlite"), s.PatchDbPath);
        Assert.Equal(tmp.Combine("database_decrypted.db"), s.GameDbPath);
        Assert.Equal(tmp.Combine("codes"), s.CodesFolder);
        Assert.Equal(tmp.Combine("backups"), s.BackupsFolder);
        Assert.Equal(20, s.BackupCount);

        using var doc = JsonDocument.Parse(File.ReadAllText(store.FilePath));
        Assert.Equal("mine 2.sqlite", doc.RootElement.GetProperty("patchDbPath").GetString());
        Assert.Equal("database_decrypted.db", doc.RootElement.GetProperty("gameDbPath").GetString());
        Assert.Equal("codes", doc.RootElement.GetProperty("codesFolder").GetString());
        Assert.Equal("backups", doc.RootElement.GetProperty("backupsFolder").GetString());
        Assert.Equal(20, doc.RootElement.GetProperty("backupCount").GetInt32());
    }

    [Fact]
    public void Paths_inside_root_survive_moving_the_folder()
    {
        using var tmp = new TempFolder();
        var original = tmp.Combine("Dokkan Pulse");
        var store = new SettingsStore(new AppPaths(original));
        var s = store.LoadOrCreate();
        s.PatchDbPath = Path.Combine(original, "dbs", "other.sqlite");
        store.Save(s);

        var moved = tmp.Combine("Moved", "Dokkan Pulse");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(original, moved);

        var reloaded = new SettingsStore(new AppPaths(moved)).LoadOrCreate();

        Assert.Equal(Path.Combine(moved, "dbs", "other.sqlite"), reloaded.PatchDbPath);
        Assert.Equal(Path.Combine(moved, "database_decrypted.db"), reloaded.GameDbPath);
        Assert.Equal(Path.Combine(moved, "codes"), reloaded.CodesFolder);
    }

    [Fact]
    public void Old_absolute_paths_inside_root_are_rewritten_as_relative()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Directory.CreateDirectory(tmp.Combine("app_data"));
        var abs = tmp.Combine("mine 2.sqlite");
        File.WriteAllText(store.FilePath, JsonSerializer.Serialize(new { patchDbPath = abs }));

        var s = store.LoadOrCreate();

        Assert.Equal(abs, s.PatchDbPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(store.FilePath));
        Assert.Equal("mine 2.sqlite", doc.RootElement.GetProperty("patchDbPath").GetString());
    }

    [Fact]
    public void Paths_outside_root_stay_absolute()
    {
        using var tmp = new TempFolder();
        var root = tmp.Combine("Dokkan Pulse");
        var store = new SettingsStore(new AppPaths(root));
        var s = store.LoadOrCreate();
        var outside = tmp.Combine("Dokkan Pulse Other", "x.sqlite"); // shares a name prefix, but is outside
        s.PatchDbPath = outside;
        s.GameDbPath = @"Z:\game\database_decrypted.db";
        store.Save(s);

        using var doc = JsonDocument.Parse(File.ReadAllText(store.FilePath));
        Assert.Equal(outside, doc.RootElement.GetProperty("patchDbPath").GetString());
        Assert.Equal(@"Z:\game\database_decrypted.db", doc.RootElement.GetProperty("gameDbPath").GetString());

        var reloaded = store.LoadOrCreate();
        Assert.Equal(outside, reloaded.PatchDbPath);
    }

    [Fact]
    public void Remembers_changed_values()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        var s = store.LoadOrCreate();
        s.PatchDbPath = @"D:\elsewhere\other.sqlite";
        s.BackupCount = 5;
        store.Save(s);

        var reloaded = StoreIn(tmp).LoadOrCreate();

        Assert.Equal(@"D:\elsewhere\other.sqlite", reloaded.PatchDbPath);
        Assert.Equal(5, reloaded.BackupCount);
    }

    [Fact]
    public void Fills_missing_values_with_defaults()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Directory.CreateDirectory(tmp.Combine("app_data"));
        File.WriteAllText(store.FilePath, """{ "patchDbPath": "X:\\mine.sqlite" }""");

        var s = store.LoadOrCreate();

        Assert.Equal(@"X:\mine.sqlite", s.PatchDbPath);
        Assert.Equal(tmp.Combine("database_decrypted.db"), s.GameDbPath);
        Assert.Equal(20, s.BackupCount);
        Assert.Contains("gameDbPath", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Corrupt_file_is_kept_aside_and_replaced_with_defaults()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Directory.CreateDirectory(tmp.Combine("app_data"));
        File.WriteAllText(store.FilePath, "{ not json");

        var s = store.LoadOrCreate();

        Assert.Equal(tmp.Combine("mine 2.sqlite"), s.PatchDbPath);
        Assert.Equal("{ not json", File.ReadAllText(store.FilePath + ".bad"));
    }
}

public class TestSafetyTests
{
    [Fact]
    public void Patch_db_copy_is_a_separate_file_and_real_file_is_untouched()
    {
        var real = TestFiles.RealPaths.DefaultPatchDb;
        var stampBefore = File.GetLastWriteTimeUtc(real);

        using var tmp = new TempFolder();
        var copy = TestFiles.CopyOfPatchDb(tmp);

        Assert.NotEqual(Path.GetFullPath(real), Path.GetFullPath(copy), StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetFullPath(tmp.Path), copy);
        Assert.Equal(new FileInfo(real).Length, new FileInfo(copy).Length);
        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(real));
    }
}
