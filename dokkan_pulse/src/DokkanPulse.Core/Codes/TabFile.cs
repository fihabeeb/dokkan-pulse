using System.Text;

namespace DokkanPulse.Core.Codes;

/// <summary>
/// A codes\*.txt file kept line-by-line, with each line's own line ending, so edits
/// rewrite only the lines that changed and everything else stays byte-for-byte the same
/// (preamble, blank lines, CRLF, missing final newline, UTF-8 characters such as "…").
/// </summary>
internal sealed class TabFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly List<(string Text, string Ending)> _lines;
    private readonly bool _hasBom;

    private TabFile(string path, List<(string, string)> lines, bool hasBom)
    {
        Path = path;
        _lines = lines;
        _hasBom = hasBom;
        HeaderIndex = _lines.FindIndex(l => l.Text.Contains("ID\t", StringComparison.Ordinal));
        if (HeaderIndex < 0)
            throw new CodeFileException(path, "No header row found (expected a line containing \"ID<tab>\").");
        Header = _lines[HeaderIndex].Text.Split('\t');
    }

    public string Path { get; }
    public int HeaderIndex { get; }
    public string[] Header { get; }

    public static TabFile Load(string path)
    {
        if (!File.Exists(path)) throw new CodeFileException(path, "File not found.");

        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = Utf8NoBom.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        return new TabFile(path, SplitLines(text), hasBom);
    }

    /// <summary>Data rows after the header whose first field is a whole number.</summary>
    public IEnumerable<(int LineIndex, long Id, string[] Fields)> Rows()
    {
        for (var i = HeaderIndex + 1; i < _lines.Count; i++)
        {
            var fields = _lines[i].Text.Split('\t');
            if (long.TryParse(fields[0].Trim(), out var id))
                yield return (i, id, fields);
        }
    }

    public int? FindRow(long id) =>
        Rows().Where(r => r.Id == id).Select(r => (int?)r.LineIndex).FirstOrDefault();

    public void ReplaceRow(int lineIndex, string[] fields) =>
        _lines[lineIndex] = (string.Join('\t', fields), _lines[lineIndex].Ending);

    /// <summary>Adds a row after the last data row (or after the header if there are none).</summary>
    public void AppendRow(string[] fields)
    {
        var last = Rows().Select(r => r.LineIndex).DefaultIfEmpty(HeaderIndex).Max();
        var newline = DominantEnding();
        var (text, ending) = _lines[last];

        if (ending.Length == 0)
        {
            // Last row had no line ending (end of file): give it one; the new row becomes
            // the end of the file and keeps the file's "no final newline" style.
            _lines[last] = (text, newline);
            _lines.Insert(last + 1, (string.Join('\t', fields), ""));
        }
        else
        {
            _lines.Insert(last + 1, (string.Join('\t', fields), newline));
        }
    }

    public void RemoveRow(int lineIndex)
    {
        var wasLast = _lines[lineIndex].Ending.Length == 0;
        _lines.RemoveAt(lineIndex);
        if (wasLast && lineIndex > 0)
            _lines[lineIndex - 1] = (_lines[lineIndex - 1].Text, ""); // keep "no final newline"
    }

    /// <summary>Writes atomically (temp file, then replace) in the original encoding.</summary>
    public void Save()
    {
        var sb = new StringBuilder();
        foreach (var (text, ending) in _lines) sb.Append(text).Append(ending);

        var bytes = Utf8NoBom.GetBytes(sb.ToString());
        if (_hasBom) bytes = [0xEF, 0xBB, 0xBF, .. bytes];

        var temp = Path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, Path, overwrite: true);
    }

    private string DominantEnding()
    {
        var endings = _lines.Select(l => l.Ending).Where(e => e.Length > 0).ToList();
        return endings.Count == 0 ? "\r\n" : endings.GroupBy(e => e).OrderByDescending(g => g.Count()).First().Key;
    }

    private static List<(string, string)> SplitLines(string text)
    {
        var lines = new List<(string, string)>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                var crlf = i > start && text[i - 1] == '\r';
                lines.Add((text[start..(crlf ? i - 1 : i)], crlf ? "\r\n" : "\n"));
                start = i + 1;
            }
        }
        if (start < text.Length) lines.Add((text[start..], ""));
        return lines;
    }
}

public sealed class CodeFileException(string path, string message)
    : Exception($"{System.IO.Path.GetFileName(path)}: {message}")
{
    public string FilePath { get; } = path;
}
