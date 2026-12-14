using System.Text.Json;
using System.Text.RegularExpressions;
using DokkanPulse.Core.Conditions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// All reads and writes to the patches DB. Every write operation is one "save":
/// a backup is made first, then everything is written in a single transaction
/// (passive + relation + conditions together, or nothing).
/// Only mods in the app's own list (mods.json) can be changed; older rows are never touched.
/// </summary>
public sealed partial class PatchDb
{
    public const string Label = "patches DB";

    private const string PassiveColumns =
        "id, name, exec_timing_type, exec_game_type, efficacy_type, target_type, sub_target_type_set_id, " +
        "passive_skill_effect_id, calc_option, turn, is_once, probability, causality_conditions, " +
        "eff_value1, eff_value2, eff_value3, efficacy_values, created_at, updated_at";

    private readonly GameReference _game;
    private readonly ModStore _mods;
    private readonly BackupService _backups;
    private readonly IClock _clock;

    public PatchDb(string path, GameReference game, ModStore mods, BackupService backups, IClock clock)
    {
        Path = System.IO.Path.GetFullPath(path);
        _game = game;
        _mods = mods;
        _backups = backups;
        _clock = clock;

        using var conn = Sql.Open(Path, readOnly: true);
        Sql.RequireTables(conn, Label, Sql.V1Tables);
    }

    public string Path { get; }

    /// <summary>The backup made by the most recent save.</summary>
    public string? LastBackupPath { get; private set; }

    public IReadOnlyList<ModInfo> Mods => _mods.Load();

    // =====================================================================
    // Mod IDs
    // =====================================================================

    /// <summary>
    /// Checks a typed mod ID: 6 digits, not already one of the app's mods or forms, and none of its rows
    /// already exists in EITHER database – in the V1 tables (passive_skills,
    /// passive_skill_set_relations, passive_skill_sets, skill_causalities), the V2 character
    /// tables (the two card IDs, the prefixed rows, leader/active skill sets = the mod ID) and the V3
    /// tables (battle_params ids and param_no, card_unique_infos, card_unique_info_set_relations).
    /// See <see cref="IdAllocator.Schemes"/>. When refused, suggests the next free ID.
    /// </summary>
    public ModIdCheck CheckNewModId(string? text)
    {
        var formatError = IdAllocator.ValidateNewModId(text, out var modId);
        if (formatError != null)
            return new ModIdCheck(null, formatError, [], SuggestFreeModId());

        if (_mods.FindOwner(modId) is { } owner)
            return new ModIdCheck(modId, TakenText(owner), [], SuggestFreeModId(modId + 1));

        var clashes = ClashesFor(modId);
        if (clashes.Count > 0)
        {
            var examples = string.Join("; ", clashes.Take(3));
            var more = clashes.Count > 3 ? $" and {clashes.Count - 3} more" : "";
            return new ModIdCheck(modId,
                $"{modId} can't be used: its IDs would overwrite {clashes.Count} existing row(s) ({examples}{more}).",
                clashes, SuggestFreeModId(modId + 1));
        }

        return new ModIdCheck(modId, null, [], null);
    }

    /// <summary>Every existing row in either DB that a new mod <paramref name="modId"/> would overwrite.</summary>
    public IReadOnlyList<IdClash> ClashesFor(long modId)
    {
        var game = _game.RowsClashingWith(modId).Select(x => (Database: GameReference.Label, x.Table, x.Id));
        var mine = PatchIds().Where(x => IdAllocator.Clashes(x.Scheme, x.Id, modId)).Select(x => (Database: Label, x.Table, x.Id));
        return game.Concat(mine)
            .OrderBy(x => x.Database == GameReference.Label ? 0 : 1).ThenBy(x => TableOrder(x.Table)).ThenBy(x => x.Id)
            .Select(x => new IdClash(x.Database, x.Table, x.Id))
            .ToList();
    }

    private static int TableOrder(string label) =>
        IdAllocator.CheckedColumns.Select(c => IdAllocator.ColumnLabel(c.Table, c.Column)).ToList().IndexOf(label);

    /// <summary>"449966 is already one of your mods." / "… is already form "SSB" of mod 149966."</summary>
    private static string TakenText(ModOwner owner) =>
        owner.Form is { } f ? $"{f.FormId} is already form \"{f.DisplayName}\" of your mod {owner.Mod.ModId}."
                            : $"{owner.Mod.ModId} is already one of your mods.";

