using System.Text.RegularExpressions;

namespace DokkanPulse.Core.Codes;

/// <summary>The five game-defined code lists the app shows as dropdowns.</summary>
public enum CodeKind
{
    ExecTiming,
    Efficacy,
    Target,
    CalcOption,
    Causality,
    /// <summary>Card elements (cards.element), from elements.txt (V2).</summary>
    Element,
}

/// <summary>One "N = meaning" choice listed inside a value label, e.g. "0 = AGL".</summary>
public sealed record CodeOption(long Value, string Text)
{
    public string Display => $"{Value} = {Text}";
}

/// <summary>
/// What one value field means for a code: eff_value1/2/3/efficacy_values for an
/// efficacy type, or cau_val1/2/3 for a causality type.
/// </summary>
public sealed record ValueField(string Column, string Text)
{
    private static readonly HashSet<string> UnusedMarkers =
        new(StringComparer.OrdinalIgnoreCase) { "", "0", "-", "leave all 0" };

    /// <summary>False when the file leaves it blank, "0", "-" or "Leave all 0".</summary>
    public bool IsUsed => !UnusedMarkers.Contains(Text.Trim());

    /// <summary>The form label: the text before any option list, or "not used".</summary>
    public string Label => !IsUsed ? "not used" : OptionParser.Parse(Text).Label;

    /// <summary>Choices listed in the text, e.g. Type (0 = AGL, 1 = TEQ, …). Empty if none.</summary>
    public IReadOnlyList<CodeOption> Options => IsUsed ? OptionParser.Parse(Text).Options : [];
}

/// <summary>One code from a codes\*.txt file, e.g. efficacy 78 – Guard Against All Attacks.</summary>
public sealed partial record CodeEntry : IPickItem
{
    public required CodeKind Kind { get; init; }
    public required long Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public string Notes { get; init; } = "";

    /// <summary>Causality only: the game's internal name, e.g. isOverHpRate.</summary>
    public string Identifier { get; init; } = "";

    /// <summary>Efficacy: eff_value1, eff_value2, eff_value3, efficacy_values. Causality: cau_val1..3. Others: empty.</summary>
    public IReadOnlyList<ValueField> Values { get; init; } = [];

    /// <summary>True for entries the app adds that aren't in the file (target_type 0 – None).</summary>
    public bool IsSynthetic { get; init; }

    /// <summary>Text shown in dropdowns, e.g. "78 – Guard Against All Attacks".</summary>
    public string Display => $"{Id} – {Name}";

    /// <summary>
    /// One line describing the code, for the dropdown: the description, or the notes when there's
    /// none (exec timing / target keep their description there). Line breaks become spaces; "" if neither.
    /// </summary>
    public string Summary
    {
        get
        {
            var text = Description.Length > 0 ? Description : Notes;
            return string.Join(' ', text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
    }

    /// <summary>
    /// Marked unused/obsolete in the file (e.g. "Does not exist anymore", "Completely unused").
    /// Shown greyed out. Typing "obsolete" into a code's notes also marks it.
    /// </summary>
    public bool IsObsolete =>
        ObsoleteRegex().IsMatch(Notes) || ObsoleteRegex().IsMatch(Description) || ObsoleteRegex().IsMatch(Name);

    /// <summary>Same text in every field the file stores (Values compared by content).</summary>
    public bool SameContent(CodeEntry? other) =>
        other is not null && Kind == other.Kind && Id == other.Id && Name == other.Name &&
        Description == other.Description && Notes == other.Notes && Identifier == other.Identifier &&
        Values.Select(v => (v.Column, v.Text)).SequenceEqual(other.Values.Select(v => (v.Column, v.Text)));

    public ValueField? Value(string column) =>
        Values.FirstOrDefault(v => string.Equals(v.Column, column, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"does not exist anymore|no longer exists|completely unused|\bobsolete\b|\bdeprecated\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ObsoleteRegex();
}
