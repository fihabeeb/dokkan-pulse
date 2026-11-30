using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>
/// Copies "mine 2.sqlite" to a temp folder once per test class and reads what the tests
/// need from the COPY. The real file is never opened.
/// </summary>
public sealed class PatchDbCopyFixture : IDisposable
{
    private readonly TempFolder _tmp = new();

    public PatchDbCopyFixture()
    {
        CopyPath = TestFiles.CopyOfPatchDb(_tmp);

        using var conn = Open();
        PassiveConditions = Query(conn, "SELECT id, causality_conditions FROM passive_skills ORDER BY id",
            r => (r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1)));
        PassiveIds = PassiveConditions.Select(p => p.Id).ToList();
        RelationIds = Query(conn, "SELECT id FROM passive_skill_set_relations", r => r.GetInt64(0));
        SetIds = Query(conn, "SELECT id FROM passive_skill_sets", r => r.GetInt64(0));
        CausalityIds = Query(conn, "SELECT id FROM skill_causalities", r => r.GetInt64(0));
    }

    public string CopyPath { get; }

    public IReadOnlyList<(long Id, string? Value)> PassiveConditions { get; }
    public IReadOnlyList<long> PassiveIds { get; }
    public IReadOnlyList<long> RelationIds { get; }
    public IReadOnlyList<long> SetIds { get; }
    public IReadOnlyList<long> CausalityIds { get; }

    /// <summary>Read-only connection to the copy. Pooling off so the temp file can be deleted.</summary>
    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = CopyPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        conn.Open();
        return conn;
    }

    private static List<T> Query<T>(SqliteConnection conn, string sql, Func<SqliteDataReader, T> read)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    public void Dispose() => _tmp.Dispose();
}
