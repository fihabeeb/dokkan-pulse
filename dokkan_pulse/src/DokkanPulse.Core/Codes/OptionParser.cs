using System.Text.RegularExpressions;

namespace DokkanPulse.Core.Codes;

/// <summary>
/// Pulls option lists out of value labels, e.g.
///   "Type (0 = AGL, 1 = TEQ, 2 = INT)"            → label "Type", 3 options
///   "1 = Less Than, 2 = Less Or Equal, 3 = Equal" → label "",     3 options
///   "0 for deck; 1 for enemy; 2 for Attacking"   → label "",     3 options
/// Splits on the "N =" markers rather than commas, because an option's text may
/// itself contain commas ("7 = AGL, TEQ or INT"). Needs at least two options.
/// </summary>
public static partial class OptionParser
{
    public sealed record Result(string Label, IReadOnlyList<CodeOption> Options);

    public static Result Parse(string text)
    {
        text = text.Trim();

        var result = TryParse(text, EqualsMarker());
        if (result != null) return result;

        result = TryParse(text, ForMarker());
        if (result != null) return result;

        return new Result(text, []);
    }

    private static Result? TryParse(string text, Regex marker)
    {
        var matches = marker.Matches(text);
        if (matches.Count < 2) return null;

        var options = new List<CodeOption>();
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var start = m.Index + m.Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : text.Length;
            var optionText = text[start..end].Trim().TrimEnd(',', ';').Trim();
            if (i == matches.Count - 1) optionText = TrimClosingParen(optionText);
            if (!long.TryParse(m.Groups["n"].Value, out var value)) return null;
            options.Add(new CodeOption(value, optionText));
        }

        // Label = whatever comes before the first option, minus an opening bracket.
        var label = text[..matches[0].Index].Trim().TrimEnd('(').Trim();
        return new Result(label, options);
    }

    /// <summary>Removes one unbalanced ")" closing the list, keeping "Rainbow" from "Rainbow)".</summary>
    private static string TrimClosingParen(string s)
    {
        if (!s.EndsWith(')')) return s;
        var opens = s.Count(c => c == '(');
        var closes = s.Count(c => c == ')');
        return closes > opens ? s[..^1].TrimEnd() : s;
    }

    // "N =" at the start, or after "(", "," or ";". Not "T1 = 0" (letter before the digit).
    [GeneratedRegex(@"(?:^|(?<=[(,;]))\s*(?<n>-?\d+)\s*=\s*")]
    private static partial Regex EqualsMarker();

    // "N for " at the start, or after "(", "," or ";".
    [GeneratedRegex(@"(?:^|(?<=[(,;]))\s*(?<n>-?\d+)\s+for\s+")]
    private static partial Regex ForMarker();
}
