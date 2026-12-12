using System.Globalization;

namespace DokkanPulse.Core;

/// <summary>
/// Mod-ID-based IDs, used for both passive_skills rows and skill_causalities rows
/// (each with its own counter):
///   row 0 = 123456, row 1 = 1123456, row 2 = 2123456, … row 10 = 10123456.
/// </summary>
public static class IdAllocator
{
    public const long MinModId = 100_000;
    public const long MaxModId = 999_999;

    /// <summary>New mod IDs must be exactly 6 digits (no leading zero).</summary>
    public static bool IsValidNewModId(long modId) => modId is >= MinModId and <= MaxModId;

    /// <summary>Parses typed mod ID text. Returns an error message, or null if it's a valid 6-digit ID.</summary>
    public static string? ValidateNewModId(string? text, out long modId)
    {
        modId = 0;
        var t = (text ?? "").Trim();
        if (t.Length == 0) return "Enter a mod ID.";
        if (!t.All(char.IsAsciiDigit)) return "The mod ID must be digits only.";
        if (t.Length != 6) return $"The mod ID must be 6 digits (got {t.Length}).";
        if (t[0] == '0') return "The mod ID can't start with 0.";
        modId = long.Parse(t, CultureInfo.InvariantCulture);
        return null;
    }

    /// <summary>The ID of row <paramref name="index"/> (0-based) of a mod.</summary>
    public static long IdFor(long modId, int index)
    {
        if (modId <= 0) throw new ArgumentOutOfRangeException(nameof(modId));
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        if (index == 0) return modId;

        var text = index.ToString(CultureInfo.InvariantCulture) + modId.ToString(CultureInfo.InvariantCulture);
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new OverflowException($"Row {index} of mod {modId} doesn't fit in an ID.");
    }

    /// <summary>
    /// If <paramref name="id"/> follows mod <paramref name="modId"/>'s pattern, gives its row index.
    /// 137942 → 0, 1137942 → 1, 17137942 → 17. 77793057 is not a row of 137942.
    /// </summary>
    public static bool TryGetIndex(long id, long modId, out int index)
    {
        index = -1;
        if (id <= 0 || modId <= 0) return false;
        if (id == modId) { index = 0; return true; }

        var s = id.ToString(CultureInfo.InvariantCulture);
        var m = modId.ToString(CultureInfo.InvariantCulture);
        if (s.Length <= m.Length || !s.EndsWith(m, StringComparison.Ordinal)) return false;

        var prefix = s[..^m.Length];
        if (prefix[0] == '0') return false; // e.g. 10137942 is row 10, never row "0"
        return int.TryParse(prefix, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index > 0;
    }

    public static bool BelongsTo(long id, long modId) => TryGetIndex(id, modId, out _);

    /// <summary>
    /// Next free row index: one after the highest existing row of the mod (gaps left by
    /// deleted rows are not reused, so an ID never points to something different later).
    /// </summary>
    public static int NextIndex(IEnumerable<long> existingIds, long modId)
    {
        var max = -1;
        foreach (var id in existingIds)
            if (TryGetIndex(id, modId, out var i) && i > max) max = i;
        return max + 1;
    }

    public static long NextId(IEnumerable<long> existingIds, long modId) =>
        IdFor(modId, NextIndex(existingIds, modId));

    /// <summary>
    /// Existing IDs that already follow <paramref name="modId"/>'s pattern. A new mod must have none,
    /// otherwise its rows would collide with them — e.g. new mod 793057's row 7 would be 7793057,
    /// which is already an old 7-digit mod.
    /// </summary>
    public static IReadOnlyList<long> Conflicts(long modId, IEnumerable<long> existingIds) =>
        existingIds.Where(id => BelongsTo(id, modId)).Distinct().Order().ToList();

    // =====================================================================
    // V2: cards and the other character tables
    // =====================================================================

    /// <summary>The base card (ends in 0): mod ID × 10, e.g. 154976 → 1549760.</summary>
    public static long BaseCardId(long modId) => CardId(modId, awakened: false);

    /// <summary>The awakened card (ends in 1): mod ID × 10 + 1, e.g. 154976 → 1549761.</summary>
    public static long AwakenedCardId(long modId) => CardId(modId, awakened: true);

    public static long CardId(long modId, bool awakened)
    {
        if (modId <= 0) throw new ArgumentOutOfRangeException(nameof(modId));
        return checked(modId * 10 + (awakened ? 1 : 0));
    }

    /// <summary>
    /// How each table numbers a mod's rows. Prefix: modID, 1modID, 2modID … (each table its own
    /// counter, see <see cref="NextId"/>). Card: modID×10 and modID×10+1. ModId: just the mod ID.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IdScheme> Schemes = new Dictionary<string, IdScheme>
    {
        // V1
        ["passive_skills"] = IdScheme.Prefix,
        ["passive_skill_set_relations"] = IdScheme.Prefix,
        ["passive_skill_sets"] = IdScheme.Prefix,
        ["skill_causalities"] = IdScheme.Prefix,
        // V2
        ["cards"] = IdScheme.Card,
        ["card_card_categories"] = IdScheme.Prefix,
        ["card_specials"] = IdScheme.Prefix,
        ["special_sets"] = IdScheme.Prefix,
        ["specials"] = IdScheme.Prefix,
        ["leader_skill_sets"] = IdScheme.ModId,
        ["leader_skills"] = IdScheme.Prefix,
        ["active_skill_sets"] = IdScheme.ModId,
        ["active_skills"] = IdScheme.Prefix,
        ["card_active_skills"] = IdScheme.Prefix,
        // V3: a form's (or mod's) own rows in these tables must not overwrite anything either
        ["battle_params"] = IdScheme.Prefix,
        ["card_unique_infos"] = IdScheme.ModId,
        ["card_unique_info_set_relations"] = IdScheme.Prefix,
    };

    /// <summary>
    /// Columns other than <c>id</c> that hold a mod's ID (V3): <c>battle_params.param_no</c> = the transforming
    /// form's mod ID. Checked like the tables in <see cref="Schemes"/>.
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Column, IdScheme Scheme)> OtherIdColumns =
    [
        ("battle_params", "param_no", IdScheme.ModId),
    ];

