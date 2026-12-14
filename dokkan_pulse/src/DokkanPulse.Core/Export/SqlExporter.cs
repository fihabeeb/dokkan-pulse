using System.Globalization;
using System.Text;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Export;

/// <summary>Rows written for one table.</summary>
public sealed record ExportedTable(string Table, long Rows);

/// <summary>What an export wrote: the file, its size, and the rows per table (only tables with rows, in file order).</summary>
public sealed record ExportSummary(string Path, long Bytes, IReadOnlyList<ExportedTable> Tables)
{
    public long TotalRows => Tables.Sum(t => t.Rows);
}

/// <summary>Why an export failed (nothing was written over the target).</summary>
public sealed class ExportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// 3.1.0 – the patches DB as the SQL file the patcher takes: what DB Browser's <i>Export → Database to SQL file</i>
/// (data only, column names kept, one row per INSERT) followed by <c>patch_cleaner.py</c> gives, written directly:
/// <c>INSERT OR REPLACE INTO "table" ("col1","col2",…) VALUES (…);</c>, one line per row; tables in sqlite_master
/// order (only those with rows; sqlite_sequence and other sqlite_ tables left out), rows in table (rowid) order;
/// values by stored type – integers bare, reals as SQLite writes them, text in single quotes with ' doubled, NULL,
/// blobs as X'…'. Every line break inside text (CRLF, lone CR or LF) becomes one LF (decided for 3.1.0; DB Browser +
/// the script would turn a stored CRLF into two). UTF-8 without BOM, LF line endings, a final newline.
/// The DB is only read, in one read transaction (a consistent snapshot); the file goes to a temp file in the target
/// folder first and replaces the target only when complete.
/// </summary>
public static class SqlExporter
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Exports <paramref name="patchDbPath"/> to <paramref name="outputPath"/>; see the class summary.</summary>
    public static ExportSummary Export(string patchDbPath, string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) throw new ExportException("Choose where to save the SQL file.");
        var target = Path.GetFullPath(outputPath);
        var folder = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(folder))
            throw new ExportException($"The folder {folder} doesn't exist. Create it, or choose another place (Settings → Export file, or Export as…).");
        if (Directory.Exists(target)) throw new ExportException($"{target} is a folder. Choose a file name, e.g. patch.sql.");
        if (string.Equals(Path.GetFullPath(patchDbPath), target, StringComparison.OrdinalIgnoreCase))
            throw new ExportException("The SQL file can't be the patches DB itself. Choose another file name.");

        var temp = Path.Combine(folder, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        List<ExportedTable> tables;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
            using (var writer = new StreamWriter(stream, Utf8, 1 << 16) { NewLine = "\n" })
            {
                tables = Write(patchDbPath, writer);
            }
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new ExportException(
                ex is UnauthorizedAccessException || File.Exists(target)
                    ? $"Couldn't write {target}: {ex.Message} If another program (e.g. the patcher or an editor) has it open, close it and export again. Nothing was changed."
                    : $"Couldn't write {target}: {ex.Message} Nothing was changed.", ex);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
        return new ExportSummary(target, new FileInfo(target).Length, tables);
    }

    /// <summary>Writes every table's rows to <paramref name="writer"/> in one read transaction.</summary>
    public static List<ExportedTable> Write(string patchDbPath, TextWriter writer)
    {
        using var conn = Sql.Open(patchDbPath, readOnly: true);
        return Sql.Guard(patchDbPath, () =>
        {
            using var tx = conn.BeginTransaction(deferred: true);
            var names = Query(conn, tx, "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY rowid", r => r.GetString(0))
                .Where(n => !n.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var written = new List<ExportedTable>();
            foreach (var table in names)
            {
                var rows = WriteTable(conn, tx, table, writer);
                if (rows > 0) written.Add(new ExportedTable(table, rows));
            }
            // A DB with no rows at all: DB Browser + the script give a single newline.
            if (written.Count == 0) writer.Write('\n');
            tx.Commit();
            return written;
        });
    }

    private static long WriteTable(SqliteConnection conn, SqliteTransaction tx, string table, TextWriter writer)
    {
        var columns = Query(conn, tx, $"SELECT name FROM pragma_table_info({Literal(table)}) ORDER BY cid", r => r.GetString(0));
        if (columns.Count == 0) return 0;
        var head = $"INSERT OR REPLACE INTO {Quote(table)} ({string.Join(",", columns.Select(Quote))}) VALUES (";
        var select = string.Join(", ", columns.Select(c =>
            $"typeof({Quote(c)}), CASE typeof({Quote(c)}) WHEN 'real' THEN CAST({Quote(c)} AS TEXT) ELSE {Quote(c)} END"));

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {select} FROM {Quote(table)}";
        using var r = cmd.ExecuteReader();
        long rows = 0;
        var line = new StringBuilder();
        while (r.Read())
        {
            line.Clear().Append(head);
            for (var i = 0; i < columns.Count; i++)
            {
                if (i > 0) line.Append(',');
                AppendValue(line, r.GetString(2 * i), r, 2 * i + 1);
            }
            line.Append(");\n");
            writer.Write(line);
            rows++;
        }
        return rows;
    }

    private static void AppendValue(StringBuilder line, string type, SqliteDataReader r, int ordinal)
    {
        switch (type)
        {
            case "null": line.Append("NULL"); break;
            case "integer": line.Append(r.GetInt64(ordinal).ToString(CultureInfo.InvariantCulture)); break;
            case "real": line.Append(r.GetString(ordinal)); break;
            case "blob": line.Append("X'").Append(Convert.ToHexString((byte[])r.GetValue(ordinal))).Append('\''); break;
            default: line.Append(TextLiteral(r.GetString(ordinal))); break;
        }
    }

    /// <summary>'text' with ' doubled and every line break (CRLF, CR, LF) as one LF.</summary>
    public static string TextLiteral(string value) =>
        "'" + value.Replace("\r\n", "\n").Replace('\r', '\n').Replace("'", "''") + "'";

    /// <summary>"name" with " doubled.</summary>
    public static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static string Literal(string s) => "'" + s.Replace("'", "''") + "'";

    private static List<T> Query<T>(SqliteConnection conn, SqliteTransaction tx, string sql, Func<SqliteDataReader, T> read)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
