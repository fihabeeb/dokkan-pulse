using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DokkanPulse.Core.Export;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>The reference export files (local only: test\ isn't in git).</summary>
public static class ReferenceExport
{
    public static string Folder => Path.Combine(TestFiles.RealPaths.RootFolder, "test");
    public static string Sql => Path.Combine(Folder, "reference-export.sql");
    public static string Db => Path.Combine(Folder, "reference-export.sqlite");
    public static string Script => Path.Combine(TestFiles.RealPaths.RootFolder, "patch_cleaner.py");
    public static bool Present => File.Exists(Sql) && File.Exists(Db);
}

/// <summary>A test that needs test\reference-export.sql + .sqlite: skipped, saying so, when they're missing.</summary>
public sealed class ReferenceFactAttribute : FactAttribute
{
    public ReferenceFactAttribute()
    {
        if (!ReferenceExport.Present)
            Skip = $"Reference export missing: put DB Browser's export in {ReferenceExport.Sql} and the DB it came from in {ReferenceExport.Db}.";
    }
}

/// <summary>3.1.0 – Export to SQL: SqlExporter and PatchCleaner. Every DB here is a temp copy / a DB made by the test.</summary>
public sealed class Version310ExportTests : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private static readonly UTF8Encoding Utf8 = new(false);

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    // ------------------------------------------------------------------ the reference

    /// <summary>
    /// The app's export of the reference DB = DB Browser's export of it cleaned by patch_cleaner.py, byte for byte,
    /// except the one decided change: a CRLF stored in a text is one LF (DB Browser writes it as CR CR LF, which the
    /// script turns into two).
    /// </summary>
    [ReferenceFact]
    public void Export_of_the_reference_db_equals_the_cleaned_db_browser_export()
    {
        var db = _tmp.Combine("reference.sqlite");
        File.Copy(ReferenceExport.Db, db);
        var before = Hash(db);
        var raw = File.ReadAllText(ReferenceExport.Sql, Utf8);
        Assert.Contains("\r\r\n", raw);                                         // the CRLFs stored in descriptions
        var expected = PatchCleaner.Clean(raw.Replace("\r\r\n", "\r\n"));
        Assert.Empty(expected.Warnings);

        var output = _tmp.Combine("patch.sql");
        var summary = SqlExporter.Export(db, output);

        var bytes = File.ReadAllBytes(output);
        Assert.True(Utf8.GetBytes(expected.Text).AsSpan().SequenceEqual(bytes), FirstDifference(expected.Text, Utf8.GetString(bytes)));
        Assert.False(bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));   // no BOM
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.Equal(40, summary.Tables.Count);
        Assert.Equal(19_666, summary.TotalRows);
        Assert.Equal(bytes.Length, summary.Bytes);
        Assert.DoesNotContain(summary.Tables, t => t.Table == "sqlite_sequence");
        Assert.Equal(before, Hash(db));                                         // only read
    }

    /// <summary>PatchCleaner = patch_cleaner.py on the same file (if Python and the script are there).</summary>
    [ReferenceFact]
    public void PatchCleaner_gives_what_patch_cleaner_py_gives()
    {
        var input = _tmp.Combine("dbb.sql");
        File.Copy(ReferenceExport.Sql, input);
        var mine = PatchCleaner.Clean(File.ReadAllBytes(input));
        Assert.Empty(mine.Warnings);
        Assert.StartsWith("INSERT OR REPLACE INTO \"active_skill_sets\" (\"id\",", mine.Text);
        Assert.Contains("100% or less\n\nstarting", mine.Text);                 // the script doubles a stored CRLF

        if (!File.Exists(ReferenceExport.Script) || RunPython(ReferenceExport.Script, input, _tmp.Combine("py.sql")) is not { } python)
            return;                                                             // no script / no Python here: compared with PatchCleaner only
        // On Windows write_text writes "\n" as CRLF; the export is LF (Export-Plan), so that's the one difference.
        var script = Utf8.GetString(python).Replace("\r\n", "\n");
        Assert.DoesNotContain('\r', script);
        Assert.True(script == mine.Text, FirstDifference(script, mine.Text));
    }

    private static byte[]? RunPython(string script, string input, string output)
    {
        try
        {
            var start = new ProcessStartInfo("python", [script, input, output])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            };
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            using var p = Process.Start(start)!;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(120_000);
            return p.ExitCode == 0 && File.Exists(output) ? File.ReadAllBytes(output) : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }               // Python isn't installed
    }

    private static string FirstDifference(string expected, string actual)
    {
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i]) i++;
        string Around(string s) => s.Substring(Math.Max(0, i - 80), Math.Min(160, s.Length - Math.Max(0, i - 80))).Replace("\r", "\\r").Replace("\n", "\\n");
        return $"First difference at char {i} (lengths {expected.Length} / {actual.Length}):\nexpected …{Around(expected)}…\nactual   …{Around(actual)}…";
    }

    // ------------------------------------------------------------------ small DBs

    private string NewDb(params string[] sql)
    {
        var path = _tmp.Combine($"db{Guid.NewGuid():N}.sqlite");
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        foreach (var s in sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = s;
            cmd.ExecuteNonQuery();
        }
        return path;
    }

    private string Export(string db, out ExportSummary summary)
    {
        var output = _tmp.Combine($"out{Guid.NewGuid():N}.sql");
        summary = SqlExporter.Export(db, output);
        return File.ReadAllText(output, Utf8);
    }

    [Fact]
    public void Values_are_written_by_their_stored_type()
    {
        var db = NewDb(
            "CREATE TABLE t (id INTEGER, name TEXT, n INTEGER, r REAL, x)",
            "INSERT INTO t VALUES (1, 'Goku''s \"Kamehameha\"', NULL, 2.05, '')",
            "INSERT INTO t VALUES (2, NULL, 5, 100.0, '2024')",                  // a number stored as text stays text
            "INSERT INTO t (id, name, n, r, x) VALUES (3, 'x', 7, -1.5, X'00FF10')",
            "INSERT INTO t (id, name, n, r, x) VALUES (4, '2024', '7', '2.5', 2024)",  // TEXT column: text; INTEGER/REAL columns: numbers; untyped: integer
            "CREATE TABLE \"we\"\"ird\" (\"co\"\"l\" TEXT)",
            "INSERT INTO \"we\"\"ird\" VALUES ('孫悟空 ゴクウ – é')");

        var text = Export(db, out var summary);
        Assert.Equal(
            "INSERT OR REPLACE INTO \"t\" (\"id\",\"name\",\"n\",\"r\",\"x\") VALUES (1,'Goku''s \"Kamehameha\"',NULL,2.05,'');\n" +
            "INSERT OR REPLACE INTO \"t\" (\"id\",\"name\",\"n\",\"r\",\"x\") VALUES (2,NULL,5,100.0,'2024');\n" +
            "INSERT OR REPLACE INTO \"t\" (\"id\",\"name\",\"n\",\"r\",\"x\") VALUES (3,'x',7,-1.5,X'00FF10');\n" +
            "INSERT OR REPLACE INTO \"t\" (\"id\",\"name\",\"n\",\"r\",\"x\") VALUES (4,'2024',7,2.5,2024);\n" +
            "INSERT OR REPLACE INTO \"we\"\"ird\" (\"co\"\"l\") VALUES ('孫悟空 ゴクウ – é');\n",
            text);
        Assert.Equal([new ExportedTable("t", 4), new ExportedTable("we\"ird", 1)], summary.Tables);
    }

    [Fact]
    public void Every_line_break_in_text_becomes_one_lf()
    {
        var db = NewDb(
            "CREATE TABLE d (id INTEGER, s TEXT)",
            "INSERT INTO d VALUES (1, 'a' || char(13, 10) || 'b' || char(13, 10) || char(13, 10) || 'c')",
            "INSERT INTO d VALUES (2, 'a' || char(10) || 'b')",
            "INSERT INTO d VALUES (3, 'a' || char(13) || 'b')",
            "INSERT INTO d VALUES (4, 'one line')",
            "INSERT INTO d VALUES (5, 'INSERT INTO x' || char(13, 10) || 'insert into y')");
        var text = Export(db, out _);
        Assert.Equal(
            "INSERT OR REPLACE INTO \"d\" (\"id\",\"s\") VALUES (1,'a\nb\n\nc');\n" +
            "INSERT OR REPLACE INTO \"d\" (\"id\",\"s\") VALUES (2,'a\nb');\n" +
            "INSERT OR REPLACE INTO \"d\" (\"id\",\"s\") VALUES (3,'a\nb');\n" +
            "INSERT OR REPLACE INTO \"d\" (\"id\",\"s\") VALUES (4,'one line');\n" +
            // Only the statement keyword changes, never text that contains the words.
            "INSERT OR REPLACE INTO \"d\" (\"id\",\"s\") VALUES (5,'INSERT INTO x\ninsert into y');\n",
            text);
    }

    [Fact]
    public void Tables_in_sqlite_master_order_empty_and_sqlite_tables_left_out()
    {
        var db = NewDb(
            "CREATE TABLE zeta (id INTEGER PRIMARY KEY AUTOINCREMENT, v TEXT)",      // makes sqlite_sequence
            "CREATE TABLE empty (id INTEGER)",
            "CREATE TABLE alpha (id INTEGER)",
            "CREATE INDEX ix ON alpha (id)",
            "CREATE VIEW v AS SELECT * FROM alpha",
            "INSERT INTO alpha VALUES (2)", "INSERT INTO alpha VALUES (1)",
            "INSERT INTO zeta (v) VALUES ('z')");
        var text = Export(db, out var summary);
        Assert.Equal(
            "INSERT OR REPLACE INTO \"zeta\" (\"id\",\"v\") VALUES (1,'z');\n" +
            "INSERT OR REPLACE INTO \"alpha\" (\"id\") VALUES (2);\n" +             // rows in table order, not sorted
            "INSERT OR REPLACE INTO \"alpha\" (\"id\") VALUES (1);\n",
            text);
        Assert.Equal(["zeta", "alpha"], summary.Tables.Select(t => t.Table));
        Assert.Equal(3, summary.TotalRows);

        // No rows at all: a single newline, as DB Browser + the script give.
        Assert.Equal("\n", Export(NewDb("CREATE TABLE e (id INTEGER)"), out var none));
        Assert.Empty(none.Tables);
    }

    [Fact]
    public void A_failed_export_leaves_the_target_and_no_temp_file()
    {
        var db = NewDb("CREATE TABLE t (id INTEGER)", "INSERT INTO t VALUES (1)");
        var before = Hash(db);
        var folder = _tmp.Combine("out");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "patch.sql");
        File.WriteAllText(target, "old");

        // Target held open by another program: refused, old file kept, nothing left behind.
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var ex = Assert.Throws<ExportException>(() => SqlExporter.Export(db, target));
            Assert.Contains("close it", ex.Message);
        }
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(folder));

        // Missing folder: says so.
        var missing = Assert.Throws<ExportException>(() => SqlExporter.Export(db, _tmp.Combine("nope", "patch.sql")));
        Assert.Contains("doesn't exist", missing.Message);

        // A DB that isn't there: nothing written.
        Assert.ThrowsAny<Exception>(() => SqlExporter.Export(_tmp.Combine("missing.sqlite"), target));
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(folder));

        // Works: overwrites, and the DB is unchanged.
        SqlExporter.Export(db, target);
        Assert.Equal("INSERT OR REPLACE INTO \"t\" (\"id\") VALUES (1);\n", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(folder));
        Assert.Equal(before, Hash(db));
    }

    [Fact]
    public void Export_of_a_copy_of_the_patches_db_leaves_it_unchanged()
    {
        var db = TestFiles.CopyOfPatchDb(_tmp);
        var before = Hash(db);
        var text = Export(db, out var summary);
        Assert.Equal(before, Hash(db));
        Assert.True(summary.TotalRows > 1000);
        Assert.True(text.Split('\n').Count(l => l.StartsWith("INSERT OR REPLACE INTO \"", StringComparison.Ordinal)) >= summary.TotalRows);
        Assert.DoesNotContain('\r', text);
        Assert.DoesNotContain(summary.Tables, t => t.Table.StartsWith("sqlite_", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ PatchCleaner rules

    [Fact]
    public void PatchCleaner_follows_the_script()
    {
        var raw = "\r\n  \r\nBEGIN TRANSACTION;\r\ninsert into \"a\" VALUES (1);\r\nINSERT INTO \"b\" VALUES ('x\r\r\ny');\r\nCOMMIT;\r\n\r\n";
        var r = PatchCleaner.Clean(raw);
        Assert.Equal("INSERT OR REPLACE INTO \"a\" VALUES (1);\nINSERT OR REPLACE INTO \"b\" VALUES ('x\n\ny');\n", r.Text);
        Assert.Empty(r.Warnings);

        var noMarkers = PatchCleaner.Clean("INSERT INTO a VALUES (1);");
        Assert.Equal("INSERT OR REPLACE INTO a VALUES (1);\n", noMarkers.Text);
        Assert.Equal(2, noMarkers.Warnings.Count);

        Assert.Equal("a\nb\n", PatchCleaner.Clean("BEGIN;\na\u2028b\nCOMMIT").Text);   // splitlines' other separators
        Assert.Equal("x INSERT OR REPLACE INTO y INSERT INTO z", PatchCleaner.ReplaceInsert("x INSERT INTO y INSERT INTO z"));
    }
}

/// <summary>3.1.0 – Export in the app: Export / Export as…, the Settings' Export file, unsaved changes, the summary. Sandbox + DB copy.</summary>
[Collection(GameDbCollection.Name)]
public sealed class Version310AppTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();
    private readonly string _realSettingsBefore;

    public Version310AppTests(GameDbFixture game)
    {
        _realSettingsBefore = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose()
    {
        // The real settings.json is never touched (the export path lives in the sandbox's settings).
        Assert.Equal(_realSettingsBefore, File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "");
        _tmp.Dispose();
    }

    private string SandboxSettings => File.ReadAllText(_tmp.Combine("sandbox", "settings.json"));

    [Fact]
    public void Export_asks_the_first_time_then_reuses_the_path_kept_in_the_sandbox_settings()
    {
        var main = new MainViewModel(_services, _dialogs);
        var target = _tmp.Combine("out", "patch.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_services.PatchDbPath)));

        // Cancel the first Save dialog: nothing written, nothing remembered.
        main.ExportCommand.Execute(null);
        Assert.Single(_dialogs.SaveDialogStarts);
        Assert.EndsWith("patch.sql", _dialogs.SaveDialogStarts[0]);
        Assert.False(File.Exists(target));
        Assert.Equal("", _services.ExportPath);

        _dialogs.NextSavePick = target;
        main.ExportCommand.Execute(null);
        Assert.True(File.Exists(target));
        Assert.Equal(target, _services.ExportPath);
        Assert.Contains("\"exportPath\"", SandboxSettings);
        Assert.Contains("out", SandboxSettings);
        var summary = Assert.Single(_dialogs.Summaries);
        Assert.Equal(target, summary.Path);
        Assert.Equal(new FileInfo(target).Length, summary.Summary.Bytes);
        Assert.Contains(summary.Tables, t => t.Table == "passive_skills");
        Assert.Matches(@"^[\d,]+ rows in \d+ tables$", summary.TotalText);
        Assert.Matches(@"^\d+\.\d (KB|MB) \([\d,]+ bytes\)$", summary.SizeText);
        summary.CopyPathCommand.Execute(null);
        summary.OpenFolderCommand.Execute(null);
        Assert.Equal([target], _dialogs.Copied);
        Assert.Equal([target], _dialogs.ShownInFolder);
        Assert.Equal("Path copied.", summary.Message);

        // Second Export: no dialog, the same file overwritten; the DB is only read.
        File.WriteAllText(target, "old");
        main.ExportCommand.Execute(null);
        Assert.Equal(2, _dialogs.SaveDialogStarts.Count);                       // the cancelled one + the chosen one, none now
        Assert.StartsWith("INSERT OR REPLACE INTO \"", File.ReadAllText(target));
        Assert.Equal(2, _dialogs.Summaries.Count);
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_services.PatchDbPath))));

        // A new run with the same sandbox remembers it.
        var again = new AppServices(new StartupOptions(PatchDb: _services.PatchDbPath, Sandbox: _tmp.Combine("sandbox")), preloadedGame: _services.Game);
        Assert.Equal(target, again.ExportPath);
        Assert.Empty(_dialogs.Errors);
    }

    [Fact]
    public void Export_as_asks_every_time_from_the_last_file_and_keeps_the_export_path()
    {
        var main = new MainViewModel(_services, _dialogs);
        var exportFile = _tmp.Combine("patch.sql");
        _services.SetExportPath(exportFile);
        var first = _tmp.Combine("a", "first.sql");
        var second = _tmp.Combine("b", "second.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);

        _dialogs.NextSavePick = first;
        main.ExportAsCommand.Execute(null);
        _dialogs.NextSavePick = second;
        main.ExportAsCommand.Execute(null);
        main.ExportAsCommand.Execute(null);                                     // cancelled

        Assert.Equal([exportFile, first, second], _dialogs.SaveDialogStarts);  // from the Export file, then the last one
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
        Assert.Equal(exportFile, _services.ExportPath);                        // unchanged
        Assert.False(File.Exists(exportFile));
        Assert.Equal(2, _dialogs.Summaries.Count);
    }

    [Fact]
    public void Export_problems_say_what_to_do_and_write_nothing()
    {
        var main = new MainViewModel(_services, _dialogs);
        _services.SetExportPath(_tmp.Combine("gone", "patch.sql"));
        main.ExportCommand.Execute(null);
        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains("doesn't exist", error);
        Assert.Contains("Settings → Export file", error);
        Assert.Empty(_dialogs.Summaries);
        Assert.False(Directory.Exists(_tmp.Combine("gone")));
    }

    [Fact]
    public void Unsaved_changes_are_asked_about_before_exporting()
    {
        var db = _services.Db!;
        var blocked = db.BlockedModIds();
        var m = Enumerable.Range(0, 5000).Select(i => 323_457L + 37 * i).First(x => !blocked.Contains(x) && db.FindOwner(x) == null);
        db.CreateMod(m, "Export 310", "Saved passive name", "");
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(m);
        var editor = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        var target = _tmp.Combine("patch.sql");
        _services.SetExportPath(target);

        editor.PassiveName = "Unsaved passive name 310";
        Assert.Equal(["Mod details"], editor.UnsavedTabs());

        // Cancel: no export.
        _dialogs.SaveChoiceAnswer = SaveChoice.Cancel;
        main.ExportCommand.Execute(null);
        Assert.Contains("unsaved changes (Mod details)", Assert.Single(_dialogs.SaveQuestions));
        Assert.False(File.Exists(target));

        // Don't save: exports what's in the DB; the change stays on the tab.
        _dialogs.SaveChoiceAnswer = SaveChoice.DontSave;
        main.ExportCommand.Execute(null);
        Assert.DoesNotContain("Unsaved passive name 310", File.ReadAllText(target));
        Assert.True(editor.ModDetailsDirty);

        // Save: saved first, then exported with it. Ctrl+E from inside the mod is the same command.
        _dialogs.SaveChoiceAnswer = SaveChoice.Save;
        main.ExportCommand.Execute(null);
        Assert.False(editor.ModDetailsDirty);
        Assert.Contains("Unsaved passive name 310", File.ReadAllText(target));
        Assert.Equal(3, _dialogs.SaveQuestions.Count);

        // From Settings, the mod it goes back to is checked too.
        editor.PassiveName = "From settings 310";
        main.ShowSettingsCommand.Execute(null);
        Assert.IsType<SettingsViewModel>(main.CurrentPage);
        main.ExportCommand.Execute(null);
        Assert.Equal(4, _dialogs.SaveQuestions.Count);
        Assert.Contains("From settings 310", File.ReadAllText(target));
        Assert.Empty(_dialogs.Errors);
    }

    [Fact]
    public void Settings_export_file_is_chosen_and_saved()
    {
        var settings = new SettingsViewModel(_services, _dialogs, () => { }, () => { });
        Assert.Contains("Not chosen yet", settings.ExportPathNote);
        var target = _tmp.Combine("chosen.sql");
        _dialogs.NextSavePick = target;
        settings.ChooseExportPathCommand.Execute(null);
        Assert.Equal(target, settings.ExportPath);
        Assert.Equal(target, _services.ExportPath);
        Assert.Contains("sandbox", settings.ExportPathNote);
        Assert.Equal("Export file saved.", settings.Message);
    }
}