    /// <summary>The label of a checked column in clash messages: the table, or "table.column" when it isn't the id.</summary>
    public static string ColumnLabel(string table, string column) => column == "id" ? table : $"{table}.{column}";

    /// <summary>Every (table, column, scheme) a new mod or form ID is checked against: the ids of <see cref="Schemes"/>, then <see cref="OtherIdColumns"/>.</summary>
    public static IEnumerable<(string Table, string Column, IdScheme Scheme)> CheckedColumns =>
        Schemes.Select(kv => (kv.Key, "id", kv.Value)).Concat(OtherIdColumns);

    /// <summary>The V2 character tables, in the order they're checked.</summary>
    public static readonly IReadOnlyList<string> V2Tables =
    [
        "cards", "card_card_categories", "card_specials", "special_sets", "specials",
        "leader_skill_sets", "leader_skills", "active_skill_sets", "active_skills", "card_active_skills",
    ];

    /// <summary>
    /// The one 6-digit mod ID an existing row would clash with, or null if it can't clash with any.
    /// Prefix: the ID itself if 6 digits, else its last 6 digits (2100000 → 100000). Card: the ID ÷ 10
    /// when it ends in 0 or 1 (1003911 → 100391). ModId: the ID itself if 6 digits.
    /// </summary>
    public static long? BlockedModId(IdScheme scheme, long id)
    {
        long candidate;
        switch (scheme)
        {
            case IdScheme.Prefix:
                if (id < MinModId) return null;
                candidate = id % 1_000_000;
                break;
            case IdScheme.Card:
                if (id % 10 > 1) return null;
                candidate = id / 10;
                break;
            default:
                candidate = id;
                break;
        }
        return IsValidNewModId(candidate) ? candidate : null;
    }

    /// <summary>True if mod <paramref name="modId"/>'s rows in a table using <paramref name="scheme"/> would include <paramref name="id"/>.</summary>
    public static bool Clashes(IdScheme scheme, long id, long modId) => BlockedModId(scheme, id) == modId;

    // =====================================================================
    // V3: form IDs
    // =====================================================================

    public const long MinFormId = 400_000;
    public const long MaxFormId = 499_999;
    public const long FormStep = 10_000;

    /// <summary>A form mod ID: 6 digits starting with 4.</summary>
    public static bool IsValidFormId(long id) => id is >= MinFormId and <= MaxFormId;

    /// <summary>Parses typed form ID text: a valid 6-digit mod ID that starts with 4. Returns an error message, or null.</summary>
    public static string? ValidateFormId(string? text, out long formId)
    {
        if (ValidateNewModId(text, out formId) is { } error) return error.Replace("mod ID", "form ID");
        if (!IsValidFormId(formId)) return "A form ID must start with 4 (form cards start with 4).";
        return null;
    }

    /// <summary>
    /// Where form ID suggestions start: after the last form, +10,000 (449966 → 459966); for Form 1 the mod ID
    /// with its first digit changed to 4 (149966 → 449966), or +10,000 when the mod ID already starts with 4.
    /// </summary>
    public static long FirstFormSuggestion(long modId, long? lastFormId)
    {
        if (lastFormId is { } last) return last + FormStep;
        return IsValidFormId(modId) ? modId + FormStep : MinFormId + modId % 100_000;
    }

    /// <summary>
    /// Form IDs to try, in order: <paramref name="start"/>, +10,000 … while they still start with 4, then the same
    /// last four digits from 40xxxx up to just before <paramref name="start"/>, then every other 4xxxxx ID upward.
    /// </summary>
    public static IEnumerable<long> FormCandidates(long start)
    {
        var seen = new HashSet<long>();
        var tail = ((start % FormStep) + FormStep) % FormStep;
        for (var id = start; id <= MaxFormId; id += FormStep)
            if (IsValidFormId(id) && seen.Add(id)) yield return id;
        for (var id = MinFormId + tail; id <= MaxFormId && id < start; id += FormStep)
            if (seen.Add(id)) yield return id;
        var from = IsValidFormId(start) ? start : MinFormId;
        for (var id = from; id <= MaxFormId; id++) if (seen.Add(id)) yield return id;
        for (var id = MinFormId; id < from; id++) if (seen.Add(id)) yield return id;
    }
}

/// <summary>How a table numbers a mod's rows (see <see cref="IdAllocator.Schemes"/>).</summary>
public enum IdScheme
{
    /// <summary>modID, 1modID, 2modID … (row index as a prefix).</summary>
    Prefix,
    /// <summary>modID×10 (base card) and modID×10+1 (awakened card).</summary>
    Card,
    /// <summary>The mod ID only (leader_skill_sets, active_skill_sets).</summary>
    ModId,
}
