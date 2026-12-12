using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>
/// The battle params of a transformation (battle_params idx 0–8, see codes\battle params.txt), without idx 6
/// (the returning card), which is always the transforming form's awakened card.
/// </summary>
public sealed record TransformationParams
{
    public long MaxTurns { get; init; }
    public long BeginMovie { get; init; }
    public long EndMovie { get; init; }
    public long EndHpAbove { get; init; }
    public long EndHpBelow { get; init; }
    public long EndProbability { get; init; }
    public long LabelType { get; init; } = 1;
    public long BeginBgm { get; init; }

    public static TransformationParams Defaults { get; } = new();

    /// <summary>The nine values by idx (0–8), with <paramref name="returningCard"/> at idx 6.</summary>
    public long[] Values(long returningCard) =>
        [MaxTurns, BeginMovie, EndMovie, EndHpAbove, EndHpBelow, EndProbability, returningCard, LabelType, BeginBgm];

    /// <summary>From battle_params values by idx (missing ones keep their defaults; idx 6 is ignored).</summary>
    public static TransformationParams From(IReadOnlyDictionary<long, long> byIdx)
    {
        long V(long idx, long fallback) => byIdx.TryGetValue(idx, out var v) ? v : fallback;
        var d = Defaults;
        return new TransformationParams
        {
            MaxTurns = V(0, d.MaxTurns), BeginMovie = V(1, d.BeginMovie), EndMovie = V(2, d.EndMovie), EndHpAbove = V(3, d.EndHpAbove),
            EndHpBelow = V(4, d.EndHpBelow), EndProbability = V(5, d.EndProbability), LabelType = V(7, d.LabelType), BeginBgm = V(8, d.BeginBgm),
        };
    }
}

/// <summary>
/// A form's transformation as stored: its efficacy 103 active_skills row and the battle params it points to
/// (eff_val3 = param_no). <see cref="ParamsFrom"/> says where the params were found ("patches DB", "game DB", or
/// "" when they exist in neither DB).
/// </summary>
public sealed record Transformation(long OwnerId, ActiveSkillRow Row, TransformationParams Params, long? ReturningCard, string ParamsFrom)
{
    public long TargetCardId => Row.EffVal1;

    /// <summary>The mod / form ID of the target (its awakened card ÷ 10), or null when eff_val1 isn't an awakened card.</summary>
    public long? TargetId => Row.EffVal1 % 10 == 1 ? Row.EffVal1 / 10 : null;

    public long Turn => Row.EffVal2;
    public long ParamNo => Row.EffVal3;

    /// <summary>The params are the form's own (param_no = its ID, rows in its prefix scheme).</summary>
    public bool OwnParams => ParamNo == OwnerId && ParamsFrom == PatchDb.Label;
}

/// <summary>
/// V3.3 – Transformations (efficacy 103 in a form's active skill). One 103 row per active skill set:
/// target 1, calc 0, sub-target 0, eff_val1 = the target's awakened card, eff_val2 = turn requirement,
/// eff_val3 = param_no = the transforming form's ID; plus its nine battle_params rows (idx 0–8, ids in the
/// prefix scheme: ID, 1ID … 8ID). Saving and removing are one save each, backup first.
/// </summary>
public sealed partial class PatchDb
{
    public const string BattleParamsTable = "battle_params";
    public const int BattleParamCount = 9;
    public const int ReturningCardIdx = 6;

    // ------------------------------------------------------------------ reading

