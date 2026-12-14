using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>Where a card to copy comes from.</summary>
public enum CopySource
{
    /// <summary>An official card (game DB).</summary>
    Game,
    /// <summary>One of my mods / cards (patches DB), including mods made before the app (only read).</summary>
    Mine,
}

/// <summary>What a copy wrote, for the message shown afterwards.</summary>
public sealed record CopySummary
{
    public long ModId { get; init; }
    public int Cards { get; init; }
    public int Categories { get; init; }
    public int SuperAttacks { get; init; }
    public int SaEffects { get; init; }
    public bool HasLeader { get; init; }
    public int LeaderRows { get; init; }
    public int PassiveRows { get; init; }
    public bool HasActive { get; init; }
    public int ActiveEffects { get; init; }
    public int ConditionsRecreated { get; init; }
    public int BuiltInKept { get; init; }

    /// <summary>A form's copy (V3.2): no leader skill copied, the cards use the base mod's.</summary>
    public bool SharedLeader { get; init; }

    /// <summary>Where the own card identity came from (V3.2), for the Card tab.</summary>
    public string IdentityNote { get; init; } = "";

    /// <summary>The source's active skill transforms (an efficacy 103 effect). Its 103 row is never copied as it is.</summary>
    public bool Transforms { get; init; }

    /// <summary>With "Also copy its forms" (V3.3): one line per copied form and per transformation.</summary>
    public IReadOnlyList<string> FormLines { get; init; } = [];

    /// <summary>Things worth knowing (cards with different passives, a missing source row …).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>"2 cards, 18 categories, 2 SAs / 9 effects, leader 2 rows, passive 51 rows, active 1 effect, 5 conditions re-created, 9 built-in kept".</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>
            {
                Count(Cards, "card"),
                Count(Categories, "category", "categories"),
                $"{Count(SuperAttacks, "SA")} / {Count(SaEffects, "effect")}",
                HasLeader ? $"leader {Count(LeaderRows, "row")}" : SharedLeader ? "leader skill: the base mod's" : "no leader skill",
                $"passive {Count(PassiveRows, "row")}",
                HasActive ? $"active {Count(ActiveEffects, "effect")}" : "no active skill",
                $"{Count(ConditionsRecreated, "condition")} re-created",
                $"{BuiltInKept} built-in kept",
                "own card identity",
            };
            var text = string.Join(", ", parts);
            if (Notes.Count > 0) text += ". " + string.Join(" ", Notes);
            return FormLines.Count == 0 ? text : text + "\n" + string.Join("\n", FormLines);
        }
    }

    private static string Count(int n, string one, string? many = null) =>
        n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";
}

/// <summary>
/// V2.7 – CharacterCopier: copies an official card (game DB) or one of my cards (patches DB) into a new mod.
/// Every row is re-numbered into the new mod's own IDs (V2.1 rules); built-in conditions stay as IDs, the
/// conditions that only exist in the patches DB are re-created as the new mod's own (identical ones shared).
/// The source is only ever read. Everything is written in one save (backup first, one transaction), after
/// every new ID has been checked against both DBs.
/// </summary>
public sealed partial class PatchDb
{
    // =====================================================================
    // The pickers
    // =====================================================================

    /// <summary>
    /// The cards that can be copied: those with a passive set, one entry per pair (…0 and …1), shown as
    /// "1020310 – Goku (Ultra Instinct)" with "LR · Super PHY · cards 1020310 + 1020311" underneath.
    /// The game DB's list is built once.
    /// </summary>
    public LookupList CopyableCards(CopySource source)
    {
        if (source == CopySource.Game)
        {
            lock (_copyableLock)
                return _copyableGame ??= LoadCopyable(_game.Path, CopySource.Game);
        }
        return LoadCopyable(Path, CopySource.Mine);
    }

    private readonly Lock _copyableLock = new();
    private LookupList? _copyableGame;

    private LookupList LoadCopyable(string path, CopySource source)
    {
        using var conn = Sql.Open(path, readOnly: true);
        var cards = Sql.TableExists(conn, "cards")
            ? Sql.Query(conn,
                "SELECT id, name, rarity, element FROM cards " +
                "WHERE passive_skill_set_id IS NOT NULL AND passive_skill_set_id <> '' AND passive_skill_set_id <> 0 ORDER BY id",
                r => (Id: Sql.Long(r, 0), Name: Sql.Text(r, 1).Trim(), Rarity: Sql.LongOrNull(r, 2), Element: Sql.LongOrNull(r, 3)))
            : [];

        var items = cards
            .GroupBy(c => PairBase(c.Id))
            .Select(g =>
            {
                var shown = g.OrderByDescending(c => c.Id).First(); // the awakened card's name/rarity when there is one
                var ids = string.Join(" + ", g.Select(c => c.Id.ToString(CultureInfo.InvariantCulture)));
                var detail = $"{RarityName(shown.Rarity)} · {ElementName(shown.Element)} · {(g.Count() == 1 ? "card" : "cards")} {ids}";
                return new LookupItem(g.Min(c => c.Id), shown.Name, detail);
            });
        return new LookupList(LookupKind.CardUniqueInfo, source == CopySource.Game ? "cards (game DB)" : "cards (patches DB)", items);
    }