/// <summary>
/// 3.1.0 release check, run inside <see cref="Version34ViewTests"/> (one WPF Application per test process): the main
/// window (Export buttons, Ctrl+E), Settings (Export file), the Save / Don't save / Cancel window and the export summary
/// load in a real window. Binding errors are caught by that test's listener.
/// </summary>
internal static class Version310Screens
{
    public static void Show(AppServices services, FakeDialogs dialogs, TempFolder tmp)
    {
        static void ShowWindow(System.Windows.Window window, Action<System.Windows.Window>? then = null)
        {
            window.Left = -10000;
            window.Top = -10000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            try
            {
                window.Show();
                Settle(window);
                then?.Invoke(window);
            }
            finally { window.Close(); }
        }

        var main = new MainViewModel(services, dialogs);
        ShowWindow(new DokkanPulse.App.MainWindow { DataContext = main, WindowState = System.Windows.WindowState.Normal }, w =>
        {
            var ctrlE = w.InputBindings.OfType<System.Windows.Input.KeyBinding>()
                .Single(k => k.Key == System.Windows.Input.Key.E && k.Modifiers == System.Windows.Input.ModifierKeys.Control);
            if (ctrlE.Command != main.ExportCommand) throw new InvalidOperationException("Ctrl+E should be Export.");
            main.ShowSettingsCommand.Execute(null);
            Settle(w);
        });

        ShowWindow(new DokkanPulse.App.Views.SaveChangesWindow("The mod X has unsaved changes (Card)."));

        var db = tmp.Combine("summary.sqlite");
        File.Copy(services.PatchDbPath, db);
        var summary = SqlExporter.Export(db, tmp.Combine("summary.sql"));
        ShowWindow(new DokkanPulse.App.Views.ExportSummaryWindow { DataContext = new ExportSummaryViewModel(summary, dialogs) });
    }

    private static void Settle(System.Windows.Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }
}
