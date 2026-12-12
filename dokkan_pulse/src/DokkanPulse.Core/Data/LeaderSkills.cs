using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DokkanPulse.Core.Conditions;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>A mod's leader_skill_sets row (id = mod ID).</summary>
public sealed record LeaderSkillSet(long Id, string Name, string Description, string CreatedAt, string UpdatedAt);

/// <summary>A leader_skills row as stored.</summary>
public sealed record LeaderSkillRow
{
    public long Id { get; init; }
    public long LeaderSkillSetId { get; init; }
    public long ExecTimingType { get; init; }
    public long TargetType { get; init; }
    public long SubTargetTypeSetId { get; init; }
    public string? CausalityConditions { get; init; }
    public long EfficacyType { get; init; }
    public string? EfficacyValues { get; init; }
    public long CalcOption { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>
/// The fields of a leader_skills row that come from the form. Conditions: existing ones by ID,
/// new ones (created in the same save) as -1, -2 … like <see cref="PassiveInput.Conditions"/>.
/// </summary>
public sealed record LeaderSkillInput
{
    public long ExecTimingType { get; init; } = 1;
    public long TargetType { get; init; }
    public long SubTargetTypeSetId { get; init; }
    public long EfficacyType { get; init; }
    /// <summary>JSON, normally "[a,b,c]" (see <see cref="LeaderValues.Format"/>).</summary>
    public string EfficacyValues { get; init; } = "[0,0,0]";
    public long CalcOption { get; init; }
    public ConditionNode? Conditions { get; init; }
}

/// <summary>
/// leader_skills.efficacy_values: always three numbers in the game DB, written "[a,b,c]" with no spaces.
/// Labels for the efficacy codes whose meaning is clear from official leader skills.
/// </summary>
public static class LeaderValues
{
    public static string Format(long a, long b, long c) =>
        string.Create(CultureInfo.InvariantCulture, $"[{a},{b},{c}]");

    /// <summary>The three numbers of "[a,b,c]", or null if the text isn't exactly an array of three whole numbers.</summary>
    public static long[]? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonArray { Count: 3 } array) return null;
            var values = new long[3];
            for (var i = 0; i < 3; i++)
            {
                if (array[i] is not JsonValue v || !v.TryGetValue<long>(out values[i])) return null;
            }
            return values;
        }
        catch (JsonException) { return null; }
    }

    public static bool IsValidJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { using var _ = JsonDocument.Parse(json); return true; }
        catch (JsonException) { return false; }
    }

    /// <summary>Same JSON value (spacing ignored), e.g. "[250, 220, 220]" = "[250,220,220]".</summary>
    public static bool SameJson(string? a, string? b)
    {
        if (a == b) return true;
        if (a == null || b == null) return false;
        try { return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)); }
        catch (JsonException) { return false; }
    }

    private const string Type = "Type (0 AGL, 1 TEQ, 2 INT, 3 STR, 4 PHY)";
    private const string Types = "Types (31 = all)";

    /// <summary>Labels for value 1 / 2 / 3, for efficacy codes whose meaning is clear from the official examples; null otherwise.</summary>
    public static IReadOnlyList<string>? Labels(long efficacyType) => efficacyType switch
    {
        1 => ["ATK %", "(unused)", "(unused)"],
        2 => ["DEF %", "(unused)", "(unused)"],
        3 => ["ATK %", "DEF %", "(unused)"],
        5 => ["Ki", "(unused)", "(unused)"],
        13 => ["Damage received % (90 = −10%)", "(unused)", "(unused)"],
        16 => [Type, "ATK %", "(unused)"],
        17 => [Type, "DEF %", "(unused)"],
        18 => [Type, "ATK %", "DEF %"],
        19 => [Type, "HP %", "(unused)"],
        20 => [Type, "Ki", "(unused)"],
        44 => [Type, "HP %", "ATK %"],
        82 => [Types, "HP, ATK & DEF %", "(unused)"],
        83 => [Types, "Ki", "(unused)"],
        104 => ["HP %", "ATK %", "DEF %"],
        _ => null,
    };
}

/// <summary>V2.4: the mod's leader skill (leader_skill_sets id = mod ID, leader_skills rows in the prefix scheme).</summary>
public sealed partial class PatchDb
{
    private const string LeaderColumns =
        "id, leader_skill_set_id, exec_timing_type, target_type, sub_target_type_set_id, causality_conditions, " +
        "efficacy_type, efficacy_values, calc_option, created_at, updated_at";

