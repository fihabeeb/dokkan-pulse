using DokkanPulse.Core.Conditions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>A special_sets row: the Super Attack itself.</summary>
public sealed record SpecialSetRow(long Id, string Name, string Description, string? CausalityDescription,
    long AimTarget, long IncreaseRate, long LvBonus, long IsInactive, string CreatedAt, string UpdatedAt);

/// <summary>The special_sets fields from the form.</summary>
public sealed record SpecialSetInput
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Blank = NULL.</summary>
    public string? CausalityDescription { get; init; }
    public long AimTarget { get; init; }
    public long IncreaseRate { get; init; }
    public long LvBonus { get; init; }
    public long IsInactive { get; init; }
}

/// <summary>A specials row: one effect of a Super Attack.</summary>
public sealed record SpecialRow
{
    public long Id { get; init; }
    public long SpecialSetId { get; init; }
    public string Type { get; init; } = SuperAttackDefaults.NormalEfficacy;
    public long EfficacyType { get; init; }
    public long TargetType { get; init; }
    public long CalcOption { get; init; }
    public long Turn { get; init; }
    public long Prob { get; init; }
    public string? CausalityConditions { get; init; }
    public long EffValue1 { get; init; }
    public long EffValue2 { get; init; }
    public long EffValue3 { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>The specials fields from the form. Conditions: existing IDs, new ones as -1, -2 … (like passives).</summary>
public sealed record SpecialInput
{
    public string Type { get; init; } = SuperAttackDefaults.NormalEfficacy;
    public long EfficacyType { get; init; }
    public long TargetType { get; init; }
    public long CalcOption { get; init; }
    public long Turn { get; init; }
    public long Prob { get; init; } = 100;
    public long EffValue1 { get; init; }
    public long EffValue2 { get; init; }
    public long EffValue3 { get; init; }
    public ConditionNode? Conditions { get; init; }
}

/// <summary>A card_specials row: a Super Attack on one card.</summary>
public sealed record CardSpecialRow
{
    public long Id { get; init; }
    public long CardId { get; init; }
    public long SpecialSetId { get; init; }
    public long? Priority { get; init; }
    public string Style { get; init; } = "";
    public long LvStart { get; init; }
    public long EballNumStart { get; init; }
    public long ViewId { get; init; }
    public long CardCostumeConditionId { get; init; }
    public long SpecialBonusId1 { get; init; }
    public long SpecialBonusLv1 { get; init; }
    public long BonusViewId1 { get; init; }
    public long SpecialBonusId2 { get; init; }
    public long SpecialBonusLv2 { get; init; }
    public long BonusViewId2 { get; init; }
    public string? CausalityConditions { get; init; }
    public long? SpecialAssetId { get; init; }
    public long DetailViewPriority { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>
/// The card_specials fields from the form, for both cards at once: everything is shared except
/// view_id (one per card). Conditions apply to both rows.
/// </summary>
public sealed record CardSpecialInput
{
    public long Priority { get; init; }
    public string Style { get; init; } = SuperAttackDefaults.Normal;
    public long LvStart { get; init; }
    public long EballNumStart { get; init; } = 12;
    public long BaseViewId { get; init; }
    public long AwakenedViewId { get; init; }
    public long CardCostumeConditionId { get; init; }
    public long SpecialBonusId1 { get; init; } = 5;
    public long SpecialBonusLv1 { get; init; } = 20;
    public long BonusViewId1 { get; init; }
    public long SpecialBonusId2 { get; init; }
    public long SpecialBonusLv2 { get; init; }
    public long BonusViewId2 { get; init; }
    public ConditionNode? Conditions { get; init; }
    public long? SpecialAssetId { get; init; }
    public long DetailViewPriority { get; init; }
}

/// <summary>One Super Attack of a mod: its set, effects, and its row on each card (null if missing).</summary>
public sealed record SuperAttack(SpecialSetRow Set, IReadOnlyList<SpecialRow> Effects, CardSpecialRow? Base, CardSpecialRow? Awakened);

public static class SuperAttackDefaults
{
    public const string NormalEfficacy = "Special::NormalEfficacySpecial";
    public const string ExtraEfficacy = "Special::ExtraEfficacySpecial";
    public static readonly IReadOnlyList<string> EffectTypes = [NormalEfficacy, ExtraEfficacy];

    public const string Normal = "Normal";
    public static readonly IReadOnlyList<string> Styles = [Normal, "Hyper", "Extra", "Condition", "FullPower"];

    /// <summary>The 1 card's view_id when not chosen: the 0 card's + 1 (what most of the existing mods do).</summary>
    public static long AwakenedView(long baseView) => baseView + 1;
}

/// <summary>
/// V2.5: the mod's Super Attacks. special_sets, specials and card_specials each use their own prefix
/// counter; specials are shared by all the mod's sets; card_specials go 0 card then 1 card for each SA.
/// </summary>
public sealed partial class PatchDb
{
    private const string SetColumns = "id, name, description, causality_description, aim_target, increase_rate, lv_bonus, is_inactive, created_at, updated_at";
    private const string SpecialColumns = "id, special_set_id, type, efficacy_type, target_type, calc_option, turn, prob, causality_conditions, eff_value1, eff_value2, eff_value3, created_at, updated_at";
    private const string CardSpecialColumns = "id, card_id, special_set_id, priority, style, lv_start, eball_num_start, view_id, card_costume_condition_id, " +
        "special_bonus_id1, special_bonus_lv1, bonus_view_id1, special_bonus_id2, special_bonus_lv2, bonus_view_id2, causality_conditions, " +
        "special_asset_id, detail_view_priority, created_at, updated_at";

    /// <summary>
    /// The mod's Super Attacks: the sets its cards' card_specials point to, plus any special_sets in the
    /// mod's ID scheme, in the order of their card_specials rows (then set ID).
    /// </summary>
    public IReadOnlyList<SuperAttack> GetSuperAttacks(long modId)
    {
        var c0 = IdAllocator.BaseCardId(modId);
        var c1 = IdAllocator.AwakenedCardId(modId);
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "special_sets")) return [];

        var cardRows = Sql.Query(conn, $"SELECT {CardSpecialColumns} FROM card_specials WHERE card_id IN ($a, $b)", ReadCardSpecial,
                ("$a", c0), ("$b", c1))
            .OrderBy(r => IdAllocator.TryGetIndex(r.Id, modId, out var i) ? i : int.MaxValue).ThenBy(r => r.Id).ToList();
        var setIds = cardRows.Select(r => r.SpecialSetId)
            .Concat(Sql.Ids(conn, "special_sets").Where(id => IdAllocator.BelongsTo(id, modId)).Order())
            .Distinct().ToList();

        var result = new List<SuperAttack>();
        foreach (var setId in setIds)
        {
            var set = Sql.Query(conn, $"SELECT {SetColumns} FROM special_sets WHERE id = $id", ReadSet, ("$id", setId)).SingleOrDefault();
            if (set == null) continue;
            var effects = Sql.Query(conn, $"SELECT {SpecialColumns} FROM specials WHERE special_set_id = $id", ReadSpecial, ("$id", setId))
                .OrderBy(r => IdAllocator.TryGetIndex(r.Id, modId, out var i) ? i : int.MaxValue).ThenBy(r => r.Id).ToList();
            result.Add(new SuperAttack(set, effects,
                cardRows.FirstOrDefault(r => r.SpecialSetId == setId && r.CardId == c0),
                cardRows.FirstOrDefault(r => r.SpecialSetId == setId && r.CardId == c1)));
        }
        return result;
    }

    public SuperAttack? GetSuperAttack(long setId)
    {
        var modId = ModOfSet(setId);
        return modId == null ? null : GetSuperAttacks(modId.Value).FirstOrDefault(s => s.Set.Id == setId);
    }

    public SpecialRow? GetSpecial(long id)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn, $"SELECT {SpecialColumns} FROM specials WHERE id = $id", ReadSpecial, ("$id", id)).SingleOrDefault();
    }