    /// <summary>
    /// All 6-digit mod IDs that can't be used. Each existing row blocks at most one mod ID
    /// (see <see cref="IdAllocator.BlockedModId"/>): e.g. passive 2100000 blocks 100000, card 1003911 blocks 100391.
    /// </summary>
    public IReadOnlySet<long> BlockedModIds()
    {
        var blocked = new HashSet<long>(_mods.AllIds());
        blocked.UnionWith(_game.BlockedModIds);
        foreach (var (_, scheme, id) in PatchIds())
            if (IdAllocator.BlockedModId(scheme, id) is { } modId) blocked.Add(modId);
        return blocked;
    }

    /// <summary>The first free 6-digit mod ID at or after <paramref name="startAt"/> (wrapping round).</summary>
    public long SuggestFreeModId(long startAt = IdAllocator.MinModId)
    {
        var blocked = BlockedModIds();
        if (startAt is < IdAllocator.MinModId or > IdAllocator.MaxModId) startAt = IdAllocator.MinModId;

        for (var id = startAt; id <= IdAllocator.MaxModId; id++) if (!blocked.Contains(id)) return id;
        for (var id = IdAllocator.MinModId; id < startAt; id++) if (!blocked.Contains(id)) return id;
        throw new PatchDbException("No free 6-digit mod IDs left.");
    }

    /// <summary>
    /// IDs of the V1–V3 tables in this DB (tables it doesn't have are skipped), plus the other columns holding
    /// mod IDs (battle_params.param_no), labelled "table.column".
    /// </summary>
    private List<(string Table, IdScheme Scheme, long Id)> PatchIds()
    {
        using var conn = Sql.Open(Path, readOnly: true);
        var all = new List<(string, IdScheme, long)>();
        foreach (var (table, column, scheme) in IdAllocator.CheckedColumns)
        foreach (var id in Sql.ValuesIfExists(conn, table, column))
            all.Add((IdAllocator.ColumnLabel(table, column), scheme, id));
        return all;
    }

    // =====================================================================
    // Leader skill efficacy codes (V2)
    // =====================================================================

    /// <summary>
    /// Every efficacy_type used in leader_skills of the game DB or this DB, with how often in each,
    /// and an official example (from the game DB) where there is one. Sorted by code.
    /// </summary>
    public IReadOnlyList<LeaderEfficacyUse> LeaderEfficacies()
    {
        var mine = new Dictionary<long, int>();
        using (var conn = Sql.Open(Path, readOnly: true))
        {
            if (Sql.TableExists(conn, "leader_skills"))
                foreach (var (type, uses) in Sql.Query(conn,
                             "SELECT efficacy_type, count(*) FROM leader_skills GROUP BY efficacy_type",
                             r => (Sql.Long(r, 0), (int)Sql.Long(r, 1))))
                    mine[type] = uses;
        }

        var all = _game.LeaderEfficacies.ToDictionary(u => u.EfficacyType, u => u with { MyUses = mine.GetValueOrDefault(u.EfficacyType) });
        foreach (var (type, uses) in mine)
            all.TryAdd(type, new LeaderEfficacyUse(type, 0, uses, null));
        return all.Values.OrderBy(u => u.EfficacyType).ToList();
    }

    // =====================================================================
    // Mods
    // =====================================================================

