using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// Every row a mod (or form) owns, by table: what "Delete mod" / "Delete form" removes. A row is the mod's when it
/// follows the mod's ID scheme AND hangs off the mod (its cards, its sets); its own conditions go only when nothing
/// left in the DB still uses them; its ultimate special only when no active skill that stays uses it.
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
            if (Count("passive_skill_sets") > 0)
                parts.Add($"the passive set ({Plural(Count("passive_skills"), "passive row")}, {Plural(Count("passive_skill_set_relations"), "relation")})");
            Add(Count("skill_causalities"), "own condition");
            return string.Join(", ", parts);
        }
    }

    private static string Plural(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";
}

/// <summary>
/// What a delete removes (V3.4): <see cref="All"/> (every row, deleted in one save), the rows of each owner (the mod
/// and / or its forms, for the question), the transformations of others that point to a deleted form (their 103 row and
/// own battle params), the forms kept whose "transforms from" is cleared, and 103 rows outside the mod that point to a
/// deleted card (warned about, never changed).
/// </summary>
public sealed record DeletionPlan(
    ModInfo Mod,
    IReadOnlyList<long> Ids,
    ModOwnedRows All,
    IReadOnlyList<ModOwnedRows> ByOwner,
    IReadOnlyList<string> PointingTransformations,
    IReadOnlyList<FormInfo> KeptForms,
    IReadOnlyList<string> OutsideReferences);

/// <summary>V2.8 / V3.4: deleting a whole mod (with its forms) or one form.</summary>
public sealed partial class PatchDb
{
    // ------------------------------------------------------------------ Delete mod

    /// <summary>The rows "Delete mod" would remove (nothing is changed): the base mod and all its forms.</summary>
    public ModOwnedRows GetOwnedRows(long modId) => PlanModDeletion(modId).All;

    /// <summary>What "Delete mod" would remove, by owner, with the warnings for the question (nothing is changed).</summary>
    public DeletionPlan PlanModDeletion(long modId)
    {
        var mod = RequireBaseMod(modId);
        using var conn = Sql.Open(Path, readOnly: true);
        return PlanDeletion(conn, mod, [mod.ModId, .. mod.FormList.Select(f => f.FormId)]);
    }