    /// <summary>The 103 rows of a set (normally none or one).</summary>
    private List<ActiveSkillRow> TransformationRows(long ownerId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "active_skills")) return [];
        return Sql.Query(conn, $"SELECT {ActiveColumns} FROM active_skills WHERE active_skill_set_id = $s AND efficacy_type = $t ORDER BY id",
            ReadActive, ("$s", ownerId), ("$t", Transformation));
    }

    /// <summary>The transformation of a mod / form, or null when its active skill has no 103 row.</summary>
    public Transformation? GetTransformation(long ownerId)
    {
        var row = TransformationRows(ownerId).FirstOrDefault();
        if (row == null) return null;
        var (values, from) = FindBattleParams(row.EffVal3);
        return new Transformation(ownerId, row, TransformationParams.From(values),
            values.TryGetValue(ReturningCardIdx, out var back) ? back : null, from);
    }

    /// <summary>A param_no's values by idx, from the patches DB, else the game DB ("" and none when in neither).</summary>
    private (Dictionary<long, long> Values, string From) FindBattleParams(long paramNo, bool gameFirst = false)
    {
        Dictionary<long, long> Read(string path)
        {
            using var conn = Sql.Open(path, readOnly: true);
            if (!Sql.TableExists(conn, BattleParamsTable)) return [];
            var d = new Dictionary<long, long>();
            foreach (var (idx, value) in Sql.Query(conn, $"SELECT idx, value FROM {BattleParamsTable} WHERE param_no = $p ORDER BY id",
                         r => (Sql.Long(r, 0), Sql.Long(r, 1)), ("$p", paramNo)))
                d.TryAdd(idx, value);
            return d;
        }
        var order = gameFirst ? new[] { (_game.Path, GameReference.Label), (Path, Label) } : [(Path, Label), (_game.Path, GameReference.Label)];
        foreach (var (path, label) in order)
            if (Read(path) is { Count: > 0 } found) return (found, label);
        return ([], "");
    }

    /// <summary>"⚠ … transforms back into the base" when the target is the base (a revert-style chain); else null.</summary>
    public string? TransformationWarning(long ownerId, long targetId)
    {
        var owner = _mods.FindOwner(ownerId);
        return owner?.Form != null && targetId == owner.Mod.ModId
            ? $"Form {ownerId} would transform back into the base mod {targetId}. That's allowed (a revert-style chain), but check it's what you want."
            : null;
    }

    // ------------------------------------------------------------------ save / remove

    /// <summary>
    /// Creates or updates the transformation of <paramref name="ownerId"/> (the base or a form) into
    /// <paramref name="targetId"/> (one of this mod's forms; the base only from a form): the 103 row and the nine own
    /// battle_params rows. Also sets the target form's "transforms from" in mods.json. One save, backup first.
    /// </summary>
    public Transformation SaveTransformation(long ownerId, long targetId, long turn, TransformationParams p)
    {
        var owner = RequireMod(ownerId);
        ValidateTransformation(owner, targetId, turn, p);
        var set = GetActiveSkill(ownerId) ?? throw new PatchDbException("Save the active skill first: the transformation is one of its effects.");
        var existing = TransformationRows(ownerId);
        if (existing.Count > 1)
            throw new PatchDbException($"Active skill {ownerId} has {existing.Count} transformation (103) rows; only one is allowed. Remove the extra ones first.");
        if (_game.ValuesIn(BattleParamsTable, "param_no").Contains(ownerId))
            throw new PatchDbException($"battle_params param_no {ownerId} already exists in the game DB; refusing to overwrite it.");

        var now = _clock.Timestamp();
        var current = existing.FirstOrDefault();
        var rowId = current?.Id ?? NextActiveEffectId(ownerId);
        if (current == null) RequireFree(rowId, "active_skills");
        var (thumb, se) = SetIcons(set.Effects);
        var activeRow = TransformationActiveRow(rowId, ownerId, targetId, turn, thumb, se, now);
        var paramRows = BattleParamRows(ownerId, p, now);

        using (var conn = Sql.Open(Path, readOnly: true))
            foreach (var row in paramRows)
            {
                var id = (long)row["id"]!;
                if (_game.IdsIn(BattleParamsTable).Contains(id))
                    throw new PatchDbException($"battle_params {id} already exists in the game DB; refusing to overwrite it.");
                var other = Sql.Query(conn, $"SELECT param_no FROM {BattleParamsTable} WHERE id = $id", r => Sql.Long(r, 0), ("$id", id));
                if (other.Count > 0 && other[0] != ownerId)
                    throw new PatchDbException($"battle_params {id} already exists in the patches DB (param_no {other[0]}); refusing to overwrite it.");
            }

        Save(conn =>
        {
            if (current == null) InsertRow(conn, "active_skills", activeRow);
            else
                Sql.Execute(conn,
                    "UPDATE active_skills SET target_type = 1, sub_target_type_set_id = 0, calc_option = 0, eff_val1 = $v1, eff_val2 = $v2, " +
                    "eff_val3 = $v3, efficacy_values = '{}', updated_at = $now WHERE id = $id",
                    ("$id", rowId), ("$v1", activeRow["eff_val1"]), ("$v2", turn), ("$v3", ownerId), ("$now", now));
            WriteBattleParams(conn, ownerId, paramRows, now);
        });

        if (owner.Mod.FindForm(targetId) is { } target && target.TransformsFrom != ownerId)
            _mods.UpdateForm(owner.Mod.ModId, target with { TransformsFrom = ownerId });
        return GetTransformation(ownerId)!;
    }

    /// <summary>Removes the 103 row and the form's own nine battle_params rows (by ID and param_no). One save, backup first.</summary>
    public void RemoveTransformation(long ownerId)
    {
        RequireMod(ownerId);
        var rows = TransformationRows(ownerId);
        if (rows.Count == 0) throw new PatchDbException($"{ownerId} has no transformation.");
        Save(conn =>
        {
            foreach (var r in rows) Sql.Execute(conn, "DELETE FROM active_skills WHERE id = $id", ("$id", r.Id));
            DeleteOwnBattleParams(conn, ownerId);
        });
    }

    /// <summary>Deletes param_no = the ID's rows whose IDs are in its prefix scheme (never anyone else's).</summary>
    private static void DeleteOwnBattleParams(SqliteConnection conn, long ownerId)
    {
        if (!Sql.TableExists(conn, BattleParamsTable)) return;
        foreach (var id in Sql.Query(conn, $"SELECT id FROM {BattleParamsTable} WHERE param_no = $p", r => Sql.Long(r, 0), ("$p", ownerId)))
            if (IdAllocator.BelongsTo(id, ownerId))
                Sql.Execute(conn, $"DELETE FROM {BattleParamsTable} WHERE id = $id", ("$id", id));
    }

    private static void WriteBattleParams(SqliteConnection conn, long ownerId, List<Dictionary<string, object?>> rows, string now)
    {
        foreach (var row in rows)
        {
            var changed = Sql.Execute(conn,
                $"UPDATE {BattleParamsTable} SET idx = $idx, value = $v, updated_at = $now WHERE id = $id AND param_no = $p AND (idx IS NOT $idx OR value IS NOT $v)",
                ("$id", row["id"]), ("$p", ownerId), ("$idx", row["idx"]), ("$v", row["value"]), ("$now", now));
            var exists = changed > 0 || Sql.Scalar<long>(conn, $"SELECT count(*) FROM {BattleParamsTable} WHERE id = $id", ("$id", row["id"])) > 0;
            if (!exists) InsertRow(conn, BattleParamsTable, row);
        }
    }

    // ------------------------------------------------------------------ rows (shared with copying with forms)

    /// <summary>The thumb_effect_id / effect_se_id of the set's other rows (the first that has them), for the 103 row.</summary>
    private static (long? Thumb, long? Se) SetIcons(IEnumerable<ActiveSkillRow> effects)
    {
        var other = effects.Where(e => e.EfficacyType != Transformation).ToList();
        return (other.Select(e => e.ThumbEffectId).FirstOrDefault(t => t != null), other.Select(e => e.EffectSeId).FirstOrDefault(s => s != null));
    }

    private static Dictionary<string, object?> TransformationActiveRow(long id, long ownerId, long targetId, long turn, long? thumb, long? se, string now) =>
        new()
        {
            ["id"] = id, ["active_skill_set_id"] = ownerId, ["target_type"] = 1L, ["sub_target_type_set_id"] = 0L, ["calc_option"] = 0L,
            ["efficacy_type"] = Transformation, ["eff_val1"] = IdAllocator.AwakenedCardId(targetId), ["eff_val2"] = turn, ["eff_val3"] = ownerId,
            ["efficacy_values"] = "{}", ["thumb_effect_id"] = thumb, ["effect_se_id"] = se, ["created_at"] = now, ["updated_at"] = now,
        };

    /// <summary>The nine battle_params rows: param_no = owner, idx 0–8, ids in the owner's prefix scheme.</summary>
    private static List<Dictionary<string, object?>> BattleParamRows(long ownerId, TransformationParams p, string now)
    {
        var values = p.Values(IdAllocator.AwakenedCardId(ownerId));
        return [.. Enumerable.Range(0, BattleParamCount).Select(i => new Dictionary<string, object?>
        {
            ["id"] = IdAllocator.IdFor(ownerId, i), ["param_no"] = ownerId, ["idx"] = (long)i, ["value"] = values[i],
            ["created_at"] = now, ["updated_at"] = now,
        })];
    }

    // ------------------------------------------------------------------ validation

    private void ValidateTransformation(ModOwner owner, long targetId, long turn, TransformationParams p)
    {
        var ownerId = owner.Id;
        if (targetId == ownerId) throw new PatchDbException("A form can't transform into itself.");
        var isForm = owner.Mod.FindForm(targetId) != null;
        var isBase = targetId == owner.Mod.ModId;
        if (!isForm && !(isBase && owner.IsForm))
            throw new PatchDbException(isBase
                ? "The base mod can only be a transformation's target from one of its forms."
                : $"{targetId} isn't one of mod {owner.Mod.ModId}'s forms.");
        if (turn < 0) throw new PatchDbException("The turn requirement can't be negative.");
        if (p.MaxTurns < 0) throw new PatchDbException("Maximum turns can't be negative (0 = permanent).");
        if (p.EndHpAbove is < 0 or > 100) throw new PatchDbException("\"Ends if HP above\" must be 0–100 (%).");
        if (p.EndHpBelow is < 0 or > 100) throw new PatchDbException("\"Ends if HP below\" must be 0–100 (%).");
        if (p.EndProbability is < 0 or > 100) throw new PatchDbException("The end probability must be 0–100 (%).");
        if (p.BeginBgm < 0) throw new PatchDbException("The begin BGM ID can't be negative (0 = none).");
        var labels = _game.TransformationTypes;
        if (labels.Items.Count > 0 && labels.Find(p.LabelType) == null)
            throw new PatchDbException($"Label type {p.LabelType} isn't in the game DB's transformation_type_names.");
        foreach (var (movie, what) in new[] { (p.BeginMovie, "begin"), (p.EndMovie, "end") })
            if (movie != 0 && _game.EffectPacks.Find(movie) == null)
                throw new PatchDbException($"The {what} movie {movie} isn't in the game DB's effect_packs (0 = none).");
    }

    /// <summary>Refuses to add or change an effect into a transformation: those go through the Transformation section.</summary>
    private static void RefuseTransformationEffect(long efficacyType)
    {
        if (efficacyType == Transformation)
            throw new PatchDbException("Transformations (efficacy 103) are made in the Transformation section, not as an effect.");
    }
}
