using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

internal static class Sql
{
    /// <summary>The four V1 tables, checked for ID clashes in both databases.</summary>
    public static readonly string[] V1Tables =
        ["passive_skills", "passive_skill_set_relations", "passive_skill_sets", "skill_causalities"];

    /// <summary>
    /// Opens a connection. Pooling is off so the file is released as soon as the
    /// connection closes (backups, tests deleting temp copies, the user's other tools).
    /// </summary>
    public static SqliteConnection Open(string path, bool readOnly)
    {
        if (!File.Exists(path)) throw new PatchDbException($"Database not found: {path}");
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, // never creates a file
            Pooling = false,
            // While another program holds a lock, commands retry for this long, then fail.
            DefaultTimeout = LockTimeoutSeconds,
        }.ToString());
        Guard(path, conn.Open);
        return conn;
    }

    /// <summary>How long to wait for another program's lock before giving up.</summary>
    public const int LockTimeoutSeconds = 2;

    /// <summary>SQLITE_BUSY (5) or SQLITE_LOCKED (6), including extended codes.</summary>
    public static bool IsLockError(SqliteException ex) => (ex.SqliteErrorCode & 0xFF) is 5 or 6;

    /// <summary>Runs an action, turning "database is locked" into a clear message.</summary>
    public static void Guard(string path, Action action) => Guard(path, () => { action(); return 0; });

    public static T Guard<T>(string path, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (SqliteException ex) when (IsLockError(ex))
        {
            throw new DatabaseLockedException(path);
        }
    }

    public static void RequireTables(SqliteConnection conn, string label, IEnumerable<string> tables)
    {
        var missing = tables.Where(t => Scalar<long>(conn,
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $n", ("$n", t)) == 0).ToList();
        if (missing.Count > 0)
            throw new PatchDbException($"The {label} is missing table(s): {string.Join(", ", missing)}.");
    }

    public static bool TableExists(SqliteConnection conn, string table) =>
        Scalar<long>(conn, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $n", ("$n", table)) > 0;

    /// <summary>IDs in a table, or none when the table doesn't exist (e.g. a DB without the V2 tables).</summary>
    public static List<long> IdsIfExists(SqliteConnection conn, string table) =>
        TableExists(conn, table) ? Ids(conn, table) : [];

    /// <summary>The distinct whole numbers in a column (e.g. battle_params.param_no), or none when the table doesn't exist.</summary>
    public static List<long> ValuesIfExists(SqliteConnection conn, string table, string column) =>
        column == "id" ? IdsIfExists(conn, table)
        : TableExists(conn, table)
            ? Query(conn, $"SELECT DISTINCT \"{column}\" FROM \"{table}\" WHERE typeof(\"{column}\") = 'integer'", r => r.GetInt64(0))
            : [];

    public static SqliteCommand Command(SqliteConnection conn, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static int Execute(SqliteConnection conn, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(conn, sql, args);
        return Guard(conn.DataSource, cmd.ExecuteNonQuery);
    }

    public static T Scalar<T>(SqliteConnection conn, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(conn, sql, args);
        return (T)Convert.ChangeType(Guard(conn.DataSource, cmd.ExecuteScalar)!, typeof(T));
    }

    public static List<T> Query<T>(SqliteConnection conn, string sql, Func<SqliteDataReader, T> read,
        params (string, object?)[] args)
    {
        return Guard(conn.DataSource, () =>
        {
            using var cmd = Command(conn, sql, args);
            using var r = cmd.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(read(r));
            return list;
        });
    }

    public static List<long> Ids(SqliteConnection conn, string table) =>
        Query(conn, $"SELECT id FROM \"{table}\"", r => r.GetInt64(0));

    // Old rows store created_at/updated_at as plain numbers (2024), so read them as text.
    public static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i))!;
    public static string? TextOrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i));
    public static long Long(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i));
    public static long? LongOrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToInt64(r.GetValue(i));
}
