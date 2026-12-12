using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// Every row a mod owns, by table (V1 + V2): what "Delete mod" removes. A row is the mod's when it follows
/// the mod's ID scheme AND hangs off the mod (its cards, its sets); its own conditions go only when nothing
/// left in the DB still uses them; its ultimate special only when no other active skill uses it.
/// </summary>
public sealed record ModOwnedRows(long ModId, IReadOnlyList<(string Table, long Id)> Rows, IReadOnlyList<long> KeptConditions, bool KeptUltimateSpecial)
{
    public int Count(string table) => Rows.Count(r => r.Table == table);

    /// <summary>"2 cards, 36 category rows, 2 SAs (9 effects, 4 card rows), …" for the confirmation.</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>();
            void Add(int n, string one, string? many = null) { if (n > 0) parts.Add(n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}"); }
            Add(Count("cards"), "card");
            Add(Count("card_card_categories"), "category row");
            if (Count("special_sets") > 0)
                parts.Add($"{Plural(Count("special_sets"), "SA")} ({Plural(Count("specials"), "effect")}, {Plural(Count("card_specials"), "card row")})");
            if (Count("leader_skill_sets") > 0) parts.Add($"the leader skill ({Plural(Count("leader_skills"), "row")})");
            if (Count("active_skill_sets") > 0)
                parts.Add($"the active skill ({Plural(Count("active_skills"), "effect")}, {Plural(Count("card_active_skills"), "card row")})");
            Add(Count("ultimate_specials"), "own ultimate special");
            if (Count(PatchDb.BattleParamsTable) > 0) parts.Add($"its transformation's {Plural(Count(PatchDb.BattleParamsTable), "battle param")}");
            if (Count(PatchDb.IdentityTable) > 0)
                parts.Add(Count(PatchDb.IdentitySetTable) == 0 ? "its own card identity"
                    : $"its own card identity ({Plural(Count(PatchDb.IdentitySetTable), "set relation")})");
            parts.Add($"the passive set ({Plural(Count("passive_skills"), "passive row")}, {Plural(Count("passive_skill_set_relations"), "relation")})");
            Add(Count("skill_causalities"), "own condition");
            return string.Join(", ", parts);
        }
    }

    private static string Plural(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";
}

/// <summary>V2.8: deleting a whole mod.</summary>
public sealed partial class PatchDb
{
    /// <summary>The rows "Delete mod" would remove (nothing is changed).</summary>
    public ModOwnedRows GetOwnedRows(long modId)
    {
        RequireDeletableMod(modId);
        using var conn = Sql.Open(Path, readOnly: true);
        return OwnedRows(conn, modId);
    }