    /// <summary>The base card of a card's pair: …0 for …0 and …1; a card ending in 2–9 is its own pair.</summary>
    public static long PairBase(long cardId) => cardId % 10 is 0 or 1 ? cardId - cardId % 10 : cardId;

    public static string RarityName(long? rarity) => rarity switch
    {
        0 => "N", 1 => "R", 2 => "SR", 3 => "SSR", 4 => "TUR", 5 => "LR",
        null => "rarity ?", _ => $"rarity {rarity}",
    };

    public static string ElementName(long? element)
    {
        string[] types = ["AGL", "TEQ", "INT", "STR", "PHY"];
        return element switch
        {
            >= 0 and <= 4 => types[element.Value],
            >= 10 and <= 14 => "Super " + types[element.Value - 10],
            >= 20 and <= 24 => "Extreme " + types[element.Value - 20],
            null => "element ?",
            _ => $"element {element}",
        };
    }

    /// <summary>The passive set the copy would take (name + description, to pre-fill the New mod form), or null.</summary>
    public PassiveSkillSet? SourcePassiveSet(CopySource source, long cardId)
    {
        using var reader = new SourceReader(this, source);
        var (c0, c1) = reader.Pair(cardId);
        var main = c1 ?? c0;
        if (main == null || Id(main, "passive_skill_set_id") is not { } setId) return null;
        if (reader.Find("passive_skill_sets", setId) is not { } set) return null;
        return new PassiveSkillSet(setId, Str(set.Row, "name"), Str(set.Row, "itemized_description"), "", "");
    }

    // =====================================================================
    // The copy
    // =====================================================================

    /// <summary>
    /// Creates mod <paramref name="modId"/> as a copy of the card <paramref name="cardId"/> (either card of a pair
    /// means the pair): both cards, categories, passive set + rows + relations, leader skill, every SA (sets,
    /// effects, card rows) and the active skill, all in the new mod's IDs. The passive set gets
    /// <paramref name="passiveName"/> / <paramref name="description"/> (every passive row gets the name, as in V1).
    /// Refuses, writing nothing, if any new ID exists in either DB or a condition exists in neither.
    /// V3.3: a transformation (103) of the source is left out ("Copy only this card"); with <paramref name="formIds"/>
    /// ("Also copy its forms", one ID per <see cref="TransformChain"/> character) the forms are copied too and every
    /// transformation re-pointed to them, all in the same save.
    /// </summary>
    public CopySummary CreateModFromCopy(long modId, string displayName, string passiveName, string description,
        CopySource source, long cardId, IReadOnlyList<long>? formIds = null)
    {
        if (IdAllocator.ValidateNewModId(modId.ToString(CultureInfo.InvariantCulture), out _) is { } formatError)
            throw new PatchDbException(formatError);
        if (_mods.FindOwner(modId) is { } owner) throw new PatchDbException(TakenText(owner));
        passiveName = RequireName(passiveName);

        var now = _clock.Timestamp();
        List<FormInfo> forms = [];
        CopyPlan plan;
        if (formIds == null) plan = PlanCopy(modId, passiveName, description, source, cardId, now);
        else
        {
            plan = PlanCopyWithForms(modId, null, passiveName, description, source, cardId, formIds, now, out var chain, out var from);
            forms = [.. chain.Select((f, k) => new FormInfo(f.Id, f.Name, k + 1, from.GetValueOrDefault(f.Id, modId), now, f.IdentityNote))];
        }

        if (FirstTakenId(plan) is { } taken) throw new PatchDbException(taken);
        var check = CheckNewModId(modId.ToString(CultureInfo.InvariantCulture));
        if (!check.IsOk) throw new PatchDbException(check.Error!);

        Save(conn =>
        {
            foreach (var (table, row) in plan.Rows) InsertRow(conn, table, row);
        });

        var mod = new ModInfo(modId, string.IsNullOrWhiteSpace(displayName) ? $"{passiveName} – {modId}" : displayName.Trim(), now,
            forms.Count > 0 ? forms : null, plan.Summary.IdentityNote);
        try
        {
            _mods.Add(mod);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            // Without its mods.json entry the app couldn't see the mod, so take the rows out again.
            try
            {
                using var conn = Sql.Open(Path, readOnly: false);
                Sql.Execute(conn, "BEGIN IMMEDIATE");
                foreach (var (table, row) in plan.Rows) Sql.Execute(conn, $"DELETE FROM \"{table}\" WHERE id = $id", ("$id", row["id"]));
                Sql.Execute(conn, "COMMIT");
            }
            catch (Exception undo) when (undo is SqliteException or PatchDbException)
            {
                throw new PatchDbException(
                    $"Couldn't save mods.json ({ex.Message}), and couldn't remove the {plan.Rows.Count} rows the copy had just added " +
                    $"({undo.Message}). Restore the backup {LastBackupPath}.");
            }
            throw new PatchDbException($"Couldn't save mods.json ({ex.Message}). The mod was not created; nothing was left in the DB.");
        }

        return plan.Summary with { ModId = modId };
    }