    /// <summary>Creates the mod: its passive_skill_sets row, then adds it to mods.json.</summary>
    public ModInfo CreateMod(long modId, string displayName, string passiveName, string description)
    {
        var check = CheckNewModId(modId.ToString());
        if (!check.IsOk) throw new PatchDbException(check.Error!);
        passiveName = RequireName(passiveName);

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            "INSERT INTO passive_skill_sets (id, name, itemized_description, sougou_only_itemized_description, " +
            "kobetu_only_itemized_description, created_at, updated_at) VALUES ($id, $name, $desc, NULL, NULL, $now, $now)",
            ("$id", modId), ("$name", passiveName), ("$desc", NormalizeDescription(description)), ("$now", now)));

        var mod = new ModInfo(modId, string.IsNullOrWhiteSpace(displayName) ? $"{passiveName} – {modId}" : displayName.Trim(), now);
        try
        {
            _mods.Add(mod);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            // Without its mods.json entry the app couldn't see or edit the mod, so undo the set row.
            try
            {
                using var conn = Sql.Open(Path, readOnly: false);
                Sql.Execute(conn, "DELETE FROM passive_skill_sets WHERE id = $id", ("$id", modId));
            }
            catch (Exception undo) when (undo is SqliteException or PatchDbException)
            {
                throw new PatchDbException(
                    $"Couldn't save mods.json ({ex.Message}), and couldn't remove the passive_skill_sets row {modId} " +
                    $"it had just added ({undo.Message}). Restore the backup {LastBackupPath} or delete that row by hand.");
            }
            throw new PatchDbException($"Couldn't save mods.json ({ex.Message}). The mod was not created; nothing was left in the DB.");
        }
        return mod;
    }

    /// <summary>
    /// Changes the mod's names/description: the passive_skill_sets row, and the name of every
    /// passive_skills row of the mod (updated_at is set on each changed row).
    /// </summary>
    public void UpdateMod(long modId, string displayName, string passiveName, string description)
    {
        var owner = RequireMod(modId);
        passiveName = RequireName(passiveName);
        var passiveIds = GetPassives(modId).Select(p => p.Id).ToList();

        var now = _clock.Timestamp();
        Save(conn =>
        {
            Sql.Execute(conn,
                "UPDATE passive_skill_sets SET name = $name, itemized_description = $desc, updated_at = $now WHERE id = $id",
                ("$id", modId), ("$name", passiveName), ("$desc", NormalizeDescription(description)), ("$now", now));
            foreach (var id in passiveIds)
                Sql.Execute(conn, "UPDATE passive_skills SET name = $name, updated_at = $now WHERE id = $id AND name <> $name",
                    ("$id", id), ("$name", passiveName), ("$now", now));
        });

        // A form's display name is its entry in the mod's forms list (V3).
        if (string.IsNullOrWhiteSpace(displayName)) return;
        if (owner.Form is { } form)
        {
            if (displayName.Trim() != form.DisplayName) _mods.UpdateForm(owner.Mod.ModId, form with { DisplayName = displayName.Trim() });
        }
        else if (displayName.Trim() != owner.Mod.DisplayName)
            _mods.Update(owner.Mod with { DisplayName = displayName.Trim() });
    }

    public PassiveSkillSet? GetSet(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn,
            "SELECT id, name, itemized_description, created_at, updated_at FROM passive_skill_sets WHERE id = $id",
            r => new PassiveSkillSet(Sql.Long(r, 0), Sql.TextOrNull(r, 1), Sql.TextOrNull(r, 2), Sql.Text(r, 3), Sql.Text(r, 4)),
            ("$id", modId)).SingleOrDefault();
    }

    /// <summary>The mod's passive rows (linked through its relations), in ID-scheme order.</summary>
    public IReadOnlyList<PassiveRow> GetPassives(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn,
                $"SELECT {Prefixed("ps.")} FROM passive_skills ps " +
                "JOIN passive_skill_set_relations r ON r.passive_skill_id = ps.id WHERE r.passive_skill_set_id = $m",
                ReadPassive, ("$m", modId))
            .Where(p => IdAllocator.BelongsTo(p.Id, modId))
            .OrderBy(p => { IdAllocator.TryGetIndex(p.Id, modId, out var i); return i; })
            .ToList();
    }

    public PassiveRow? GetPassive(long passiveId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn, $"SELECT {PassiveColumns} FROM passive_skills WHERE id = $id", ReadPassive, ("$id", passiveId))
                  .SingleOrDefault();
    }

    public PassiveRelation? GetRelation(long id)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn,
            "SELECT id, passive_skill_set_id, passive_skill_id, created_at, updated_at FROM passive_skill_set_relations WHERE id = $id",
            r => new PassiveRelation(Sql.Long(r, 0), Sql.Long(r, 1), Sql.Long(r, 2), Sql.Text(r, 3), Sql.Text(r, 4)),
            ("$id", id)).SingleOrDefault();
    }

    /// <summary>The mod's own conditions (skill_causalities rows following its ID scheme).</summary>
    public IReadOnlyList<SkillCausality> GetModConditions(long modId) =>
        ReadCausalities().Where(c => IdAllocator.BelongsTo(c.Id, modId))
                         .OrderBy(c => { IdAllocator.TryGetIndex(c.Id, modId, out var i); return i; })
                         .ToList();

    /// <summary>
    /// The IDs the next <paramref name="count"/> new conditions of the mod would get
    /// (the same rule the save uses: after the mod's highest existing condition).
    /// </summary>
    public IReadOnlyList<long> NextConditionIds(long modId, int count)
    {
        var next = IdAllocator.NextIndex(ReadIds("skill_causalities"), modId);
        return Enumerable.Range(0, count).Select(i => IdAllocator.IdFor(modId, next + i)).ToList();
    }

    /// <summary>True when the ID is a condition in the patches DB.</summary>
    public bool HasOwnCondition(long id) => ReadCausalities().Any(c => c.Id == id);

    /// <summary>A condition from the patches DB, else from the game DB, else null.</summary>
    public SkillCausality? FindCondition(long id) =>
        ReadCausalities().FirstOrDefault(c => c.Id == id) ?? _game.GetCausality(id);

    // =====================================================================
    // Passive rows
    // =====================================================================

    /// <summary>
    /// Adds a passive row with the next free ID, its relation row, and any new conditions
    /// (referenced as -1, -2 … in <see cref="PassiveInput.Conditions"/>), all in one save.
    /// </summary>
    public PassiveRow AddPassive(long modId, PassiveInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        RequireMod(modId);
        var name = GetSet(modId)?.Name ?? throw new PatchDbException($"Mod {modId} has no passive_skill_sets row.");
        newConditions ??= [];
        ValidateInput(input, newConditions);

        var passiveId = IdAllocator.NextId(ReadIds("passive_skills").Concat(ReadIds("passive_skill_set_relations")), modId);
        RequireFreeInGame(passiveId, "passive_skills", "passive_skill_set_relations");

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            InsertPassive(conn, passiveId, name, input, conditions, now);
            Sql.Execute(conn,
                "INSERT INTO passive_skill_set_relations (id, passive_skill_set_id, passive_skill_id, created_at, updated_at) " +
                "VALUES ($id, $set, $id, $now, $now)",
                ("$id", passiveId), ("$set", modId), ("$now", now));
        });

        return GetPassive(passiveId)!;
    }

    /// <summary>Edits a passive row (its ID never changes). New conditions are created; unused own conditions removed.</summary>
    public PassiveRow UpdatePassive(long passiveId, PassiveInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        var modId = RequireOwnPassive(passiveId);
        newConditions ??= [];
        ValidateInput(input, newConditions);

        // Nothing to change: no backup, no write, updated_at stays as it is.
        if (newConditions.Count == 0 && GetPassive(passiveId) is { } current && Matches(current, input))
            return current;

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                "UPDATE passive_skills SET exec_timing_type = $exec, exec_game_type = 0, efficacy_type = $eff, " +
                "target_type = $target, sub_target_type_set_id = $sub, passive_skill_effect_id = $effect, " +
                "calc_option = $calc, turn = $turn, is_once = $once, probability = $prob, causality_conditions = $cond, " +
                "eff_value1 = $v1, eff_value2 = $v2, eff_value3 = $v3, efficacy_values = $values, updated_at = $now " +
                "WHERE id = $id",
                [("$id", passiveId), .. PassiveParams(input, conditions), ("$now", now)]);
            DeleteUnusedConditions(conn, modId);
        });

        return GetPassive(passiveId)!;
    }

    /// <summary>
    /// True when saving <paramref name="input"/> over <paramref name="passiveId"/> would change nothing.
    /// </summary>
    public bool IsUnchanged(long passiveId, PassiveInput input) =>
        GetPassive(passiveId) is { } current && Matches(current, input);

    /// <summary>
    /// True when writing the input would leave every column UpdatePassive sets as it is.
    /// Conditions count as equal when they mean the same thing (same tree), even if the
    /// stored JSON is spaced differently; broken stored JSON never matches.
    /// </summary>
    public static bool Matches(PassiveRow row, PassiveInput input)
    {
        var values = string.IsNullOrWhiteSpace(input.EfficacyValues) ? "{}" : input.EfficacyValues.Trim();
        if (row.ExecTimingType != input.ExecTimingType || row.ExecGameType != 0 ||
            row.EfficacyType != input.EfficacyType || row.TargetType != input.TargetType ||
            row.SubTargetTypeSetId != input.SubTargetTypeSetId || row.PassiveSkillEffectId != input.PassiveSkillEffectId ||
            row.CalcOption != input.CalcOption || row.Turn != input.Turn || row.IsOnce != input.IsOnce ||
            row.Probability != input.Probability || row.EffValue1 != input.EffValue1 ||
            row.EffValue2 != input.EffValue2 || row.EffValue3 != input.EffValue3 ||
            row.EfficacyValues != values)
            return false;

        var wanted = ConditionExpression.ToColumnValue(input.Conditions);
        if (row.CausalityConditions == wanted) return true;
        return ConditionExpression.TryFromColumnValue(row.CausalityConditions, out var stored, out _) &&
               ConditionExpression.ToColumnValue(stored) == wanted;
    }

    /// <summary>Deletes a passive row and its relation row, plus any of the mod's own conditions no longer used.</summary>
    public void DeletePassive(long passiveId)
    {
        var modId = RequireOwnPassive(passiveId);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM passive_skills WHERE id = $id", ("$id", passiveId));
            Sql.Execute(conn, "DELETE FROM passive_skill_set_relations WHERE id = $id AND passive_skill_set_id = $m",
                ("$id", passiveId), ("$m", modId));
            DeleteUnusedConditions(conn, modId);
        });
    }

    // =====================================================================
    // Internals
    // =====================================================================

    /// <summary>
    /// One save: take the write lock (fails within ~2 s with a clear message if another program
    /// holds it), back up the DB + mods.json (no backup → no write), then write in one transaction.
    /// Taking the lock first means a locked DB never produces a pointless backup that would push
    /// an older good one out of the kept set.
    /// </summary>
    private void Save(Action<SqliteConnection> work)
    {
        using var conn = Sql.Open(Path, readOnly: false);
        Sql.Execute(conn, "BEGIN IMMEDIATE");
        try
        {
            LastBackupPath = _backups.Backup(Path, _mods.FilePath);
            work(conn);
            Sql.Execute(conn, "COMMIT");
        }
        catch
        {
            try { Sql.Execute(conn, "ROLLBACK"); } catch (SqliteException) { } catch (PatchDbException) { }
            throw;
        }
    }

    private ConditionNode? InsertNewConditions(SqliteConnection conn, long modId, ConditionNode? tree,
        IReadOnlyList<CausalityInput> newConditions, string now)
    {
        if (newConditions.Count == 0) return tree;

        var existing = Sql.Ids(conn, "skill_causalities");
        var gameIds = _game.IdsIn("skill_causalities").ToHashSet();
        var next = IdAllocator.NextIndex(existing, modId);
        var realIds = new long[newConditions.Count];

        for (var i = 0; i < newConditions.Count; i++)
        {
            var id = IdAllocator.IdFor(modId, next + i);
            if (gameIds.Contains(id))
                throw new PatchDbException($"Condition ID {id} already exists in the game DB; refusing to overwrite it.");
            var c = newConditions[i];
            Sql.Execute(conn,
                "INSERT INTO skill_causalities (id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at) " +
                "VALUES ($id, $t, $v1, $v2, $v3, $now, $now)",
                ("$id", id), ("$t", c.CausalityType), ("$v1", c.CauVal1), ("$v2", c.CauVal2), ("$v3", c.CauVal3), ("$now", now));
            realIds[i] = id;
        }

        return tree!.MapIds(id => id < 0 ? realIds[-id - 1] : id);
    }

    private static void InsertPassive(SqliteConnection conn, long id, string name, PassiveInput input,
        ConditionNode? conditions, string now) =>
        Sql.Execute(conn,
            $"INSERT INTO passive_skills ({PassiveColumns}) VALUES ($id, $name, $exec, 0, $eff, $target, $sub, $effect, " +
            "$calc, $turn, $once, $prob, $cond, $v1, $v2, $v3, $values, $now, $now)",
            [("$id", id), ("$name", name), .. PassiveParams(input, conditions), ("$now", now)]);

    private static (string, object?)[] PassiveParams(PassiveInput p, ConditionNode? conditions) =>
    [
        ("$exec", p.ExecTimingType), ("$eff", p.EfficacyType), ("$target", p.TargetType),
        ("$sub", p.SubTargetTypeSetId), ("$effect", p.PassiveSkillEffectId), ("$calc", p.CalcOption),
        ("$turn", p.Turn), ("$once", p.IsOnce ? 1 : 0), ("$prob", p.Probability),
        ("$cond", ConditionExpression.ToColumnValue(conditions)),
        ("$v1", p.EffValue1), ("$v2", p.EffValue2), ("$v3", p.EffValue3),
        ("$values", string.IsNullOrWhiteSpace(p.EfficacyValues) ? "{}" : p.EfficacyValues.Trim()),
    ];

    /// <summary>Tables whose causality_conditions can use the mod's own conditions (the ones the app writes).</summary>
    private static readonly string[] ConditionTables = ["passive_skills", "leader_skills", "specials", "card_specials", "active_skill_sets"];

    /// <summary>
    /// Every table with a causality_conditions column (the app's, plus ones it doesn't write, such as standby skills): a
    /// condition any of them mentions counts as used, so cleanup never removes it.
    /// </summary>
    private static readonly string[] AllConditionTables =
    [
        .. ConditionTables, "dokkan_field_efficacies", "enemy_round_skills", "enemy_skills", "potential_skills", "special_bonuses",
        "support_memory_skills", "standby_skill_sets", "finish_skill_sets",
    ];

    /// <summary>
    /// Removes the own conditions of the whole mod (the base and every form, 3.0.2: they can use each other's) that no row
    /// of <see cref="ConditionTables"/> (passives, leader skills, SA effects, card SA rows, active skills) mentions any more,
    /// in any owner. Matches on the raw text, so even rows with broken JSON keep their conditions.
    /// Built-in game conditions are never touched.
    /// </summary>
    private void DeleteUnusedConditions(SqliteConnection conn, long modId)
    {
        var owners = OwnerIds(modId);
        var own = Sql.Ids(conn, "skill_causalities")
            .Where(id => owners.Any(o => IdAllocator.BelongsTo(id, o)) && !_game.HasCausality(id)).ToList();
        if (own.Count == 0) return;

        var used = UsedConditionIds(conn);
        foreach (var id in own.Where(id => !used.Contains(id)))
            Sql.Execute(conn, "DELETE FROM skill_causalities WHERE id = $id", ("$id", id));
    }

    /// <summary>Every number in any causality_conditions of <see cref="AllConditionTables"/> (every row, every owner).</summary>
    private static HashSet<long> UsedConditionIds(SqliteConnection conn)
    {
        var used = new HashSet<long>();
        foreach (var table in AllConditionTables)
        {
            if (!Sql.TableExists(conn, table)) continue;
            foreach (var t in Sql.Query(conn,
                         $"SELECT causality_conditions FROM {table} WHERE causality_conditions IS NOT NULL AND causality_conditions <> ''",
                         r => Sql.Text(r, 0)))
            foreach (Match m in Regex.Matches(t, @"\d+"))
                if (long.TryParse(m.Value, out var n)) used.Add(n);
        }
        return used;
    }

    private void ValidateInput(PassiveInput input, IReadOnlyList<CausalityInput> newConditions)
    {
        try { using var _ = JsonDocument.Parse(string.IsNullOrWhiteSpace(input.EfficacyValues) ? "{}" : input.EfficacyValues); }
        catch (JsonException) { throw new PatchDbException("efficacy_values isn't valid JSON."); }

        ValidateConditions(input.Conditions, newConditions, "passive");
    }

    /// <summary>Every new condition is used, and every existing one exists in one of the DBs.</summary>
    private void ValidateConditions(ConditionNode? conditions, IReadOnlyList<CausalityInput> newConditions, string what)
    {
        var refs = conditions?.Ids().ToList() ?? [];
        var placeholders = refs.Where(id => id < 0).Distinct().ToList();
        if (placeholders.Any(p => -p > newConditions.Count))
            throw new PatchDbException("The conditions refer to a new condition that wasn't given.");
        if (placeholders.Count != newConditions.Count)
            throw new PatchDbException($"Every new condition must be used in the {what}'s conditions.");

        var known = ReadIds("skill_causalities").ToHashSet();
        foreach (var id in refs.Where(id => id > 0).Distinct())
            if (!known.Contains(id) && !_game.HasCausality(id))
                throw new PatchDbException($"Condition {id} doesn't exist in the patches DB or the game DB.");
    }

    private void RequireFreeInGame(long id, params string[] tables)
    {
        foreach (var t in tables)
            if (_game.IdsIn(t).Contains(id))
                throw new PatchDbException($"ID {id} already exists in the game DB's {t}; refusing to overwrite it.");
    }

    /// <summary>
    /// The mod or form whose rows are changed: <paramref name="id"/> must be one of the app's mods or one of their
    /// forms (V3: a form's tabs work exactly like a mod's, with the form ID). Otherwise refuses.
    /// </summary>
    private ModOwner RequireMod(long id) =>
        _mods.FindOwner(id) ?? throw new PatchDbException($"Mod {id} wasn't created in the app, so it can't be changed.");

    /// <summary>Like <see cref="RequireMod"/>, but only a mod itself, never a form (the leader skill, deleting a mod).</summary>
    private ModInfo RequireBaseMod(long modId)
    {
        var owner = RequireMod(modId);
        if (owner.Form is { } f)
            throw new PatchDbException($"{modId} is form \"{f.DisplayName}\" of mod {owner.Mod.ModId}: use the mod ({owner.Mod.ModId}) for this.");
        return owner.Mod;
    }

    /// <summary>True when the ID is one of the app's mods or one of their forms.</summary>
    private bool IsAppModId(long id) => _mods.FindOwner(id) != null;

    /// <summary>The passive's mod, if it belongs to one of the app's mods. Otherwise refuses.</summary>
    private long RequireOwnPassive(long passiveId)
    {
        var relation = GetRelation(passiveId);
        if (relation == null || GetPassive(passiveId) == null)
            throw new PatchDbException($"Passive {passiveId} wasn't found.");
        var modId = relation.PassiveSkillSetId;
        if (!IsAppModId(modId) || !IdAllocator.BelongsTo(passiveId, modId))
            throw new PatchDbException($"Passive {passiveId} isn't part of a mod created in the app, so it can't be changed.");
        return modId;
    }

    private List<long> ReadIds(string table)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Ids(conn, table);
    }

    private List<SkillCausality> ReadCausalities()
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn,
            "SELECT id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at FROM skill_causalities",
            r => new SkillCausality(Sql.Long(r, 0), Sql.Long(r, 1), Sql.Long(r, 2), Sql.Long(r, 3), Sql.Long(r, 4),
                                    Sql.Text(r, 5), Sql.Text(r, 6)));
    }

    private static PassiveRow ReadPassive(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), Name = Sql.Text(r, 1), ExecTimingType = Sql.Long(r, 2), ExecGameType = Sql.Long(r, 3),
        EfficacyType = Sql.Long(r, 4), TargetType = Sql.Long(r, 5), SubTargetTypeSetId = Sql.Long(r, 6),
        PassiveSkillEffectId = Sql.LongOrNull(r, 7), CalcOption = Sql.Long(r, 8), Turn = Sql.Long(r, 9),
        IsOnce = Sql.Long(r, 10) != 0, Probability = Sql.Long(r, 11), CausalityConditions = Sql.TextOrNull(r, 12),
        EffValue1 = Sql.Long(r, 13), EffValue2 = Sql.Long(r, 14), EffValue3 = Sql.Long(r, 15),
        EfficacyValues = Sql.TextOrNull(r, 16), CreatedAt = Sql.Text(r, 17), UpdatedAt = Sql.Text(r, 18),
    };

    private static string Prefixed(string prefix) =>
        string.Join(", ", PassiveColumns.Split(", ").Select(c => prefix + c));

    private static string RequireName(string passiveName) =>
        string.IsNullOrWhiteSpace(passiveName) ? throw new PatchDbException("The passive name can't be empty.") : passiveName.Trim();

    /// <summary>Existing descriptions use CRLF line breaks; keep that.</summary>
    private static string? NormalizeDescription(string? d) =>
        d == null ? null : d.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
}