    public LeaderSkillSet? GetLeaderSkillSet(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "leader_skill_sets")) return null;
        return Sql.Query(conn, "SELECT id, name, description, created_at, updated_at FROM leader_skill_sets WHERE id = $id",
            r => new LeaderSkillSet(Sql.Long(r, 0), Sql.TextOrNull(r, 1) ?? "", Sql.TextOrNull(r, 2) ?? "", Sql.Text(r, 3), Sql.Text(r, 4)),
            ("$id", modId)).SingleOrDefault();
    }

    /// <summary>The set's leader_skills rows, in ID-scheme order (rows outside the scheme last).</summary>
    public IReadOnlyList<LeaderSkillRow> GetLeaderSkills(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "leader_skills")) return [];
        return Sql.Query(conn, $"SELECT {LeaderColumns} FROM leader_skills WHERE leader_skill_set_id = $m", ReadLeader, ("$m", modId))
            .OrderBy(r => IdAllocator.TryGetIndex(r.Id, modId, out var i) ? i : int.MaxValue)
            .ThenBy(r => r.Id)
            .ToList();
    }

    public LeaderSkillRow? GetLeaderSkill(long id)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.Query(conn, $"SELECT {LeaderColumns} FROM leader_skills WHERE id = $id", ReadLeader, ("$id", id)).SingleOrDefault();
    }

    /// <summary>Makes the leader_skill_sets row (id = mod ID). Refuses if that ID exists in either DB.</summary>
    public LeaderSkillSet CreateLeaderSkillSet(long modId, string name, string description)
    {
        RequireBaseMod(modId);
        name = RequireLeaderName(name);
        if (_game.IdsIn("leader_skill_sets").Contains(modId))
            throw new PatchDbException($"leader_skill_sets {modId} already exists in the game DB; refusing to overwrite it.");
        if (GetLeaderSkillSet(modId) != null)
            throw new PatchDbException($"leader_skill_sets {modId} already exists in the patches DB.");

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            "INSERT INTO leader_skill_sets (id, name, description, created_at, updated_at) VALUES ($id, $name, $desc, $now, $now)",
            ("$id", modId), ("$name", name), ("$desc", NormalizeDescription(description) ?? ""), ("$now", now)));
        return GetLeaderSkillSet(modId)!;
    }

    /// <summary>Changes the set's name / description. False (nothing written) if they're unchanged.</summary>
    public bool UpdateLeaderSkillSet(long modId, string name, string description)
    {
        RequireBaseMod(modId);
        name = RequireLeaderName(name);
        var current = GetLeaderSkillSet(modId) ?? throw new PatchDbException($"Mod {modId} has no leader skill yet.");
        var desc = NormalizeDescription(description) ?? "";
        if (current.Name == name && current.Description == desc) return false;

        var now = _clock.Timestamp();
        Save(conn => Sql.Execute(conn,
            "UPDATE leader_skill_sets SET name = $name, description = $desc, updated_at = $now WHERE id = $id",
            ("$id", modId), ("$name", name), ("$desc", desc), ("$now", now)));
        return true;
    }

    /// <summary>Deletes the set and all its rows, plus the mod's own conditions no longer used anywhere.</summary>
    public void DeleteLeaderSkillSet(long modId)
    {
        RequireBaseMod(modId);
        if (GetLeaderSkillSet(modId) == null) throw new PatchDbException($"Mod {modId} has no leader skill.");
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM leader_skills WHERE leader_skill_set_id = $m", ("$m", modId));
            Sql.Execute(conn, "DELETE FROM leader_skill_sets WHERE id = $m", ("$m", modId));
            DeleteUnusedConditions(conn, modId);
        });
    }

    /// <summary>The ID the next leader row of the mod gets: after the highest existing one.</summary>
    public long NextLeaderSkillId(long modId) => IdAllocator.NextId(ReadIds("leader_skills"), modId);

    /// <summary>Adds a leader row with the next free ID, and any new conditions, in one save.</summary>
    public LeaderSkillRow AddLeaderSkill(long modId, LeaderSkillInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        RequireBaseMod(modId);
        if (GetLeaderSkillSet(modId) == null) throw new PatchDbException("Create the leader skill first.");
        newConditions ??= [];
        ValidateLeader(input, newConditions);

        var id = NextLeaderSkillId(modId);
        RequireFreeInGame(id, "leader_skills");

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                $"INSERT INTO leader_skills ({LeaderColumns}) VALUES ($id, $set, $exec, $target, $sub, $cond, $eff, $values, $calc, $now, $now)",
                [("$id", id), ("$set", modId), .. LeaderParams(input, conditions), ("$now", now)]);
        });
        return GetLeaderSkill(id)!;
    }

    /// <summary>Edits a leader row (its ID never changes). Unchanged → nothing written.</summary>
    public LeaderSkillRow UpdateLeaderSkill(long id, LeaderSkillInput input, IReadOnlyList<CausalityInput>? newConditions = null)
    {
        var modId = RequireOwnLeaderSkill(id);
        newConditions ??= [];
        ValidateLeader(input, newConditions);
        if (newConditions.Count == 0 && GetLeaderSkill(id) is { } current && Matches(current, input)) return current;

        var now = _clock.Timestamp();
        Save(conn =>
        {
            var conditions = InsertNewConditions(conn, modId, input.Conditions, newConditions, now);
            Sql.Execute(conn,
                "UPDATE leader_skills SET exec_timing_type = $exec, target_type = $target, sub_target_type_set_id = $sub, " +
                "causality_conditions = $cond, efficacy_type = $eff, efficacy_values = $values, calc_option = $calc, updated_at = $now " +
                "WHERE id = $id",
                [("$id", id), .. LeaderParams(input, conditions), ("$now", now)]);
            DeleteUnusedConditions(conn, modId);
        });
        return GetLeaderSkill(id)!;
    }

    public bool IsLeaderSkillUnchanged(long id, LeaderSkillInput input) =>
        GetLeaderSkill(id) is { } current && Matches(current, input);

    /// <summary>
    /// True when writing the input would change nothing. efficacy_values and conditions compare by
    /// meaning: "[250, 220, 220]" equals "[250,220,220]".
    /// </summary>
    public static bool Matches(LeaderSkillRow row, LeaderSkillInput input)
    {
        if (row.ExecTimingType != input.ExecTimingType || row.TargetType != input.TargetType ||
            row.SubTargetTypeSetId != input.SubTargetTypeSetId || row.EfficacyType != input.EfficacyType ||
            row.CalcOption != input.CalcOption || !LeaderValues.SameJson(row.EfficacyValues, input.EfficacyValues.Trim()))
            return false;

        var wanted = ConditionExpression.ToColumnValue(input.Conditions);
        if (row.CausalityConditions == wanted) return true;
        return ConditionExpression.TryFromColumnValue(row.CausalityConditions, out var stored, out _) &&
               ConditionExpression.ToColumnValue(stored) == wanted;
    }

    /// <summary>Deletes one leader row, plus the mod's own conditions no longer used anywhere.</summary>
    public void DeleteLeaderSkill(long id)
    {
        var modId = RequireOwnLeaderSkill(id);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM leader_skills WHERE id = $id", ("$id", id));
            DeleteUnusedConditions(conn, modId);
        });
    }

    /// <summary>True if the mod has a leader_skill_sets row (the Card tab's note).</summary>
    public bool HasLeaderSkillSet(long modId) => GetLeaderSkillSet(modId) != null;

    private long RequireOwnLeaderSkill(long id)
    {
        var row = GetLeaderSkill(id) ?? throw new PatchDbException($"Leader skill row {id} wasn't found.");
        var modId = row.LeaderSkillSetId;
        if (_mods.Find(modId) == null || !IdAllocator.BelongsTo(id, modId))
            throw new PatchDbException($"Leader skill row {id} isn't part of a mod created in the app, so it can't be changed.");
        return modId;
    }

    private void ValidateLeader(LeaderSkillInput input, IReadOnlyList<CausalityInput> newConditions)
    {
        if (!LeaderValues.IsValidJson(input.EfficacyValues)) throw new PatchDbException("efficacy_values isn't valid JSON.");
        ValidateConditions(input.Conditions, newConditions, "leader row");
    }

    private static (string, object?)[] LeaderParams(LeaderSkillInput p, ConditionNode? conditions) =>
    [
        ("$exec", p.ExecTimingType), ("$target", p.TargetType), ("$sub", p.SubTargetTypeSetId),
        ("$cond", ConditionExpression.ToColumnValue(conditions)), ("$eff", p.EfficacyType),
        ("$values", p.EfficacyValues.Trim()), ("$calc", p.CalcOption),
    ];

    private static LeaderSkillRow ReadLeader(SqliteDataReader r) => new()
    {
        Id = Sql.Long(r, 0), LeaderSkillSetId = Sql.Long(r, 1), ExecTimingType = Sql.Long(r, 2), TargetType = Sql.Long(r, 3),
        SubTargetTypeSetId = Sql.Long(r, 4), CausalityConditions = Sql.TextOrNull(r, 5), EfficacyType = Sql.Long(r, 6),
        EfficacyValues = Sql.TextOrNull(r, 7), CalcOption = Sql.Long(r, 8), CreatedAt = Sql.Text(r, 9), UpdatedAt = Sql.Text(r, 10),
    };

    private static string RequireLeaderName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw new PatchDbException("The leader skill name can't be empty.") : name.Trim();
}