    /// <summary>
    /// Deletes the mod and all its forms: every row they own, in one save (backup first, one transaction), then the mod's
    /// mods.json entry. Rows not owned by the mod and built-in conditions are never touched.
    /// </summary>
    public ModOwnedRows DeleteMod(long modId)
    {
        var mod = RequireBaseMod(modId);
        DeletionPlan plan = null!;
        Save(conn =>
        {
            plan = PlanDeletion(conn, mod, [mod.ModId, .. mod.FormList.Select(f => f.FormId)]);
            DeleteRows(conn, plan.All.Rows);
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
        return plan.All;
    }

    // ------------------------------------------------------------------ Delete form

    /// <summary>What "Delete form" would remove (nothing is changed).</summary>
    public DeletionPlan PlanFormDeletion(long formId)
    {
        var owner = RequireMod(formId);
        if (!owner.IsForm) throw new PatchDbException($"{formId} is the base mod: use Delete mod.");
        using var conn = Sql.Open(Path, readOnly: true);
        return PlanDeletion(conn, owner.Mod, [formId]);
    }

    /// <summary>
    /// Deletes one form: its own rows, the transformations of the base / other forms that point to it (103 row + their
    /// own battle params), and its mods.json entry; forms that transformed from it are kept with "transforms from"
    /// cleared. One save, backup first. Nothing else is touched.
    /// </summary>
    public DeletionPlan DeleteForm(long formId)
    {
        var owner = RequireMod(formId);
        if (!owner.IsForm) throw new PatchDbException($"{formId} is the base mod: use Delete mod.");
        DeletionPlan plan = null!;
        Save(conn =>
        {
            plan = PlanDeletion(conn, owner.Mod, [formId]);
            DeleteRows(conn, plan.All.Rows);
        });
        try
        {
            _mods.RemoveForm(owner.Mod.ModId, formId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            throw new PatchDbException(
                $"The form's rows were deleted, but mods.json couldn't be updated ({ex.Message}), so it still lists form {formId}. " +
                $"Restore the backup {LastBackupPath} to undo.");
        }
        return plan;
    }

    private static void DeleteRows(SqliteConnection conn, IEnumerable<(string Table, long Id)> rows)
    {
        foreach (var (table, id) in rows)
            Sql.Execute(conn, $"DELETE FROM \"{table}\" WHERE id = $id", ("$id", id));
    }

    // ------------------------------------------------------------------ the plan

    /// <summary>
    /// The rows of <paramref name="ids"/> (the mod and / or forms being deleted), the 103 rows (+ own params) of the mod's
    /// other IDs that point to a deleted form, kept forms whose "transforms from" goes, and outside references.
    /// </summary>
    private DeletionPlan PlanDeletion(SqliteConnection conn, ModInfo mod, IReadOnlyList<long> ids)
    {
        var deletingSets = ids.ToHashSet();
        var byOwner = new List<(long Id, List<(string, long)> Rows, bool KeptUltimate)>();
        foreach (var id in ids)
        {
            var (rows, keptUltimate) = OwnRows(conn, id, deletingSets);
            byOwner.Add((id, rows, keptUltimate));
        }

        // Transformations of the mod's other IDs (the base / other forms that stay) that point to a deleted form's cards.
        var deletedCards = ids.SelectMany(id => new[] { IdAllocator.BaseCardId(id), IdAllocator.AwakenedCardId(id) }).ToHashSet();
        var modIds = new[] { mod.ModId }.Concat(mod.FormList.Select(f => f.FormId)).ToHashSet();
        var transformations = Sql.TableExists(conn, "active_skills")
            ? Sql.Query(conn, "SELECT id, active_skill_set_id, eff_val1, eff_val3 FROM active_skills WHERE efficacy_type = $t",
                r => (Id: Sql.Long(r, 0), Set: Sql.Long(r, 1), Target: Sql.Long(r, 2), Param: Sql.Long(r, 3)), ("$t", Transformation))
            : [];
        var pointingRows = new List<(string, long)>();
        var pointingText = new List<string>();
        var outside = new List<string>();
        foreach (var t in transformations.Where(t => deletedCards.Contains(t.Target) && !deletingSets.Contains(t.Set)))
        {
            if (!modIds.Contains(t.Set))
            {
                outside.Add($"Active skill {t.Set} (not part of this mod) has a transformation (active_skills {t.Id}) into card {t.Target}; it's left as it is.");
                continue;
            }
            pointingRows.Add(("active_skills", t.Id));
            var ownParams = t.Param == t.Set
                ? Sql.Query(conn, $"SELECT id FROM {BattleParamsTable} WHERE param_no = $p", r => Sql.Long(r, 0), ("$p", t.Set))
                    .Where(id => IdAllocator.BelongsTo(id, t.Set)).Order().ToList()
                : [];
            pointingRows.AddRange(ownParams.Select(id => (BattleParamsTable, id)));
            pointingText.Add($"the transformation of {Describe(mod, t.Set)} into {Describe(mod, t.Target / 10)} " +
                             $"(active_skills {t.Id}{(ownParams.Count > 0 ? $" and its {ownParams.Count} battle_params rows" : "")})");
        }

        // Conditions: an own condition goes unless a row that stays still mentions it.
        var deleting = byOwner.SelectMany(o => o.Rows).Concat(pointingRows).ToHashSet();
        var stillUsed = new HashSet<long>();
        foreach (var table in AllConditionTables)
        {
            if (!Sql.TableExists(conn, table)) continue;
            foreach (var (id, text) in Sql.Query(conn,
                         $"SELECT id, causality_conditions FROM {table} WHERE causality_conditions IS NOT NULL AND causality_conditions <> ''",
                         r => (Sql.Long(r, 0), Sql.Text(r, 1))))
            {
                if (deleting.Contains((table, id))) continue;
                foreach (Match m in Regex.Matches(text, @"\d+"))
                    if (long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) stillUsed.Add(n);
            }
        }
        var causalities = Sql.TableExists(conn, "skill_causalities") ? Sql.Ids(conn, "skill_causalities") : [];
        var kept = new List<long>();
        var owners = new List<ModOwnedRows>();
        foreach (var (id, rows, keptUltimate) in byOwner)
        {
            var own = causalities.Where(c => IdAllocator.BelongsTo(c, id) && !_game.HasCausality(c)).ToList();
            rows.AddRange(own.Where(c => !stillUsed.Contains(c)).Order().Select(c => ("skill_causalities", c)));
            var keptHere = own.Where(stillUsed.Contains).Order().ToList();
            kept.AddRange(keptHere);
            owners.Add(new ModOwnedRows(id, rows, keptHere, keptUltimate));
        }

        var all = new ModOwnedRows(ids[0], [.. owners.SelectMany(o => o.Rows), .. pointingRows], kept, owners.Any(o => o.KeptUltimateSpecial));
        var keptForms = mod.FormList.Where(f => !deletingSets.Contains(f.FormId) && deletingSets.Contains(f.TransformsFrom)).ToList();
        return new DeletionPlan(mod, ids, all, owners, pointingText, keptForms, outside);
    }

    /// <summary>"the base mod 149966" / "form 449966 "SSB"".</summary>
    private static string Describe(ModInfo mod, long id) =>
        id == mod.ModId ? $"the base mod {id}" : mod.FindForm(id) is { } f ? $"form {id} \"{f.DisplayName}\"" : $"{id}";

    /// <summary>
    /// One mod's / form's own rows (not its conditions): cards and what hangs off them, SAs, leader skill, active skill
    /// (and its own ultimate special unless an active skill that stays uses it), battle params, identity, passive set.
    /// </summary>
    private (List<(string, long)> Rows, bool KeptUltimate) OwnRows(SqliteConnection conn, long modId, IReadOnlySet<long> deletingSets)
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
        AddAll("cards", Ids("cards", "id IN ($a, $b)", ("$a", c0), ("$b", c1)));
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

        // Leader skill (set id = mod ID; a form has none).
        AddAll("leader_skill_sets", Ids("leader_skill_sets", "id = $m", ("$m", modId)));
        AddAll("leader_skills", Ids("leader_skills", "leader_skill_set_id = $m", ("$m", modId)).Where(Own));

        // Active skill (set id = mod ID, incl. its own transformation), its card row, and its own ultimate special
        // unless an active skill that stays uses it.
        AddAll("active_skill_sets", Ids("active_skill_sets", "id = $m", ("$m", modId)));
        AddAll("active_skills", Ids("active_skills", "active_skill_set_id = $m", ("$m", modId)).Where(Own));
        AddAll("card_active_skills", Ids("card_active_skills", "active_skill_set_id = $m", ("$m", modId)).Where(Own));
        var keptUltimate = false;
        if (Ids("ultimate_specials", "id = $m", ("$m", modId)).Count > 0)
        {
            var users = Ids("active_skill_sets", "ultimate_special_id = $m", ("$m", modId));
            if (users.All(deletingSets.Contains)) rows.Add(("ultimate_specials", modId));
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

        return (rows, keptUltimate);
    }
}
