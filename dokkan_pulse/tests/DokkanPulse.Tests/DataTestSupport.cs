using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>
/// The real game DB, opened READ-ONLY once for all data tests (it's 100 MB; GameReference
/// never writes). Records its size and timestamp so a test can confirm it wasn't modified.
/// </summary>
public sealed class GameDbFixture
{
    public GameDbFixture()
    {
        GamePath = TestFiles.RealPaths.DefaultGameDb;
        Before = (new FileInfo(GamePath).Length, File.GetLastWriteTimeUtc(GamePath));
        Codes = CodeLibrary.Load(TestFiles.RealCodesFolder);
        Game = new GameReference(GamePath, Codes);
    }

    public string GamePath { get; }
    public (long Length, DateTime Written) Before { get; }
    public CodeLibrary Codes { get; }
    public GameReference Game { get; }
}

[CollectionDefinition(Name)]
public sealed class GameDbCollection : ICollectionFixture<GameDbFixture>
{
    public const string Name = "Game DB";
}

/// <summary>
/// One test's world: a fresh COPY of mine 2.sqlite, its own app_data\mods.json and backups
/// folder in a temp folder, and a fixed clock.
/// </summary>
public sealed class PatchDbEnv : IDisposable
{
    private readonly TempFolder _tmp = new();

    public PatchDbEnv(GameReference game, int keepBackups = 20)
    {
        PatchPath = TestFiles.CopyOfPatchDb(_tmp);
        Clock = new FixedClock(new DateTime(2026, 11, 30, 17, 9, 0));
        Mods = new ModStore(_tmp.Combine("app_data", "mods.json"));
        BackupsFolder = _tmp.Combine("backups");
        Backups = new BackupService(BackupsFolder, keepBackups, Clock);
        Db = new PatchDb(PatchPath, game, Mods, Backups, Clock);
    }

    public string PatchPath { get; }
    public FixedClock Clock { get; }
    public ModStore Mods { get; }
    public string BackupsFolder { get; }
    public BackupService Backups { get; }
    public PatchDb Db { get; }

    public void Tick(int seconds = 1) => Clock.Now = Clock.Now.AddSeconds(seconds);

    public SqliteConnection Open(string? path = null)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path ?? PatchPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        conn.Open();
        return conn;
    }

    public long Count(string sql, string? path = null)
    {
        using var conn = Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public object? Scalar(string sql)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    public void Execute(string sql)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Dispose() => _tmp.Dispose();
}
