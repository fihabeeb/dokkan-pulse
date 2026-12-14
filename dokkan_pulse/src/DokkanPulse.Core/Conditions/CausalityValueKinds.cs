namespace DokkanPulse.Core.Conditions;

/// <summary>What a skill_causalities value (cau_val1/2/3) holds, beyond a plain number.</summary>
public enum CausalityValueKind
{
    /// <summary>A plain number (the default).</summary>
    Number,

    /// <summary>A card category ID (card_categories.id in the game DB).</summary>
    Category,
}

/// <summary>
/// Side quest 3.0.2: which value of which causality type is a <see cref="CausalityValueKind.Category"/> (and later other
/// kinds, e.g. an element bitset or a card_unique_info_set relation). One row per value; a row can depend on cau_val1
/// (type 67: cau_val2 is a category only when cau_val1 = 0). Add a row here to give another type a category picker.
/// </summary>
public static class CausalityValueKinds
{
    /// <summary>
    /// One rule: value <paramref name="Value"/> (1–3) of <paramref name="CausalityType"/> is <paramref name="Kind"/>,
    /// only while cau_val<paramref name="WhenValue"/> = <paramref name="WhenEquals"/> when a condition is given.
    /// </summary>
    public sealed record Rule(long CausalityType, int Value, CausalityValueKind Kind, int? WhenValue = null, long WhenEquals = 0);

    /// <summary>The table (from causality conditions.txt).</summary>
    public static IReadOnlyList<Rule> Rules { get; } =
    [
        // 34 isOverTeamCategoryNum: cau_val1 = deck / enemy / attacking this turn, cau_val2 = category, cau_val3 = amount.
        new(34, 2, CausalityValueKind.Category),
        // 45 isContainsCardByCategoryAndUniqueInfo: cau_val2 = category, cau_val3 = card_unique_info_set relation.
        new(45, 2, CausalityValueKind.Category),
        // 67 isAllTeamMembersHasCondition: cau_val1 0 = category, 1 = name set, 2 = element bitset; cau_val2 = that ID.
        new(67, 2, CausalityValueKind.Category, WhenValue: 1, WhenEquals: 0),
    ];

    /// <summary>What value <paramref name="value"/> (1–3) of a condition with these values holds.</summary>
    public static CausalityValueKind KindOf(long causalityType, int value, long val1 = 0, long val2 = 0, long val3 = 0)
    {
        long[] values = [val1, val2, val3];
        foreach (var r in Rules)
        {
            if (r.CausalityType != causalityType || r.Value != value) continue;
            if (r.WhenValue is int w && (w < 1 || w > 3 || values[w - 1] != r.WhenEquals)) continue;
            return r.Kind;
        }
        return CausalityValueKind.Number;
    }

    /// <summary>True when value <paramref name="value"/> of the type can be <paramref name="kind"/> (whatever the other values are).</summary>
    public static bool CanBe(long causalityType, int value, CausalityValueKind kind) =>
        Rules.Any(r => r.CausalityType == causalityType && r.Value == value && r.Kind == kind);

    /// <summary>The causality types with a value of <paramref name="kind"/> (e.g. every type with a category).</summary>
    public static IReadOnlyList<long> TypesWith(CausalityValueKind kind) =>
        [.. Rules.Where(r => r.Kind == kind).Select(r => r.CausalityType).Distinct().Order()];

    /// <summary>What the field holds, for the details panel.</summary>
    public static string Explain(CausalityValueKind kind) => kind switch
    {
        CausalityValueKind.Category => "Category ID – the category the cards must have",
        _ => "",
    };
}
