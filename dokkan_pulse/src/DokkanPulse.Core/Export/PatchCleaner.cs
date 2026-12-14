using System.Text;

namespace DokkanPulse.Core.Export;

/// <summary>What <see cref="PatchCleaner.Clean"/> gives: the cleaned text and the script's warnings.</summary>
public sealed record CleanResult(string Text, IReadOnlyList<string> Warnings);

/// <summary>
/// 3.1.0: the rules of <c>patch_cleaner.py</c> as code, for an existing <c>.sql</c> (DB Browser's export). Same result
/// as the script byte for byte:
/// <list type="bullet">
/// <item>the text is read like Python's <c>read_text</c> (universal newlines: CRLF and lone CR become LF) and split like
/// <c>str.splitlines()</c> (also at U+000B, U+000C, U+001C–U+001E, U+0085, U+2028, U+2029);</item>
/// <item>blank lines (Python whitespace only) are stripped from the top and bottom;</item>
/// <item>a first line <c>BEGIN TRANSACTION;</c> / <c>BEGIN;</c> and a last line <c>COMMIT;</c> / <c>COMMIT</c> go;</item>
/// <item>the first <c>INSERT INTO</c> of every line (any case) becomes <c>INSERT OR REPLACE INTO</c> – per line, as
/// the script does (also inside text values that span lines);</item>
/// <item>lines joined with LF, plus a final LF; written as UTF-8 without BOM.</item>
/// </list>
/// The app's own export (<see cref="SqlExporter"/>) writes the cleaned format directly.
/// </summary>
public static class PatchCleaner
{
    private const string Insert = "INSERT INTO";
    private const string InsertOrReplace = "INSERT OR REPLACE INTO";

    /// <summary>Cleans a file's bytes (UTF-8) as <c>patch_cleaner.py</c> would.</summary>
    public static CleanResult Clean(byte[] utf8) => Clean(new UTF8Encoding(false, false).GetString(utf8));

    /// <summary>Cleans text as <c>patch_cleaner.py</c> would (the text as read from the file, before newline handling).</summary>
    public static CleanResult Clean(string text)
    {
        var warnings = new List<string>();
        var lines = SplitLines(text.Replace("\r\n", "\n").Replace('\r', '\n'));

        while (lines.Count > 0 && IsBlank(lines[0])) lines.RemoveAt(0);
        while (lines.Count > 0 && IsBlank(lines[^1])) lines.RemoveAt(lines.Count - 1);

        if (lines.Count > 0 && PyStrip(lines[0]).ToUpperInvariant() is "BEGIN TRANSACTION;" or "BEGIN;") lines.RemoveAt(0);
        else warnings.Add($"First line is not BEGIN TRANSACTION – skipping removal. Got: {(lines.Count > 0 ? lines[0] : "(nothing)")}");

        if (lines.Count > 0 && PyStrip(lines[^1]).ToUpperInvariant() is "COMMIT;" or "COMMIT") lines.RemoveAt(lines.Count - 1);
        else warnings.Add($"Last line is not COMMIT – skipping removal. Got: {(lines.Count > 0 ? lines[^1] : "(nothing)")}");

        for (var i = 0; i < lines.Count; i++) lines[i] = ReplaceInsert(lines[i]);
        return new CleanResult(string.Join("\n", lines) + "\n", warnings);
    }

    /// <summary>Cleans <paramref name="inputPath"/> into <paramref name="outputPath"/> (UTF-8, no BOM).</summary>
    public static CleanResult CleanFile(string inputPath, string outputPath)
    {
        var result = Clean(File.ReadAllBytes(inputPath));
        File.WriteAllBytes(outputPath, new UTF8Encoding(false).GetBytes(result.Text));
        return result;
    }

    /// <summary>The first "INSERT INTO" (any case) of the line becomes "INSERT OR REPLACE INTO"; the rest is kept.</summary>
    public static string ReplaceInsert(string line)
    {
        var at = line.IndexOf(Insert, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? line : string.Concat(line.AsSpan(0, at), InsertOrReplace, line.AsSpan(at + Insert.Length));
    }

    /// <summary>Python's str.splitlines() for text with only LF left (CR already turned into LF).</summary>
    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (!IsLineBreak(text[i])) continue;
            lines.Add(text[start..i]);
            start = i + 1;
        }
        if (start < text.Length) lines.Add(text[start..]);
        return lines;
    }

    private static bool IsLineBreak(char c) => c is '\n' or '\r' or '\v' or '\f' or (char)0x1c or (char)0x1d or (char)0x1e or (char)0x85 or (char)0x2028 or (char)0x2029;

    /// <summary>Python's str.isspace() for one character.</summary>
    private static bool IsPySpace(char c) => c is >= '\t' and <= '\r' or >= (char)0x1c and <= (char)0x1f || char.IsWhiteSpace(c);

    private static bool IsBlank(string line) => line.All(IsPySpace);

    private static string PyStrip(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && IsPySpace(s[a])) a++;
        while (b > a && IsPySpace(s[b - 1])) b--;
        return s[a..b];
    }
}
