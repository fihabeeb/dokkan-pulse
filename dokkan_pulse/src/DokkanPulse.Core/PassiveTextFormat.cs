using System.Text;
using System.Text.RegularExpressions;

namespace DokkanPulse.Core;

/// <summary>What <see cref="PassiveTextFormat.AutoFormat"/> changed.</summary>
public sealed record AutoFormatResult(string Text, int Once, int Forever, int UpG)
{
    public bool Changed => Once + Forever + UpG > 0;

    /// <summary>"2 once, 1 forever, 5 up_g" (only what changed) or "Nothing to format".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Once > 0) parts.Add($"{Once} once");
            if (Forever > 0) parts.Add($"{Forever} forever");
            if (UpG > 0) parts.Add($"{UpG} up_g");
            return parts.Count == 0 ? "Nothing to format" : string.Join(", ", parts);
        }
    }
}

/// <summary>
/// 3.0.1: the game's text markup in the passive's in-game description (<c>passive_skill_sets.itemized_description</c>).
/// Only the changes described change the text: line breaks (<c>\r\n</c> or <c>\n</c>), spaces and every other character
/// are kept exactly.
/// </summary>
public static partial class PassiveTextFormat
{
    public const string Star = "*";
    public const string Once = "{passiveImg:once}";
    public const string Forever = "{passiveImg:forever}";
    public const string UpG = "{passiveImg:up_g}";

    /// <summary>
    /// ★ Line: wraps the line the caret is on in <c>*</c> (<c>ATK +50%</c> → <c>*ATK +50%*</c>), or removes them if the
    /// line already starts and ends with <c>*</c>. An empty (or blank) line is left alone. The caret stays on the line,
    /// on the same character.
    /// </summary>
    public static (string Text, int Caret) ToggleStarLine(string text, int caretIndex)
    {
        text ??= "";
        var caret = Math.Clamp(caretIndex, 0, text.Length);
        var (start, end) = LineAt(text, caret);
        var line = text[start..end];
        if (line.Trim().Length == 0) return (text, caret);

        if (line.Length >= 2 && line.StartsWith(Star, StringComparison.Ordinal) && line.EndsWith(Star, StringComparison.Ordinal))
        {
            var inner = line[1..^1];
            var newCaret = Math.Clamp(caret - 1, start, start + inner.Length);
            return (text[..start] + inner + text[end..], newCaret);
        }
        // Wrapping: the caret moves right with the opening star; at the line's start it stays before it.
        return (text[..start] + Star + line + Star + text[end..], caret == start ? start : caret + 1);
    }

    /// <summary>The line around <paramref name="caret"/>: [start, end), without its line break (<c>\r\n</c> or <c>\n</c>).</summary>
    public static (int Start, int End) LineAt(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var end = text.IndexOf('\n', caret);
        if (end < 0) end = text.Length;
        if (end > start && text[end - 1] == '\r') end--;
        // A caret between \r and \n belongs to the line before.
        if (caret > end) caret = end;
        return (start, end);
    }

    [GeneratedRegex(@"\{passiveImg:[^}]*\}|\bperm\b", RegexOptions.CultureInvariant)]
    private static partial Regex PermOrTag();

    /// <summary>
    /// Auto format, in this order: every <c>!1</c> → <c>{passiveImg:once}</c>; every whole word <c>perm</c> (not inside
    /// another word or an existing <c>{passiveImg:…}</c> tag) → <c>{passiveImg:forever}</c>; after every <c>%</c> not already
    /// followed by <c>{passiveImg:up_g}</c>, insert it. Case-sensitive. Running it twice changes nothing the second time.
    /// </summary>
    public static AutoFormatResult AutoFormat(string text)
    {
        text ??= "";

        // 1. !1 → once
        var once = Count(text, "!1");
        if (once > 0) text = text.Replace("!1", Once, StringComparison.Ordinal);

        // 2. perm (whole word, outside tags) → forever
        var forever = 0;
        text = PermOrTag().Replace(text, m =>
        {
            if (m.Value[0] == '{') return m.Value;
            forever++;
            return Forever;
        });

        // 3. % → %{passiveImg:up_g}, unless it's already there
        var upG = 0;
        var sb = new StringBuilder(text.Length + 32);
        for (var i = 0; i < text.Length; i++)
        {
            sb.Append(text[i]);
            if (text[i] != '%') continue;
            if (string.CompareOrdinal(text, i + 1, UpG, 0, UpG.Length) == 0) continue;
            sb.Append(UpG);
            upG++;
        }
        if (upG > 0) text = sb.ToString();

        return new AutoFormatResult(text, once, forever, upG);
    }

    private static int Count(string text, string what)
    {
        var n = 0;
        for (var i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