    /// <summary>
    /// The rows a copy would write, in insert order, and its summary. Reads only. With <paramref name="sharedLeaderSetId"/>
    /// (a form, V3.2) the source's leader skill isn't copied and the cards use that leader skill (the base mod's).
    /// </summary>
    private CopyPlan PlanCopy(long modId, string passiveName, string description, CopySource source, long cardId, string now,
        long? sharedLeaderSetId = null, bool withForms = false, CopyConditions? conditions = null)
    {
        using var reader = new SourceReader(this, source);
        var (src0, src1) = reader.Pair(cardId);
        if (src0 == null && src1 == null)
            throw new PatchDbException($"Card {cardId} wasn't found in the {(source == CopySource.Game ? GameReference.Label : Label)}.");

        var columns = TargetColumns();
        var notes = new List<string>();
        var sourceKey = PairBase((src0 ?? src1)!["id"] is { } sid ? Convert.ToInt64(sid, CultureInfo.InvariantCulture) : 0) / 10;
        var newBase = IdAllocator.BaseCardId(modId);
        var newAwakened = IdAllocator.AwakenedCardId(modId);

        // Rows in the order their conditions are numbered: passives, leader, SA effects, card SAs, active skill.
        var rows = new List<(string Table, Dictionary<string, object?> Row)>();
        var counters = new Dictionary<string, int>();
        long Next(string table)
        {
            var i = counters.GetValueOrDefault(table);
            counters[table] = i + 1;
            return IdAllocator.IdFor(modId, i);
        }
        Dictionary<string, object?> Copy(string table, IReadOnlyDictionary<string, object?> source, params (string Column, object? Value)[] set)
        {
            var row = Normalise(columns, table, source);
            foreach (var (column, value) in set) row[column] = value;
            if (row.ContainsKey("created_at")) row["created_at"] = now;
            if (row.ContainsKey("updated_at")) row["updated_at"] = now;
            return row;
        }
        int Order(IReadOnlyDictionary<string, object?> row) =>
            sourceKey > 0 && IdAllocator.TryGetIndex(Id(row, "id") ?? 0, sourceKey, out var i) ? i : int.MaxValue;
        IEnumerable<SourceRow> Sorted(IEnumerable<SourceRow> list) =>
            list.OrderBy(r => Order(r.Row)).ThenBy(r => Id(r.Row, "id"));

        // ---------------------------------------------------------------- which sets
        var main = src1 ?? src0!;
        var passiveSetId = Id(main, "passive_skill_set_id");
        var leaderSetId = Id(main, "leader_skill_set_id");
        if (src0 != null && src1 != null)
        {
            if (Id(src0, "passive_skill_set_id") != passiveSetId)
                notes.Add($"The two cards had different passive sets ({Id(src0, "passive_skill_set_id")} / {passiveSetId}); the awakened card's was copied.");
            if (Id(src0, "leader_skill_set_id") != leaderSetId)
                notes.Add($"The two cards had different leader skills ({Id(src0, "leader_skill_set_id")} / {leaderSetId}); the awakened card's was copied.");
        }

        // ---------------------------------------------------------------- passive
        var passiveSet = passiveSetId is { } ps ? reader.Find("passive_skill_sets", ps) : null;
        if (passiveSetId != null && passiveSet == null) notes.Add($"Passive set {passiveSetId} wasn't found in either DB; the mod's passive set starts empty.");
        var sourceDescription = passiveSet == null ? null : Str(passiveSet.Row, "itemized_description");
        var setDescription = sourceDescription != null && SameText(sourceDescription, description) ? sourceDescription : NormalizeDescription(description);
        rows.Add(("passive_skill_sets", passiveSet == null
            ? Copy("passive_skill_sets", new Dictionary<string, object?>(), ("id", modId), ("name", passiveName), ("itemized_description", setDescription))
            : Copy("passive_skill_sets", passiveSet.Row, ("id", modId), ("name", passiveName), ("itemized_description", setDescription))));

        var passiveRows = 0;
        var passiveIds = new Dictionary<long, long>();   // source passive ID → new one
        if (passiveSet != null)
        {
            var relations = Sorted(reader.RowsIn(passiveSet.Db, "passive_skill_set_relations", "passive_skill_set_id", passiveSet.Id)
                    .Select(r => r with { Row = WithOrderId(r.Row, Id(r.Row, "passive_skill_id")) }))
                .ToList();
            var missing = 0;
            foreach (var relation in relations)
            {
                var passiveId = Id(relation.Row, "passive_skill_id") ?? 0;
                var passive = reader.FindIn(passiveSet.Db, "passive_skills", passiveId);
                if (passive == null) { missing++; continue; }
                var id = Next("passive_skills");
                passiveIds[passiveId] = id;
                rows.Add(("passive_skills", Copy("passive_skills", passive.Row, ("id", id), ("name", passiveName))));
                rows.Add(("passive_skill_set_relations", Copy("passive_skill_set_relations", relation.Row,
                    ("id", id), ("passive_skill_set_id", modId), ("passive_skill_id", id))));
                passiveRows++;
            }
            if (missing > 0) notes.Add($"{missing} relation row(s) of passive set {passiveSet.Id} point to passives that exist in neither DB; skipped.");
        }

        // ---------------------------------------------------------------- leader skill
        var leaderSet = sharedLeaderSetId == null && leaderSetId is { } ls ? reader.Find("leader_skill_sets", ls) : null;
        if (sharedLeaderSetId == null && leaderSetId != null && leaderSet == null)
            notes.Add($"Leader skill {leaderSetId} wasn't found in either DB; the cards get no leader skill.");
        var leaderRows = 0;
        if (leaderSet != null)
        {
            rows.Add(("leader_skill_sets", Copy("leader_skill_sets", leaderSet.Row, ("id", modId))));
            foreach (var r in Sorted(reader.RowsIn(leaderSet.Db, "leader_skills", "leader_skill_set_id", leaderSet.Id)))
            {
                rows.Add(("leader_skills", Copy("leader_skills", r.Row, ("id", Next("leader_skills")), ("leader_skill_set_id", modId))));
                leaderRows++;
            }
        }

        // ---------------------------------------------------------------- cards (a missing one is made from the other)
        var card0 = Copy("cards", src0 ?? src1!);
        var card1 = Copy("cards", src1 ?? src0!);
        if (src0 == null) ApplyPerCardDefaults(card0, awakened: false);
        if (src1 == null) ApplyPerCardDefaults(card1, awakened: true);
        if (src0 == null || src1 == null)
            notes.Add($"The source had only card {Id(src0 ?? src1!, "id")}; the {(src0 == null ? "base" : "awakened")} card was made from it.");
        // ---------------------------------------------------------------- own card identity (V3.2)
        var sourceUid = Id(main, "card_unique_info_id");
        var identity = sourceUid is { } uid ? FindIdentity(uid, gameFirst: source == CopySource.Game) : null;
        var identityRows = PlanIdentity(modId, identity?.Name ?? Str(main, "name") ?? $"Card {modId}", identity?.Kana, identity, now);
        var identityNote = identity != null
            ? IdentityNote(identity, identityRows.Count(r => r.Table == IdentitySetTable))
            : $"The source's identity {sourceUid} exists in neither DB, so the card name was used (no kana).";
        if (identity == null) notes.Add(identityNote);

        foreach (var (card, id) in new[] { (card0, newBase), (card1, newAwakened) })
        {
            card["id"] = id;
            card["passive_skill_set_id"] = modId;
            card["leader_skill_set_id"] = sharedLeaderSetId ?? (leaderSet != null ? modId : null);
            card["card_unique_info_id"] = modId;
            card["optimal_awakening_grow_type"] = null;
            card["open_at"] = now;
        }
        var cardRows = new List<(string, Dictionary<string, object?>)>(identityRows) { ("cards", card0), ("cards", card1) };

        // ---------------------------------------------------------------- categories (0 card's, then 1 card's)
        var cats0 = src0 != null ? CardRows(reader, "card_card_categories", src0) : null;
        var cats1 = src1 != null ? CardRows(reader, "card_card_categories", src1) : null;
        var categoryRows = new List<(string, Dictionary<string, object?>)>();
        foreach (var (list, newCard) in new[] { (cats0 ?? cats1!, newBase), (cats1 ?? cats0!, newAwakened) })
        foreach (var r in list.OrderBy(r => Id(r.Row, "num")).ThenBy(r => Order(r.Row)).ThenBy(r => Id(r.Row, "id")))
            categoryRows.Add(("card_card_categories", Copy("card_card_categories", r.Row, ("id", Next("card_card_categories")), ("card_id", newCard))));

        // ---------------------------------------------------------------- Super Attacks
        var sa0 = src0 != null ? Sorted(CardRows(reader, "card_specials", src0)).ToList() : null;
        var sa1 = src1 != null ? Sorted(CardRows(reader, "card_specials", src1)).ToList() : null;
        var setOrder = (sa0 ?? []).Concat(sa1 ?? []).Select(r => Id(r.Row, "special_set_id") ?? 0).Distinct().ToList();
        var specialRows = new List<(string, Dictionary<string, object?>)>();
        var cardSpecialRows = new List<(string, Dictionary<string, object?>)>();
        var saCount = 0;
        var effectCount = 0;
        foreach (var oldSetId in setOrder)
        {
            var set = reader.Find("special_sets", oldSetId);
            if (set == null)
            {
                notes.Add($"Super Attack {oldSetId} wasn't found in either DB; skipped.");
                continue;
            }
            var newSetId = Next("special_sets");
            specialRows.Add(("special_sets", Copy("special_sets", set.Row, ("id", newSetId))));
            saCount++;
            foreach (var e in Sorted(reader.RowsIn(set.Db, "specials", "special_set_id", set.Id)))
            {
                specialRows.Add(("specials", Copy("specials", e.Row, ("id", Next("specials")), ("special_set_id", newSetId))));
                effectCount++;
            }

            // This SA's rows on the 0 card, then on the 1 card (a card the source didn't have gets the other's, view ±1).
            var on0 = sa0?.Where(r => Id(r.Row, "special_set_id") == oldSetId).ToList();
            var on1 = sa1?.Where(r => Id(r.Row, "special_set_id") == oldSetId).ToList();
            foreach (var (list, newCard, viewShift) in new[] { (on0 ?? on1!, newBase, on0 == null ? -1L : 0L), (on1 ?? on0!, newAwakened, on1 == null ? 1L : 0L) })
            foreach (var r in list)
            {
                var row = Copy("card_specials", r.Row, ("id", Next("card_specials")), ("card_id", newCard), ("special_set_id", newSetId));
                if (viewShift != 0 && Id(row, "view_id") is { } view) row["view_id"] = view + viewShift;
                cardSpecialRows.Add(("card_specials", row));
            }
        }

        // ---------------------------------------------------------------- active skill (on the awakened card)
        var activeLink = (src1 != null ? CardRows(reader, "card_active_skills", src1).FirstOrDefault() : null)
                         ?? (src0 != null ? CardRows(reader, "card_active_skills", src0).FirstOrDefault() : null);
        var activeSet = activeLink != null ? reader.Find("active_skill_sets", Id(activeLink.Row, "active_skill_set_id") ?? 0) : null;
        if (activeLink != null && activeSet == null)
            notes.Add($"Active skill {Id(activeLink.Row, "active_skill_set_id")} wasn't found in either DB; no active skill copied.");
        var activeRows = new List<(string, Dictionary<string, object?>)>();
        var activeEffects = 0;
        IReadOnlyDictionary<string, object?>? transformation = null;
        if (activeSet != null)
        {
            activeRows.Add(("active_skill_sets", Copy("active_skill_sets", activeSet.Row, ("id", modId))));
            foreach (var e in Sorted(reader.RowsIn(activeSet.Db, "active_skills", "active_skill_set_id", activeSet.Id)))
            {
                // The transformation (103) points to the source's form: never copied as it is (V3.3). With its forms,
                // a new one pointing to the copied form is written instead.
                if (Id(e.Row, "efficacy_type") == Transformation)
                {
                    transformation ??= e.Row;
                    continue;
                }
                activeRows.Add(("active_skills", Copy("active_skills", e.Row, ("id", Next("active_skills")), ("active_skill_set_id", modId))));
                activeEffects++;
            }
            activeRows.Add(("card_active_skills", Copy("card_active_skills", activeLink!.Row,
                ("id", Next("card_active_skills")), ("card_id", newAwakened), ("active_skill_set_id", modId))));
        }

        // "Cancel Ability" effects (efficacy 110) name the passive / active skill they cancel: point them at the copies.
        var activeIds = activeSet != null ? new Dictionary<long, long> { [activeSet.Id] = modId } : [];
        var repointed = 0;
        foreach (var (table, row) in rows.Concat(specialRows).Concat(activeRows))
        {
            var (v1, v2) = table switch
            {
                "passive_skills" or "specials" => ("eff_value1", "eff_value2"),
                "active_skills" => ("eff_val1", "eff_val2"),
                _ => (null, null),
            };
            if (v1 == null || Id(row, "efficacy_type") != CancelAbility || Id(row, v2!) is not { } target) continue;
            var map = Id(row, v1) switch { 2 => passiveIds, 1 => activeIds, _ => null };
            if (map != null && map.TryGetValue(target, out var copy))
            {
                row[v2!] = copy;
                repointed++;
            }
        }
        if (repointed > 0) notes.Add($"{repointed} \"cancel ability\" effect(s) now cancel the copy's own passive / active skill.");

        var transforms = transformation != null;
        if (transforms && !withForms)
            notes.Add($"Its transformation (into card {Id(transformation!, "eff_val1")}) was left out: it would point to the source's form. " +
                      "Its other active effects were copied.");

        rows.AddRange(cardRows);
        rows.AddRange(categoryRows);
        rows.AddRange(specialRows);
        rows.AddRange(cardSpecialRows);
        rows.AddRange(activeRows);

        // ---------------------------------------------------------------- conditions
        var (conditionRows, recreated, builtIn) = PlanConditions(modId, rows, columns, now, conditions ?? new CopyConditions());
        rows.InsertRange(0, conditionRows);

        var summary = new CopySummary
        {
            Cards = 2,
            Categories = Math.Max(cats0?.Count ?? 0, cats1?.Count ?? 0),
            SuperAttacks = saCount,
            SaEffects = effectCount,
            HasLeader = leaderSet != null,
            LeaderRows = leaderRows,
            PassiveRows = passiveRows,
            HasActive = activeSet != null,
            ActiveEffects = activeEffects,
            ConditionsRecreated = recreated,
            BuiltInKept = builtIn,
            SharedLeader = sharedLeaderSetId != null,
            IdentityNote = identityNote,
            Transforms = transforms,
            Notes = notes,
        };
        return new CopyPlan(rows, summary, transformation);
    }