    /// <summary>The IDs the next SA would get: its set, and its card_specials rows on card 0 and card 1.</summary>
    public (long Set, long Base, long Awakened) NextSuperAttackIds(long modId)
    {
        var set = IdAllocator.NextId(ReadIds("special_sets"), modId);
        var next = IdAllocator.NextIndex(ReadIds("card_specials"), modId);
        return (set, IdAllocator.IdFor(modId, next), IdAllocator.IdFor(modId, next + 1));
    }

    public long NextSpecialId(long modId) => IdAllocator.NextId(ReadIds("specials"), modId);

    /// <summary>
    /// Adds an SA: its special_sets row and a card_specials row on each card (0 card first), plus any
    /// new conditions of the card rows, in one save. Returns the new set ID.
    /// </summary>
    public long AddSuperAttack(long modId, SpecialSetInput set, CardSpecialInput cards, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        RequireMod(modId);
        var (c0, c1) = GetCards(modId);
        if (c0 == null || c1 == null) throw new PatchDbException("Create the cards first: Super Attacks go on both cards.");
        newConditions ??= [];
        ValidateSuperAttack(set, cards, newConditions);

        var (setId, row0, row1) = NextSuperAttackIds(modId);
        RequireFree(setId, "special_sets");
        RequireFree(row0, "card_specials");
        RequireFree(row1, "card_specials");

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, cards.Conditions, newConditions, now);
            Sql.Execute(conn,
                $"INSERT INTO special_sets ({SetColumns}) VALUES ($id, $name, $desc, $cdesc, $aim, $rate, $lvb, $inactive, $now, $now)",
                [("$id", setId), .. SetParams(set), ("$now", now)]);
            InsertCardSpecial(conn, row0, c0.Id, setId, cards, cards.BaseViewId, conditions, now);
            InsertCardSpecial(conn, row1, c1.Id, setId, cards, cards.AwakenedViewId, conditions, now);
        });
        return setId;
    }

    /// <summary>
    /// Writes the SA's set row and both card rows in one save. A missing card row is added (next ID).
    /// False (nothing written) if nothing changed.
    /// </summary>
    public bool UpdateSuperAttack(long setId, SpecialSetInput set, CardSpecialInput cards, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        var modId = RequireOwnSet(setId);
        newConditions ??= [];
        ValidateSuperAttack(set, cards, newConditions);
        var sa = GetSuperAttack(setId)!;
        var (c0, c1) = GetCards(modId);
        if (c0 == null || c1 == null) throw new PatchDbException("Create the cards first: Super Attacks go on both cards.");

        if (newConditions.Count == 0 && Matches(sa.Set, set) &&
            sa.Base != null && Matches(sa.Base, cards, cards.BaseViewId) &&
            sa.Awakened != null && Matches(sa.Awakened, cards, cards.AwakenedViewId))
            return false;

        var next = IdAllocator.NextIndex(ReadIds("card_specials"), modId);
        var newRow0 = sa.Base == null ? IdAllocator.IdFor(modId, next++) : 0;
        var newRow1 = sa.Awakened == null ? IdAllocator.IdFor(modId, next) : 0;
        if (newRow0 != 0) RequireFree(newRow0, "card_specials");
        if (newRow1 != 0) RequireFree(newRow1, "card_specials");

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, cards.Conditions, newConditions, now);
            if (!Matches(sa.Set, set))
                Sql.Execute(conn,
                    "UPDATE special_sets SET name = $name, description = $desc, causality_description = $cdesc, aim_target = $aim, " +
                    "increase_rate = $rate, lv_bonus = $lvb, is_inactive = $inactive, updated_at = $now WHERE id = $id",
                    [("$id", setId), .. SetParams(set), ("$now", now)]);
            WriteCardSpecial(conn, sa.Base, newRow0, c0.Id, setId, cards, cards.BaseViewId, conditions, now);
            WriteCardSpecial(conn, sa.Awakened, newRow1, c1.Id, setId, cards, cards.AwakenedViewId, conditions, now);
            DeleteUnusedConditions(conn, modId);
        });
        return true;
    }

    /// <summary>Deletes the SA: its set, all its effects, and its card_specials rows; then unused own conditions.</summary>
    public void DeleteSuperAttack(long setId)
    {
        var modId = RequireOwnSet(setId);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM specials WHERE special_set_id = $s", ("$s", setId));
            Sql.Execute(conn, "DELETE FROM card_specials WHERE special_set_id = $s AND card_id IN ($a, $b)",
                ("$s", setId), ("$a", IdAllocator.BaseCardId(modId)), ("$b", IdAllocator.AwakenedCardId(modId)));
            Sql.Execute(conn, "DELETE FROM special_sets WHERE id = $s", ("$s", setId));
            DeleteUnusedConditions(conn, modId);
        });
    }

    /// <summary>Adds an effect to the SA with the mod's next specials ID (one counter for all its SAs).</summary>
    public SpecialRow AddSpecial(long setId, SpecialInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        var modId = RequireOwnSet(setId);
        newConditions ??= [];
        ValidateSpecial(input, newConditions);
        var id = NextSpecialId(modId);
        RequireFree(id, "specials");

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                $"INSERT INTO specials ({SpecialColumns}) VALUES ($id, $set, $type, $eff, $target, $calc, $turn, $prob, $cond, $v1, $v2, $v3, $now, $now)",
                [("$id", id), ("$set", setId), .. SpecialParams(input, conditions), ("$now", now)]);
        });
        return GetSpecial(id)!;
    }

    public SpecialRow UpdateSpecial(long id, SpecialInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        var (modId, _) = RequireOwnSpecial(id);
        newConditions ??= [];
        ValidateSpecial(input, newConditions);
        if (newConditions.Count == 0 && GetSpecial(id) is { } current && Matches(current, input)) return current;

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                "UPDATE specials SET type = $type, efficacy_type = $eff, target_type = $target, calc_option = $calc, turn = $turn, " +
                "prob = $prob, causality_conditions = $cond, eff_value1 = $v1, eff_value2 = $v2, eff_value3 = $v3, updated_at = $now WHERE id = $id",
                [("$id", id), .. SpecialParams(input, conditions), ("$now", now)]);
            DeleteUnusedConditions(conn, modId);
        });
        return GetSpecial(id)!;
    }

    public bool IsSpecialUnchanged(long id, SpecialInput input) => GetSpecial(id) is { } current && Matches(current, input);

    public void DeleteSpecial(long id)
    {
        var (modId, _) = RequireOwnSpecial(id);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM specials WHERE id = $id", ("$id", id));
            DeleteUnusedConditions(conn, modId);
        });
    }

    // ------------------------------------------------------------------ comparisons

    public static bool Matches(SpecialSetRow row, SpecialSetInput input) =>
        row.Name == input.Name.Trim() && row.Description == (NormalizeDescription(input.Description) ?? "") &&
        (row.CausalityDescription ?? "") == (NormalizeOptional(input.CausalityDescription) ?? "") &&
        row.AimTarget == input.AimTarget && row.IncreaseRate == input.IncreaseRate &&
        row.LvBonus == input.LvBonus && row.IsInactive == input.IsInactive;

    public static bool Matches(SpecialRow row, SpecialInput input) =>
        row.Type == input.Type && row.EfficacyType == input.EfficacyType && row.TargetType == input.TargetType &&
        row.CalcOption == input.CalcOption && row.Turn == input.Turn && row.Prob == input.Prob &&
        row.EffValue1 == input.EffValue1 && row.EffValue2 == input.EffValue2 && row.EffValue3 == input.EffValue3 &&
        SameConditions(row.CausalityConditions, input.Conditions);

    public static bool Matches(CardSpecialRow row, CardSpecialInput input, long viewId) =>
        row.Priority == input.Priority && row.Style == input.Style && row.LvStart == input.LvStart &&
        row.EballNumStart == input.EballNumStart && row.ViewId == viewId &&
        row.CardCostumeConditionId == input.CardCostumeConditionId &&
        row.SpecialBonusId1 == input.SpecialBonusId1 && row.SpecialBonusLv1 == input.SpecialBonusLv1 && row.BonusViewId1 == input.BonusViewId1 &&
        row.SpecialBonusId2 == input.SpecialBonusId2 && row.SpecialBonusLv2 == input.SpecialBonusLv2 && row.BonusViewId2 == input.BonusViewId2 &&
        row.SpecialAssetId == input.SpecialAssetId && row.DetailViewPriority == input.DetailViewPriority &&
        SameConditions(row.CausalityConditions, input.Conditions);

    /// <summary>Stored conditions mean the same as the tree ('' and NULL both mean none).</summary>
    private static bool SameConditions(string? stored, ConditionNode? wanted)
    {
        var w = ConditionExpression.ToColumnValue(wanted);
        if (string.IsNullOrWhiteSpace(stored)) return w == null;
        if (stored == w) return true;
        return ConditionExpression.TryFromColumnValue(stored, out var node, out _) && ConditionExpression.ToColumnValue(node) == w;
    }

    // ------------------------------------------------------------------ internals

    private void ValidateSuperAttack(SpecialSetInput set, CardSpecialInput cards, IReadOnlyList<CausalityInput> newConditions)
    {
        if (string.IsNullOrWhiteSpace(set.Name)) throw new PatchDbException("The Super Attack's name can't be empty.");
        if (!SuperAttackDefaults.Styles.Contains(cards.Style))
            throw new PatchDbException($"style must be one of {string.Join(", ", SuperAttackDefaults.Styles)}.");
        if (cards.BaseViewId <= 0 || cards.AwakenedViewId <= 0) throw new PatchDbException("Choose the SA animation (view_id) for both cards.");
        ValidateConditions(cards.Conditions, newConditions, "Super Attack");
    }

    private void ValidateSpecial(SpecialInput input, IReadOnlyList<CausalityInput> newConditions)
    {
        if (!SuperAttackDefaults.EffectTypes.Contains(input.Type))
            throw new PatchDbException($"type must be {string.Join(" or ", SuperAttackDefaults.EffectTypes)}.");
        ValidateConditions(input.Conditions, newConditions, "effect");
    }

    /// <summary>A new ID must not exist in either DB (the patches DB check guards against rows made by hand).</summary>
    private void RequireFree(long id, string table)
    {
        RequireFreeInGame(id, table);
        if (ReadIds(table).Contains(id))
            throw new PatchDbException($"ID {id} already exists in the patches DB's {table}; refusing to overwrite it.");
    }

    /// <summary>The app mod a special_sets ID belongs to (by its ID scheme), or null.</summary>
    private long? ModOfSet(long setId) =>
        IdAllocator.BlockedModId(IdScheme.Prefix, setId) is { } m && _mods.Find(m) != null && IdAllocator.BelongsTo(setId, m) ? m : null;

    private long RequireOwnSet(long setId)
    {
        var modId = ModOfSet(setId) ?? throw new PatchDbException($"Super Attack {setId} isn't part of a mod created in the app, so it can't be changed.");
        using var conn = Sql.Open(Path, readOnly: true);
        if (Sql.Scalar<long>(conn, "SELECT count(*) FROM special_sets WHERE id = $id", ("$id", setId)) == 0)
            throw new PatchDbException($"Super Attack {setId} wasn't found.");
        return modId;
    }

    private (long ModId, long SetId) RequireOwnSpecial(long id)
    {
        var row = GetSpecial(id) ?? throw new PatchDbException($"Effect {id} wasn't found.");
        var modId = RequireOwnSet(row.SpecialSetId);
        if (!IdAllocator.BelongsTo(id, modId)) throw new PatchDbException($"Effect {id} isn't in mod {modId}'s ID scheme, so it can't be changed.");
        return (modId, row.SpecialSetId);
    }

    private static (string, object?)[] SetParams(SpecialSetInput s) =>
    [
        ("$name", s.Name.Trim()), ("$desc", NormalizeDescription(s.Description) ?? ""), ("$cdesc", NormalizeOptional(s.CausalityDescription)),
        ("$aim", s.AimTarget), ("$rate", s.IncreaseRate), ("$lvb", s.LvBonus), ("$inactive", s.IsInactive),
    ];

    private static (string, object?)[] SpecialParams(SpecialInput p, ConditionNode? conditions) =>
    [
        ("$type", p.Type), ("$eff", p.EfficacyType), ("$target", p.TargetType), ("$calc", p.CalcOption), ("$turn", p.Turn),
        ("$prob", p.Prob), ("$cond", ConditionExpression.ToColumnValue(conditions)),
        ("$v1", p.EffValue1), ("$v2", p.EffValue2), ("$v3", p.EffValue3),
    ];

    private static (string, object?)[] CardSpecialParams(CardSpecialInput c, long viewId, ConditionNode? conditions) =>
    [
        ("$priority", c.Priority), ("$style", c.Style), ("$lvstart", c.LvStart), ("$eball", c.EballNumStart), ("$view", viewId),
        ("$costume", c.CardCostumeConditionId), ("$b1", c.SpecialBonusId1), ("$b1lv", c.SpecialBonusLv1), ("$bv1", c.BonusViewId1),
        ("$b2", c.SpecialBonusId2), ("$b2lv", c.SpecialBonusLv2), ("$bv2", c.BonusViewId2),
        ("$cond", ConditionExpression.ToColumnValue(conditions)), ("$asset", c.SpecialAssetId), ("$dvp", c.DetailViewPriority),
    ];

    private static void InsertCardSpecial(SqliteConnection conn, long id, long cardId, long setId, CardSpecialInput c, long viewId,
        ConditionNode? conditions, string now) =>
        Sql.Execute(conn,
            $"INSERT INTO card_specials ({CardSpecialColumns}) VALUES ($id, $card, $set, $priority, $style, $lvstart, $eball, $view, $costume, " +
            "$b1, $b1lv, $bv1, $b2, $b2lv, $bv2, $cond, $asset, $dvp, $now, $now)",
            [("$id", id), ("$card", cardId), ("$set", setId), .. CardSpecialParams(c, viewId, conditions), ("$now", now)]);

    private static void WriteCardSpecial(SqliteConnection conn, CardSpecialRow? existing, long newId, long cardId, long setId,
        CardSpecialInput c, long viewId, ConditionNode? conditions, string now)
    {
        if (existing == null)
        {
            InsertCardSpecial(conn, newId, cardId, setId, c, viewId, conditions, now);
            return;
        }
        if (Matches(existing, c with { Conditions = conditions }, viewId)) return;
        Sql.Execute(conn,
            "UPDATE card_specials SET priority = $priority, style = $style, lv_start = $lvstart, eball_num_start = $eball, view_id = $view, " +
            "card_costume_condition_id = $costume, special_bonus_id1 = $b1, special_bonus_lv1 = $b1lv, bonus_view_id1 = $bv1, " +
            "special_bonus_id2 = $b2, special_bonus_lv2 = $b2lv, bonus_view_id2 = $bv2, causality_conditions = $cond, " +
            "special_asset_id = $asset, detail_view_priority = $dvp, updated_at = $now WHERE id = $id",
            [("$id", existing.Id), .. CardSpecialParams(c, viewId, conditions), ("$now", now)]);
    }

    private static string? NormalizeOptional(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : NormalizeDescription(text);

    private static SpecialSetRow ReadSet(SqliteDataReader r) => new(
        Sql.Long(r, 0), Sql.Text(r, 1), Sql.Text(r, 2), Sql.TextOrNull(r, 3), Sql.Long(r, 4), Sql.Long(r, 5), Sql.Long(r, 6),
        Sql.Long(r, 7), Sql.Text(r, 8), Sql.Text(r, 9));

    private static SpecialRow ReadSpecial(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), SpecialSetId = Sql.Long(r, 1), Type = Sql.Text(r, 2), EfficacyType = Sql.Long(r, 3), TargetType = Sql.Long(r, 4),
        CalcOption = Sql.Long(r, 5), Turn = Sql.Long(r, 6), Prob = Sql.Long(r, 7), CausalityConditions = Sql.TextOrNull(r, 8),
        EffValue1 = Sql.Long(r, 9), EffValue2 = Sql.Long(r, 10), EffValue3 = Sql.Long(r, 11), CreatedAt = Sql.Text(r, 12), UpdatedAt = Sql.Text(r, 13),
    };

    /// <summary>Reads a card_specials row; '' in an integer column (old hand-made rows) reads as NULL.</summary>
    private static CardSpecialRow ReadCardSpecial(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), CardId = Sql.Long(r, 1), SpecialSetId = Sql.Long(r, 2), Priority = LongOrBlank(r, 3), Style = Sql.Text(r, 4),
        LvStart = Sql.Long(r, 5), EballNumStart = Sql.Long(r, 6), ViewId = Sql.Long(r, 7), CardCostumeConditionId = Sql.Long(r, 8),
        SpecialBonusId1 = Sql.Long(r, 9), SpecialBonusLv1 = Sql.Long(r, 10), BonusViewId1 = Sql.Long(r, 11),
        SpecialBonusId2 = Sql.Long(r, 12), SpecialBonusLv2 = Sql.Long(r, 13), BonusViewId2 = Sql.Long(r, 14),
        CausalityConditions = Sql.TextOrNull(r, 15), SpecialAssetId = LongOrBlank(r, 16), DetailViewPriority = Sql.Long(r, 17),
        CreatedAt = Sql.Text(r, 18), UpdatedAt = Sql.Text(r, 19),
    };

    private static long? LongOrBlank(SqliteDataReader r, int i) =>
        r.IsDBNull(i) || r.GetValue(i) is string { Length: 0 } ? null : Convert.ToInt64(r.GetValue(i));
}
