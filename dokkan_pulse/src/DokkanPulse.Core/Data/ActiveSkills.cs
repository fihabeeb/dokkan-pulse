using DokkanPulse.Core.Conditions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>A mod's active_skill_sets row (id = mod ID).</summary>
public sealed record ActiveSkillSetRow
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string EffectDescription { get; init; } = "";
    public string ConditionDescription { get; init; } = "";
    public long Turn { get; init; }
    public long ExecLimit { get; init; }
    public string? CausalityConditions { get; init; }
    public long? UltimateSpecialId { get; init; }
    public long? SpecialViewId { get; init; }
    public long CostumeSpecialViewId { get; init; }
    public long? BgmId { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>The active_skill_sets fields from the form. Conditions: existing IDs, new ones as -1, -2 … (like passives).</summary>
public sealed record ActiveSkillSetInput
{
    public string Name { get; init; } = "";
    public string EffectDescription { get; init; } = "";
    public string ConditionDescription { get; init; } = "";
    public long Turn { get; init; } = 1;
    public long ExecLimit { get; init; } = 1;
    public ConditionNode? Conditions { get; init; }
    /// <summary>The active's attack (ultimate_specials of either DB); null = none (most official actives).</summary>
    public long? UltimateSpecialId { get; init; }
    public long? SpecialViewId { get; init; }
    public long CostumeSpecialViewId { get; init; }
    public long? BgmId { get; init; }
}

/// <summary>An active_skills row: one effect of the active skill.</summary>
public sealed record ActiveSkillRow
{
    public long Id { get; init; }
    public long ActiveSkillSetId { get; init; }
    public long TargetType { get; init; }
    public long? SubTargetTypeSetId { get; init; }
    public long CalcOption { get; init; }
    public long EfficacyType { get; init; }
    public long EffVal1 { get; init; }
    public long EffVal2 { get; init; }
    public long EffVal3 { get; init; }
    public string? EfficacyValues { get; init; }
    public long? ThumbEffectId { get; init; }
    public long? EffectSeId { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>The active_skills fields from the form. Blank optional fields = NULL.</summary>
public sealed record ActiveSkillInput
{
    public long TargetType { get; init; }
    public long? SubTargetTypeSetId { get; init; }
    public long CalcOption { get; init; }
    public long EfficacyType { get; init; }
    public long EffVal1 { get; init; }
    public long EffVal2 { get; init; }
    public long EffVal3 { get; init; }
    /// <summary>Optional JSON (official rows have "{}"); blank = NULL.</summary>
    public string? EfficacyValues { get; init; }
    public long? ThumbEffectId { get; init; }
    public long? EffectSeId { get; init; }
}

/// <summary>A card_active_skills row: which card has the active skill.</summary>
public sealed record CardActiveSkillRow(long Id, long CardId, long ActiveSkillSetId, string CreatedAt, string UpdatedAt);

/// <summary>An ultimate_specials row: an active skill's attack.</summary>
public sealed record UltimateSpecialRow(long Id, string Name, string Description, long IncreaseRate, long AimTarget, string CreatedAt, string UpdatedAt);

/// <summary>The mod's active skill: its set, its effects and its card_active_skills row (null if missing).</summary>
public sealed record ActiveSkill(ActiveSkillSetRow Set, IReadOnlyList<ActiveSkillRow> Effects, CardActiveSkillRow? CardRow);

/// <summary>
/// V2.6: the mod's active skill. active_skill_sets id = mod ID; active_skills and card_active_skills use
/// their prefix counters; the card row is on the awakened card only. The mod may also have its own
/// ultimate special (id = mod ID).
/// </summary>
public sealed partial class PatchDb
{
    private const string ActiveSetColumns = "id, name, effect_description, condition_description, turn, exec_limit, causality_conditions, " +
        "ultimate_special_id, special_view_id, costume_special_view_id, bgm_id, created_at, updated_at";
    private const string ActiveColumns = "id, active_skill_set_id, target_type, sub_target_type_set_id, calc_option, efficacy_type, " +
        "eff_val1, eff_val2, eff_val3, efficacy_values, thumb_effect_id, effect_se_id, created_at, updated_at";
    private const string UltimateColumns = "id, name, description, increase_rate, aim_target, created_at, updated_at";

    // ------------------------------------------------------------------ reading

    public ActiveSkill? GetActiveSkill(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "active_skill_sets")) return null;
        var set = Sql.Query(conn, $"SELECT {ActiveSetColumns} FROM active_skill_sets WHERE id = $id", ReadActiveSet, ("$id", modId)).SingleOrDefault();
        if (set == null) return null;
        var effects = Sql.Query(conn, $"SELECT {ActiveColumns} FROM active_skills WHERE active_skill_set_id = $id", ReadActive, ("$id", modId))
            .OrderBy(r => IdAllocator.TryGetIndex(r.Id, modId, out var i) ? i : int.MaxValue).ThenBy(r => r.Id).ToList();
        var card = Sql.Query(conn, "SELECT id, card_id, active_skill_set_id, created_at, updated_at FROM card_active_skills WHERE card_id = $c AND active_skill_set_id = $id",
            ReadCardActive, ("$c", IdAllocator.AwakenedCardId(modId)), ("$id", modId)).FirstOrDefault();
        return new ActiveSkill(set, effects, card);
    }

    public bool HasActiveSkill(long modId) => GetActiveSkill(modId) != null;

    public ActiveSkillRow? GetActiveEffect(long id)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn, $"SELECT {ActiveColumns} FROM active_skills WHERE id = $id", ReadActive, ("$id", id)).SingleOrDefault();
    }

    public long NextActiveEffectId(long modId) => IdAllocator.NextId(ReadIds("active_skills"), modId);

    /// <summary>The patches DB's ultimate specials (e.g. 449966 "For MY blue fusions").</summary>
    public IReadOnlyList<UltimateSpecialRow> GetUltimateSpecials()
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "ultimate_specials")) return [];
        return Sql.Query(conn, $"SELECT {UltimateColumns} FROM ultimate_specials ORDER BY id", ReadUltimate);
    }

    public UltimateSpecialRow? GetUltimateSpecial(long id) => GetUltimateSpecials().FirstOrDefault(u => u.Id == id);

    // ------------------------------------------------------------------ the set

    /// <summary>
    /// Makes the active skill: active_skill_sets (id = mod ID), its card_active_skills row on the awakened
    /// card, and any new conditions, in one save.
    /// </summary>
    public ActiveSkill CreateActiveSkill(long modId, ActiveSkillSetInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        RequireMod(modId);
        var awakened = RequireActiveCards(modId);
        newConditions ??= [];
        ValidateActiveSet(input, newConditions);
        if (GetActiveSkill(modId) != null) throw new PatchDbException($"Mod {modId} already has an active skill.");
        RequireFree(modId, "active_skill_sets");
        var cardRowId = NextCardActiveId(modId, awakened);

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                $"INSERT INTO active_skill_sets ({ActiveSetColumns}) VALUES ($id, $name, $edesc, $cdesc, $turn, $limit, $cond, $ult, $view, $costume, $bgm, $now, $now)",
                [("$id", modId), .. ActiveSetParams(input, conditions), ("$now", now)]);
            InsertCardActive(conn, cardRowId, awakened, modId, now);
        });
        return GetActiveSkill(modId)!;
    }

    /// <summary>Writes the set (and adds its card row if it went missing). False (nothing written) if nothing changed.</summary>
    public bool UpdateActiveSkill(long modId, ActiveSkillSetInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        RequireMod(modId);
        var awakened = RequireActiveCards(modId);
        newConditions ??= [];
        ValidateActiveSet(input, newConditions);
        var current = GetActiveSkill(modId) ?? throw new PatchDbException($"Mod {modId} has no active skill yet.");
        var setChanged = newConditions.Count > 0 || !Matches(current.Set, input);
        if (!setChanged && current.CardRow != null) return false;
        var cardRowId = current.CardRow == null ? NextCardActiveId(modId, awakened) : 0;

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            if (setChanged)
                Sql.Execute(conn,
                    "UPDATE active_skill_sets SET name = $name, effect_description = $edesc, condition_description = $cdesc, turn = $turn, " +
                    "exec_limit = $limit, causality_conditions = $cond, ultimate_special_id = $ult, special_view_id = $view, " +
                    "costume_special_view_id = $costume, bgm_id = $bgm, updated_at = $now WHERE id = $id",
                    [("$id", modId), .. ActiveSetParams(input, conditions), ("$now", now)]);
            if (cardRowId != 0) InsertCardActive(conn, cardRowId, awakened, modId, now);
            DeleteUnusedConditions(conn, modId);
        });
        return true;
    }

    /// <summary>
    /// True when the mod has its own ultimate special (id = mod ID) and no active skill other than the
    /// mod's own uses it, so <see cref="DeleteActiveSkill"/> may delete it too.
    /// </summary>
    public bool CanDeleteOwnUltimateSpecial(long modId)
    {
        if (GetUltimateSpecial(modId) == null) return false;
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Scalar<long>(conn, "SELECT count(*) FROM active_skill_sets WHERE ultimate_special_id = $u AND id <> $m",
            ("$u", modId), ("$m", modId)) == 0;
    }

    /// <summary>
    /// Removes the active skill: its set, effects and card_active_skills row, then unused own conditions.
    /// With <paramref name="alsoUltimateSpecial"/>, the mod's own ultimate special too (only if nothing else uses it).
    /// </summary>
    public void DeleteActiveSkill(long modId, bool alsoUltimateSpecial = false)
    {
        RequireMod(modId);
        if (GetActiveSkill(modId) == null) throw new PatchDbException($"Mod {modId} has no active skill.");
        var deleteUltimate = alsoUltimateSpecial && CanDeleteOwnUltimateSpecial(modId);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM active_skills WHERE active_skill_set_id = $m", ("$m", modId));
            Sql.Execute(conn, "DELETE FROM card_active_skills WHERE active_skill_set_id = $m AND card_id IN ($a, $b)",
                ("$m", modId), ("$a", IdAllocator.BaseCardId(modId)), ("$b", IdAllocator.AwakenedCardId(modId)));
            Sql.Execute(conn, "DELETE FROM active_skill_sets WHERE id = $m", ("$m", modId));
            DeleteOwnBattleParams(conn, modId);                // its transformation's params went with the 103 row (V3.3)
            if (deleteUltimate) Sql.Execute(conn, "DELETE FROM ultimate_specials WHERE id = $m", ("$m", modId));
            DeleteUnusedConditions(conn, modId);
        });
    }

    // ------------------------------------------------------------------ the mod's own ultimate special

    /// <summary>Makes the mod's ultimate special (id = mod ID, aim_target 0). Refuses if that ID exists in either DB.</summary>
    public UltimateSpecialRow CreateUltimateSpecial(long modId, string name, string description, long increaseRate)
    {
        RequireMod(modId);
        name = RequireUltimateName(name);
        if (_game.UltimateSpecials.Find(modId) != null)
            throw new PatchDbException($"ultimate_specials {modId} already exists in the game DB; refusing to overwrite it.");
        if (GetUltimateSpecial(modId) != null)
            throw new PatchDbException($"ultimate_specials {modId} already exists in the patches DB.");

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            $"INSERT INTO ultimate_specials ({UltimateColumns}) VALUES ($id, $name, $desc, $rate, 0, $now, $now)",
            ("$id", modId), ("$name", name), ("$desc", NormalizeDescription(description) ?? ""), ("$rate", increaseRate), ("$now", now)));
        return GetUltimateSpecial(modId)!;
    }

    /// <summary>Edits the mod's own ultimate special. False (nothing written) if unchanged.</summary>
    public bool UpdateUltimateSpecial(long modId, string name, string description, long increaseRate)
    {
        RequireMod(modId);
        name = RequireUltimateName(name);
        var current = GetUltimateSpecial(modId) ?? throw new PatchDbException($"Mod {modId} has no ultimate special of its own.");
        var desc = NormalizeDescription(description) ?? "";
        if (current.Name == name && current.Description == desc && current.IncreaseRate == increaseRate) return false;

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            "UPDATE ultimate_specials SET name = $name, description = $desc, increase_rate = $rate, updated_at = $now WHERE id = $id",
            ("$id", modId), ("$name", name), ("$desc", desc), ("$rate", increaseRate), ("$now", now)));
        return true;
    }

    // ------------------------------------------------------------------ effects

    public ActiveSkillRow AddActiveEffect(long modId, ActiveSkillInput input)
    {
        RequireMod(modId);
        if (GetActiveSkill(modId) == null) throw new PatchDbException("Create the active skill first.");
        RefuseTransformationEffect(input.EfficacyType);
        ValidateActiveEffect(input);
        var id = NextActiveEffectId(modId);
        RequireFree(id, "active_skills");

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            $"INSERT INTO active_skills ({ActiveColumns}) VALUES ($id, $set, $target, $sub, $calc, $eff, $v1, $v2, $v3, $values, $thumb, $se, $now, $now)",
            [("$id", id), ("$set", modId), .. ActiveParams(input), ("$now", now)]));
        return GetActiveEffect(id)!;
    }

    public ActiveSkillRow UpdateActiveEffect(long id, ActiveSkillInput input)
    {
        RequireOwnActiveEffect(id);
        RefuseTransformationEffect(input.EfficacyType);
        ValidateActiveEffect(input);
        var current = GetActiveEffect(id)!;
        if (Matches(current, input)) return current;

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            "UPDATE active_skills SET target_type = $target, sub_target_type_set_id = $sub, calc_option = $calc, efficacy_type = $eff, " +
            "eff_val1 = $v1, eff_val2 = $v2, eff_val3 = $v3, efficacy_values = $values, thumb_effect_id = $thumb, effect_se_id = $se, " +
            "updated_at = $now WHERE id = $id",
            [("$id", id), .. ActiveParams(input), ("$now", now)]));
        return GetActiveEffect(id)!;
    }

    public bool IsActiveEffectUnchanged(long id, ActiveSkillInput input) => GetActiveEffect(id) is { } current && Matches(current, input);

    public void DeleteActiveEffect(long id)
    {
        RequireOwnActiveEffect(id);
        if (GetActiveEffect(id)!.EfficacyType == Transformation)
            throw new PatchDbException("This is the transformation: remove it in the Transformation section.");
        Save(conn => Sql.Execute(conn, "DELETE FROM active_skills WHERE id = $id", ("$id", id)));
    }

    // ------------------------------------------------------------------ comparisons

    public static bool Matches(ActiveSkillSetRow row, ActiveSkillSetInput input) =>
        row.Name == input.Name.Trim() &&
        row.EffectDescription == (NormalizeDescription(input.EffectDescription) ?? "") &&
        row.ConditionDescription == (NormalizeDescription(input.ConditionDescription) ?? "") &&
        row.Turn == input.Turn && row.ExecLimit == input.ExecLimit &&
        row.UltimateSpecialId == input.UltimateSpecialId && row.SpecialViewId == input.SpecialViewId &&
        row.CostumeSpecialViewId == input.CostumeSpecialViewId && row.BgmId == input.BgmId &&
        SameConditions(row.CausalityConditions, input.Conditions);

    public static bool Matches(ActiveSkillRow row, ActiveSkillInput input) =>
        row.TargetType == input.TargetType && row.SubTargetTypeSetId == input.SubTargetTypeSetId &&
        row.CalcOption == input.CalcOption && row.EfficacyType == input.EfficacyType &&
        row.EffVal1 == input.EffVal1 && row.EffVal2 == input.EffVal2 && row.EffVal3 == input.EffVal3 &&
        SameOptionalJson(row.EfficacyValues, input.EfficacyValues) &&
        row.ThumbEffectId == input.ThumbEffectId && row.EffectSeId == input.EffectSeId;

    private static bool SameOptionalJson(string? stored, string? wanted)
    {
        var a = string.IsNullOrWhiteSpace(stored) ? null : stored.Trim();
        var b = string.IsNullOrWhiteSpace(wanted) ? null : wanted.Trim();
        return LeaderValues.SameJson(a, b);
    }

    // ------------------------------------------------------------------ internals

    /// <summary>Both cards must exist; returns the awakened card's ID (the one that gets the active skill).</summary>
    private long RequireActiveCards(long modId)
    {
        var (c0, c1) = GetCards(modId);
        if (c0 == null || c1 == null) throw new PatchDbException("Create the cards first: the active skill goes on the awakened card.");
        return c1.Id;
    }

    /// <summary>The next card_active_skills ID, after checking the awakened card has no active skill row yet (card_id is UNIQUE).</summary>
    private long NextCardActiveId(long modId, long awakenedCardId)
    {
        using (var conn = Sql.Open(Path, readOnly: true))
        {
            var other = Sql.Query(conn, "SELECT active_skill_set_id FROM card_active_skills WHERE card_id = $c", r => Sql.Long(r, 0), ("$c", awakenedCardId));
            if (other.Count > 0)
                throw new PatchDbException($"Card {awakenedCardId} already has an active skill row (set {other[0]}) in card_active_skills.");
        }
        var id = IdAllocator.NextId(ReadIds("card_active_skills"), modId);
        RequireFree(id, "card_active_skills");
        return id;
    }

    private static void InsertCardActive(SqliteConnection conn, long id, long cardId, long setId, string now) =>
        Sql.Execute(conn,
            "INSERT INTO card_active_skills (id, card_id, active_skill_set_id, created_at, updated_at) VALUES ($id, $card, $set, $now, $now)",
            ("$id", id), ("$card", cardId), ("$set", setId), ("$now", now));

    private void ValidateActiveSet(ActiveSkillSetInput input, IReadOnlyList<CausalityInput> newConditions)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new PatchDbException("The active skill's name can't be empty.");
        if (input.ExecLimit < 0 || input.Turn < 0) throw new PatchDbException("turn and exec_limit can't be negative.");
        ValidateConditions(input.Conditions, newConditions, "active skill");
    }

    private static void ValidateActiveEffect(ActiveSkillInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.EfficacyValues) && !LeaderValues.IsValidJson(input.EfficacyValues))
            throw new PatchDbException("efficacy_values isn't valid JSON (leave it blank for NULL).");
    }

    private long RequireOwnActiveEffect(long id)
    {
        var row = GetActiveEffect(id) ?? throw new PatchDbException($"Active skill effect {id} wasn't found.");
        var modId = row.ActiveSkillSetId;
        if (!IsAppModId(modId) || !IdAllocator.BelongsTo(id, modId))
            throw new PatchDbException($"Active skill effect {id} isn't part of a mod created in the app, so it can't be changed.");
        if (row.EfficacyType == Transformation)
            throw new PatchDbException("This is the transformation: change it in the Transformation section.");
        return modId;
    }

    private static string RequireUltimateName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw new PatchDbException("The ultimate special's name can't be empty.") : name.Trim();

    private static (string, object?)[] ActiveSetParams(ActiveSkillSetInput s, ConditionNode? conditions) =>
    [
        ("$name", s.Name.Trim()), ("$edesc", NormalizeDescription(s.EffectDescription) ?? ""),
        ("$cdesc", NormalizeDescription(s.ConditionDescription) ?? ""), ("$turn", s.Turn), ("$limit", s.ExecLimit),
        ("$cond", ConditionExpression.ToColumnValue(conditions)), ("$ult", s.UltimateSpecialId), ("$view", s.SpecialViewId),
        ("$costume", s.CostumeSpecialViewId), ("$bgm", s.BgmId),
    ];

    private static (string, object?)[] ActiveParams(ActiveSkillInput a) =>
    [
        ("$target", a.TargetType), ("$sub", a.SubTargetTypeSetId), ("$calc", a.CalcOption), ("$eff", a.EfficacyType),
        ("$v1", a.EffVal1), ("$v2", a.EffVal2), ("$v3", a.EffVal3),
        ("$values", string.IsNullOrWhiteSpace(a.EfficacyValues) ? null : a.EfficacyValues.Trim()),
        ("$thumb", a.ThumbEffectId), ("$se", a.EffectSeId),
    ];

    private static ActiveSkillSetRow ReadActiveSet(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), Name = Sql.Text(r, 1), EffectDescription = Sql.Text(r, 2), ConditionDescription = Sql.Text(r, 3),
        Turn = Sql.Long(r, 4), ExecLimit = Sql.Long(r, 5), CausalityConditions = BlankToNull(Sql.TextOrNull(r, 6)),
        UltimateSpecialId = LongOrBlank(r, 7), SpecialViewId = LongOrBlank(r, 8), CostumeSpecialViewId = Sql.Long(r, 9),
        BgmId = LongOrBlank(r, 10), CreatedAt = Sql.Text(r, 11), UpdatedAt = Sql.Text(r, 12),
    };

    /// <summary>Reads an active_skills row; '' in an integer or JSON column (old hand-made rows) reads as NULL.</summary>
    private static ActiveSkillRow ReadActive(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), ActiveSkillSetId = Sql.Long(r, 1), TargetType = Sql.Long(r, 2), SubTargetTypeSetId = LongOrBlank(r, 3),
        CalcOption = Sql.Long(r, 4), EfficacyType = Sql.Long(r, 5), EffVal1 = Sql.Long(r, 6), EffVal2 = Sql.Long(r, 7), EffVal3 = Sql.Long(r, 8),
        EfficacyValues = BlankToNull(Sql.TextOrNull(r, 9)), ThumbEffectId = LongOrBlank(r, 10), EffectSeId = LongOrBlank(r, 11),
        CreatedAt = Sql.Text(r, 12), UpdatedAt = Sql.Text(r, 13),
    };

    private static CardActiveSkillRow ReadCardActive(SqliteDataReader r) =>
        new(Sql.Long(r, 0), Sql.Long(r, 1), Sql.Long(r, 2), Sql.Text(r, 3), Sql.Text(r, 4));

    private static UltimateSpecialRow ReadUltimate(SqliteDataReader r) =>
        new(Sql.Long(r, 0), Sql.Text(r, 1), Sql.Text(r, 2), Sql.Long(r, 3), Sql.Long(r, 4), Sql.Text(r, 5), Sql.Text(r, 6));

    private static string? BlankToNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