    /// <summary>
    /// The conditions of one copy, shared by every character of a copy with forms (3.0.2): which source character
    /// becomes which new owner, the source conditions of those characters already re-created (so a form's row using
    /// another copied character's condition points to that character's copy), and each new owner's count and
    /// definitions (identical ones share one row).
    /// </summary>
    private sealed class CopyConditions
    {
        /// <summary>Source character (its mod ID, e.g. 149966 for cards 1499660/1) → the new mod / form ID.</summary>
        public Dictionary<long, long> Owners { get; } = [];

        /// <summary>A source condition owned by a copied character → its re-created ID.</summary>
        public Dictionary<long, long> Mapped { get; } = [];

        public Dictionary<long, int> Count { get; } = [];
        public Dictionary<(long Owner, long Type, long V1, long V2, long V3), long> ByDefinition { get; } = [];

        /// <summary>The new owner of a source condition whose source character is in the copy, or null.</summary>
        public long? NewOwnerOf(long sourceConditionId) =>
            Owners.Where(o => IdAllocator.BelongsTo(sourceConditionId, o.Key)).Select(o => (long?)o.Value).FirstOrDefault();
    }

    /// <summary>
    /// Goes through every copied causality_conditions: '' / blank → NULL; a condition in the game DB is kept as
    /// its ID; one only in the patches DB is re-created as the new mod's own (definitions with the same type and
    /// values share one new row); one in neither DB stops the copy. With forms (3.0.2), a condition owned by another
    /// character of the same copy is re-created once, as that character's copy's own, and every row using it points there.
    /// IDs are replaced in the text itself, so the JSON keeps its exact spacing.
    /// </summary>
    private (List<(string, Dictionary<string, object?>)> Rows, int Recreated, int BuiltIn) PlanConditions(
        long modId, List<(string Table, Dictionary<string, object?> Row)> rows, ColumnMap columns, string now, CopyConditions shared)
    {
        var mine = ReadCausalities().ToDictionary(c => c.Id);
        var map = new Dictionary<long, long>();
        var builtIn = new HashSet<long>();
        var created = new List<(string, Dictionary<string, object?>)>();

        long Create(long owner, SkillCausality c)
        {
            var key = (owner, c.CausalityType, c.CauVal1, c.CauVal2, c.CauVal3);
            if (shared.ByDefinition.TryGetValue(key, out var existing)) return existing;
            var index = shared.Count.GetValueOrDefault(owner);
            shared.Count[owner] = index + 1;
            var newId = IdAllocator.IdFor(owner, index);
            shared.ByDefinition[key] = newId;
            var source = new Dictionary<string, object?>
            {
                ["causality_type"] = c.CausalityType, ["cau_val1"] = c.CauVal1, ["cau_val2"] = c.CauVal2, ["cau_val3"] = c.CauVal3,
            };
            var copy = Normalise(columns, "skill_causalities", source);
            copy["id"] = newId;
            copy["created_at"] = copy["updated_at"] = now;
            created.Add(("skill_causalities", copy));
            return newId;
        }

        foreach (var (table, row) in rows)
        {
            if (!ConditionTables.Contains(table) || !row.TryGetValue("causality_conditions", out var value)) continue;
            var text = value as string ?? (value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture));
            if (string.IsNullOrWhiteSpace(text))
            {
                row["causality_conditions"] = null;
                continue;
            }

            foreach (Match m in Regex.Matches(text, @"\d+"))
            {
                if (!long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || map.ContainsKey(id) || builtIn.Contains(id)) continue;
                if (_game.HasCausality(id)) { builtIn.Add(id); continue; }
                if (!mine.TryGetValue(id, out var c))
                    throw new PatchDbException(
                        $"Condition {id} (used by {table} row {row["id"]} of the copy) exists in neither the patches DB nor the game DB. Nothing was written.");

                if (shared.NewOwnerOf(id) is { } owner)
                {
                    // Owned by a character of this copy (this one or another form): that character's copy owns it.
                    if (!shared.Mapped.TryGetValue(id, out var newId)) shared.Mapped[id] = newId = Create(owner, c);
                    map[id] = newId;
                }
                else map[id] = Create(modId, c);
            }

            row["causality_conditions"] = Regex.Replace(text, @"\d+", m =>
                long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && map.TryGetValue(id, out var n)
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : m.Value);
        }
        return (created, created.Count, builtIn.Count);
    }

    /// <summary>Why the copy can't be written (the first new ID that already exists), or null.</summary>
    private string? FirstTakenId(CopyPlan plan)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        var mine = new Dictionary<string, HashSet<long>>();
        foreach (var (table, row) in plan.Rows)
        {
            var id = Convert.ToInt64(row["id"], CultureInfo.InvariantCulture);
            if (_game.IdsIn(table).Contains(id))
                return $"Can't copy into this mod ID: {table} {id} already exists in the game DB. Nothing was written.";
            if (!mine.TryGetValue(table, out var ids))
            {
                if (!Sql.TableExists(conn, table)) return $"The patches DB has no {table} table. Nothing was written.";
                mine[table] = ids = Sql.Ids(conn, table).ToHashSet();
            }
            if (ids.Contains(id))
                return $"Can't copy into this mod ID: {table} {id} already exists in the patches DB. Nothing was written.";
        }

        foreach (var (_, row) in plan.Rows.Where(r => r.Table == "card_active_skills"))
        {
            var card = row["card_id"];
            if (Sql.Scalar<long>(conn, "SELECT count(*) FROM card_active_skills WHERE card_id = $c", ("$c", card)) > 0)
                return $"Can't copy into this mod ID: card {card} already has a card_active_skills row in the patches DB. Nothing was written.";
        }
        return null;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>efficacy_type "Cancel Ability": eff value 1 = what it cancels (1 active skill, 2 passive), eff value 2 = its ID.</summary>
    private const long CancelAbility = 110;

    /// <summary>efficacy_type of an active skill transformation (V3).</summary>
    public const long Transformation = 103;

    /// <summary>A copy's rows, its summary, and the source's 103 row (left out of the rows; null when it has none).</summary>
    private sealed record CopyPlan(List<(string Table, Dictionary<string, object?> Row)> Rows, CopySummary Summary,
        IReadOnlyDictionary<string, object?>? Transformation = null);

    /// <summary>A row read from one of the DBs, with which DB and its ID.</summary>
    private sealed record SourceRow(SqliteConnection Db, long Id, IReadOnlyDictionary<string, object?> Row);

    private static IReadOnlyDictionary<string, object?> WithOrderId(IReadOnlyDictionary<string, object?> row, long? id) =>
        new Dictionary<string, object?>(row) { ["id"] = id };

    /// <summary>
    /// Reads the source: the game DB for an official card; for my cards the patches DB, where a set the card
    /// points to is looked up in the patches DB first and then in the game DB (what the patched game would use).
    /// Rows keyed by card (categories, card SAs, active skill link) come from the card's own DB only.
    /// </summary>
    private sealed class SourceReader : IDisposable
    {
        private readonly SqliteConnection _primary;
        private readonly SqliteConnection? _fallback;

        public SourceReader(PatchDb db, CopySource source)
        {
            _primary = Sql.Open(source == CopySource.Game ? db._game.Path : db.Path, readOnly: true);
            if (source == CopySource.Mine) _fallback = Sql.Open(db._game.Path, readOnly: true);
        }

        public SqliteConnection Primary => _primary;

        /// <summary>The pair of the picked card: (…0, …1), either null when missing.</summary>
        public (IReadOnlyDictionary<string, object?>? Base, IReadOnlyDictionary<string, object?>? Awakened) Pair(long cardId)
        {
            var b = PairBase(cardId);
            if (b % 10 != 0) return (Card(b), null);
            return (Card(b), Card(b + 1));
        }

        private IReadOnlyDictionary<string, object?>? Card(long id) => FindIn(_primary, "cards", id)?.Row;

        public SourceRow? Find(string table, long id) =>
            FindIn(_primary, table, id) ?? (_fallback != null ? FindIn(_fallback, table, id) : null);

        public SourceRow? FindIn(SqliteConnection conn, string table, long id)
        {
            var row = Sql.TableExists(conn, table)
                ? Sql.Query(conn, $"SELECT * FROM \"{table}\" WHERE id = $id", ReadRow, ("$id", id)).FirstOrDefault()
                : null;
            if (row != null || conn != _primary || _fallback == null || table is not "passive_skills") return row == null ? null : new SourceRow(conn, id, row);
            // A passive linked from a set in the patches DB may itself be an official one.
            var official = Sql.Query(_fallback, "SELECT * FROM passive_skills WHERE id = $id", ReadRow, ("$id", id)).FirstOrDefault();
            return official == null ? null : new SourceRow(_fallback, id, official);
        }

        public IEnumerable<SourceRow> RowsIn(SqliteConnection conn, string table, string column, long value) =>
            Sql.TableExists(conn, table)
                ? Sql.Query(conn, $"SELECT * FROM \"{table}\" WHERE \"{column}\" = $v", ReadRow, ("$v", value))
                    .Select(r => new SourceRow(conn, Convert.ToInt64(r["id"], CultureInfo.InvariantCulture), r))
                : [];

        public void Dispose()
        {
            _primary.Dispose();
            _fallback?.Dispose();
        }
    }

    private static List<SourceRow> CardRows(SourceReader reader, string table, IReadOnlyDictionary<string, object?> card) =>
        reader.RowsIn(reader.Primary, table, "card_id", Id(card, "id") ?? 0).ToList();

    private static Dictionary<string, object?> ReadRow(SqliteDataReader r)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
        return row;
    }

    /// <summary>A whole-number column value, or null when NULL, '' or not a number.</summary>
    private static long? Id(IReadOnlyDictionary<string, object?> row, string column)
    {
        if (!row.TryGetValue(column, out var v) || v == null) return null;
        return v switch
        {
            long l => l,
            double d => (long)d,
            string s when long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) => n,
            string => null,
            _ => Convert.ToInt64(v, CultureInfo.InvariantCulture),
        };
    }

    private static string? Str(IReadOnlyDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    private static bool SameText(string a, string b) =>
        a.Replace("\r\n", "\n").Trim() == b.Replace("\r\n", "\n").Trim();

    /// <summary>TUR / LR per-card values for a card made from the other card of its pair (Concept.md defaults).</summary>
    private static void ApplyPerCardDefaults(Dictionary<string, object?> card, bool awakened)
    {
        var rarity = Id(card, "rarity");
        if (rarity == (long)CardRarity.Lr)
        {
            card["lv_max"] = 150L;
            card["grow_type"] = 50L;
            card["skill_lv_max"] = 20L;
        }
        else if (rarity == (long)CardRarity.Tur)
        {
            card["lv_max"] = awakened ? 120L : 100L;
            card["grow_type"] = awakened ? 41L : 40L;
            card["skill_lv_max"] = 10L;
        }
        var element = Id(card, "element") ?? 0;
        card["potential_board_id"] = CardDefaults.IsValidElement(element) ? CardDefaults.PotentialBoardId(element, awakened) : awakened ? card["potential_board_id"] : null;
    }

    // ------------------------------------------------------------------ columns and inserting

    private sealed record TargetColumn(string Name, bool NotNull, object? Default);

    private sealed class ColumnMap : Dictionary<string, IReadOnlyList<TargetColumn>>;

    /// <summary>The patches DB's columns of every table a copy writes.</summary>
    private ColumnMap TargetColumns()
    {
        string[] tables =
        [
            "skill_causalities", "passive_skill_sets", "passive_skills", "passive_skill_set_relations", "leader_skill_sets", "leader_skills",
            "cards", "card_card_categories", "special_sets", "specials", "card_specials", "active_skill_sets", "active_skills", "card_active_skills",
            IdentityTable, IdentitySetTable,
        ];
        var map = new ColumnMap();
        using var conn = Sql.Open(Path, readOnly: true);
        Sql.RequireTables(conn, Label, tables);
        foreach (var table in tables)
            map[table] = Sql.Query(conn, $"SELECT name, \"notnull\", dflt_value FROM pragma_table_info('{table}') ORDER BY cid",
                r => new TargetColumn(Sql.Text(r, 0), Sql.Long(r, 1) != 0, ParseDefault(Sql.TextOrNull(r, 2))));
        return map;
    }

    /// <summary>"'0'" → 0, "'1'" → 1, "NULL" → null, "'text'" → "text".</summary>
    private static object? ParseDefault(string? sql)
    {
        if (sql == null || sql.Equals("NULL", StringComparison.OrdinalIgnoreCase)) return null;
        var s = sql.Trim();
        if (s.Length >= 2 && s[0] == '\'' && s[^1] == '\'') s = s[1..^1];
        return long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : s;
    }

    /// <summary>
    /// The source row in the target table's columns. '' (old hand-made rows) becomes NULL; in a NOT NULL column
    /// it becomes the column's default (0), or stays '' for text without a default.
    /// </summary>
    private static Dictionary<string, object?> Normalise(ColumnMap columns, string table, IReadOnlyDictionary<string, object?> source)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var c in columns[table])
        {
            var v = source.TryGetValue(c.Name, out var value) ? value : c.Default;
            if (v is string { Length: 0 } || v == null)
                v = c.NotNull ? c.Default ?? (v == null ? null : "") : null;
            row[c.Name] = v;
        }
        // 2.0.1: no intro effect is NULL, never 0.
        if (table == "passive_skills" && row.TryGetValue("passive_skill_effect_id", out var effect) &&
            Convert.ToString(effect, CultureInfo.InvariantCulture) == "0")
            row["passive_skill_effect_id"] = null;
        return row;
    }

    private static void InsertRow(SqliteConnection conn, string table, Dictionary<string, object?> row)
    {
        var names = row.Keys.ToList();
        Sql.Execute(conn,
            $"INSERT INTO \"{table}\" ({string.Join(", ", names.Select(n => $"\"{n}\""))}) VALUES ({string.Join(", ", names.Select((_, i) => $"$p{i}"))})",
            names.Select((n, i) => ($"$p{i}", row[n])).ToArray());
    }
}