    /// <summary>
    /// Deletes the mod: every row it owns in the V1 and V2 tables, in one save (backup first, one transaction),
    /// then its mods.json entry. Rows not owned by the mod and built-in conditions are never touched.
    /// </summary>
    public ModOwnedRows DeleteMod(long modId)
    {
        RequireDeletableMod(modId);
        ModOwnedRows owned = null!;
        Save(conn =>
        {
            owned = OwnedRows(conn, modId);
            foreach (var (table, id) in owned.Rows)
                Sql.Execute(conn, $"DELETE FROM \"{table}\" WHERE id = $id", ("$id", id));
        });

        try
        {
            _mods.Remove(modId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            throw new PatchDbException(
                $"The mod's rows were deleted, but mods.json couldn't be updated ({ex.Message}), so it still lists mod {modId}. " +
                $"Restore the backup {LastBackupPath} to undo, or remove the mod from mods.json by hand.");
        }
        return owned;
    }

    /// <summary>
    /// A mod without forms. Deleting a form, or a mod with its forms, comes in V3.4; until then both are refused,
    /// so a form's rows are never left without their mod (or the reverse).
    /// </summary>
    private void RequireDeletableMod(long modId)
    {
        var mod = RequireBaseMod(modId);
        if (mod.HasForms)
            throw new PatchDbException($"Mod {modId} has forms. Deleting a mod with forms (or a form) comes in the next version (V3.4); nothing was changed.");
    }

    private ModOwnedRows OwnedRows(SqliteConnection conn, long modId)
    {
        var rows = new List<(string, long)>();
        long c0 = IdAllocator.BaseCardId(modId), c1 = IdAllocator.AwakenedCardId(modId);
        bool Own(long id) => IdAllocator.BelongsTo(id, modId);

        List<long> Ids(string table, string where, params (string, object?)[] args) =>
            Sql.TableExists(conn, table)
                ? Sql.Query(conn, $"SELECT id FROM \"{table}\" WHERE {where}", r => Sql.Long(r, 0), args)
                : [];
        void AddAll(string table, IEnumerable<long> ids) => rows.AddRange(ids.Distinct().Order().Select(id => (table, id)));

        // Cards and what hangs off them.
        var cards = Ids("cards", "id IN ($a, $b)", ("$a", c0), ("$b", c1));
        AddAll("cards", cards);
        AddAll("card_card_categories", Ids("card_card_categories", "card_id IN ($a, $b)", ("$a", c0), ("$b", c1)).Where(Own));

        // Super Attacks: the mod's sets (its scheme), their effects, and the card rows on its cards.
        var setIds = Ids("special_sets", "1 = 1").Where(Own).ToHashSet();
        var cardSpecials = Sql.TableExists(conn, "card_specials")
            ? Sql.Query(conn, "SELECT id, card_id, special_set_id FROM card_specials",
                r => (Id: Sql.Long(r, 0), Card: Sql.Long(r, 1), Set: Sql.Long(r, 2)))
            : [];
        AddAll("special_sets", setIds);
        AddAll("specials", Sql.TableExists(conn, "specials")
            ? Sql.Query(conn, "SELECT id, special_set_id FROM specials", r => (Id: Sql.Long(r, 0), Set: Sql.Long(r, 1)))
                .Where(s => Own(s.Id) && setIds.Contains(s.Set)).Select(s => s.Id)
            : []);
        AddAll("card_specials", cardSpecials.Where(r => Own(r.Id) && (r.Card == c0 || r.Card == c1 || setIds.Contains(r.Set))).Select(r => r.Id));

        // Leader skill (set id = mod ID).
        AddAll("leader_skill_sets", Ids("leader_skill_sets", "id = $m", ("$m", modId)));
        AddAll("leader_skills", Ids("leader_skills", "leader_skill_set_id = $m", ("$m", modId)).Where(Own));

        // Active skill (set id = mod ID), its card row, and its own ultimate special unless another active uses it.
        AddAll("active_skill_sets", Ids("active_skill_sets", "id = $m", ("$m", modId)));
        AddAll("active_skills", Ids("active_skills", "active_skill_set_id = $m", ("$m", modId)).Where(Own));
        AddAll("card_active_skills", Ids("card_active_skills", "active_skill_set_id = $m", ("$m", modId)).Where(Own));
        var keptUltimate = false;
        if (Ids("ultimate_specials", "id = $m", ("$m", modId)).Count > 0)
        {
            var others = Sql.TableExists(conn, "active_skill_sets")
                ? Sql.Scalar<long>(conn, "SELECT count(*) FROM active_skill_sets WHERE ultimate_special_id = $m AND id <> $m", ("$m", modId))
                : 0;
            if (others == 0) rows.Add(("ultimate_specials", modId));
            else keptUltimate = true;
        }

        // Its transformation's own battle params (param_no = mod ID, ids in its prefix scheme; V3.3).
        AddAll(BattleParamsTable, Ids(BattleParamsTable, "param_no = $m", ("$m", modId)).Where(Own));

        // Its own card identity (id = mod ID, V3.2) and that identity's set relations (its prefix scheme); never anyone else's.
        AddAll(IdentityTable, Ids(IdentityTable, "id = $m", ("$m", modId)));
        AddAll(IdentitySetTable, Ids(IdentitySetTable, "card_unique_info_id = $m", ("$m", modId)).Where(Own));

        // Passive set, its rows and relations.
        AddAll("passive_skill_sets", Ids("passive_skill_sets", "id = $m", ("$m", modId)));
        var relations = Sql.Query(conn, "SELECT id, passive_skill_id FROM passive_skill_set_relations WHERE passive_skill_set_id = $m",
            r => (Id: Sql.Long(r, 0), Passive: Sql.Long(r, 1)), ("$m", modId));
        AddAll("passive_skill_set_relations", relations.Where(r => Own(r.Id)).Select(r => r.Id));
        AddAll("passive_skills", relations.Where(r => Own(r.Passive)).Select(r => r.Passive)
            .Where(id => Sql.Scalar<long>(conn, "SELECT count(*) FROM passive_skills WHERE id = $id", ("$id", id)) > 0));

        // Own conditions (never built-in ones): deleted unless a row that stays still mentions them.
        var deleting = rows.ToHashSet();
        var stillUsed = new HashSet<long>();
        foreach (var table in ConditionTables)
        {
            if (!Sql.TableExists(conn, table)) continue;
            foreach (var (id, text) in Sql.Query(conn,
                         $"SELECT id, causality_conditions FROM {table} WHERE causality_conditions IS NOT NULL AND causality_conditions <> ''",
                         r => (Sql.Long(r, 0), Sql.Text(r, 1))))
            {
                if (deleting.Contains((table, id))) continue;
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\d+"))
                    if (long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) stillUsed.Add(n);
            }
        }
        var own = Ids("skill_causalities", "1 = 1").Where(id => Own(id) && !_game.HasCausality(id)).ToList();
        AddAll("skill_causalities", own.Where(id => !stillUsed.Contains(id)));

        return new ModOwnedRows(modId, rows, own.Where(stillUsed.Contains).Order().ToList(), keptUltimate);
    }
}
