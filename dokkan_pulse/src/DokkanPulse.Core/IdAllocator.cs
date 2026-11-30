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
}
