using System.Globalization;
using System.Text.RegularExpressions;

namespace DokkanPulse.Core.Data;

/// <summary>An owner of own conditions inside a mod: the base or one of its forms (3.0.2).</summary>
/// <param name="Id">The base mod ID or the form ID (the condition ID scheme).</param>
/// <param name="Label">"Base 149966" / "Form 1 – SSB Gogeta 449966".</param>
public sealed record ConditionOwner(long Id, string Label, bool IsForm);

/// <summary>One row whose causality_conditions mentions a condition: "passive 1149966", "SA effect 2449966" …</summary>
public sealed record ConditionUse(string Table, long RowId)
{
    public string Text => $"{What(Table)} {RowId.ToString(CultureInfo.InvariantCulture)}";

    private static string What(string table) => table switch
    {
        "passive_skills" => "passive",
        "leader_skills" => "leader skill row",
        "specials" => "SA effect",
        "card_specials" => "SA card row",
        "active_skill_sets" => "active skill",
        _ => table,
    };
}

/// <summary>
/// Side quest 3.0.2: the base and every form of a mod can use each other's own conditions. A condition stays owned by
/// the one whose ID scheme it follows; others only reference its ID.
/// </summary>
public sealed partial class PatchDb
{
    /// <summary>
    /// The owners whose own conditions <paramref name="id"/> (a mod or one of its forms) can use: itself first, then the
    /// base and the other forms in order. Just <paramref name="id"/> when it isn't one of the app's mods.
    /// </summary>
    public IReadOnlyList<ConditionOwner> ConditionOwners(long id)
    {
        if (_mods.FindOwner(id) is not { } owner) return [new ConditionOwner(id, $"Mod {id}", false)];
        var mod = owner.Mod;
        var all = new List<ConditionOwner> { new(mod.ModId, $"Base {mod.ModId}", false) };
        var forms = mod.FormList;
        for (var i = 0; i < forms.Count; i++)
            all.Add(new ConditionOwner(forms[i].FormId, $"Form {i + 1} – {forms[i].DisplayName} {forms[i].FormId}", true));
        return [.. all.Where(o => o.Id == id), .. all.Where(o => o.Id != id)];
    }

    /// <summary>The IDs of the whole mod <paramref name="id"/> belongs to (base + forms), or just <paramref name="id"/>.</summary>
    private IReadOnlyList<long> OwnerIds(long id) => [.. ConditionOwners(id).Select(o => o.Id)];

    /// <summary>The owner (base / form of the same mod as <paramref name="modId"/>) whose scheme the condition follows, or null.</summary>
    public ConditionOwner? ConditionOwnerOf(long conditionId, long modId) =>
        ConditionOwners(modId).FirstOrDefault(o => IdAllocator.BelongsTo(conditionId, o.Id));

    /// <summary>
    /// Where each of <paramref name="conditionIds"/> is used: every row of every table with causality_conditions that
    /// mentions it (any owner, any mod), in table order then ID.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<ConditionUse>> ConditionUses(IEnumerable<long> conditionIds)
    {
        var wanted = conditionIds.ToHashSet();
        var found = wanted.ToDictionary(id => id, _ => new List<ConditionUse>());
        if (wanted.Count > 0)
        {
            using var conn = Sql.Open(Path, readOnly: true);
            foreach (var table in AllConditionTables)
            {
                if (!Sql.TableExists(conn, table)) continue;
                foreach (var (rowId, text) in Sql.Query(conn,
                             $"SELECT id, causality_conditions FROM {table} WHERE causality_conditions IS NOT NULL AND causality_conditions <> '' ORDER BY id",
                             r => (Sql.Long(r, 0), Sql.Text(r, 1))))
                foreach (var n in Regex.Matches(text, @"\d+").Select(m => long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1).Distinct())
                    if (found.TryGetValue(n, out var list)) list.Add(new ConditionUse(table, rowId));
            }
        }
        return found.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<ConditionUse>)kv.Value);
    }

    /// <summary>
    /// "the base 149966 (passive 2149966), form 449966 (SA effect 1449966)" – who the uses belong to, for a mod
    /// <paramref name="modId"/> (any of its IDs): its base / forms by ID scheme, other rows by table and ID.
    /// </summary>
    public string DescribeUses(long modId, IEnumerable<ConditionUse> uses)
    {
        var owners = ConditionOwners(modId);
        var parts = uses
            .GroupBy(u => owners.FirstOrDefault(o => u.Table == "active_skill_sets" ? u.RowId == o.Id : IdAllocator.BelongsTo(u.RowId, o.Id)))
            .OrderBy(g => g.Key == null ? int.MaxValue : owners.ToList().IndexOf(g.Key))
            .Select(g =>
            {
                var rows = g.Select(u => u.Text).ToList();
                var shown = string.Join(", ", rows.Take(3)) + (rows.Count > 3 ? $" and {rows.Count - 3} more" : "");
                if (g.Key == null) return $"{shown} (outside this mod)";
                var who = g.Key.IsForm ? $"form {g.Key.Id.ToString(CultureInfo.InvariantCulture)}" : $"the base {g.Key.Id.ToString(CultureInfo.InvariantCulture)}";
                return $"{who} ({shown})";
            })
            .ToList();
        return parts.Count == 0 ? "nothing" : string.Join("; ", parts);
    }
}
