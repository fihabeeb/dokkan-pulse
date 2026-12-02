using DokkanPulse.Core.Conditions;

namespace DokkanPulse.Core.Data;

/// <summary>A mod in the app's own list (app_data\mods.json).</summary>
public sealed record ModInfo(long ModId, string DisplayName, string CreatedAt);

/// <summary>A mod's passive_skill_sets row.</summary>
public sealed record PassiveSkillSet(
    long Id, string? Name, string? ItemizedDescription, string CreatedAt, string UpdatedAt);

/// <summary>
/// The fields of a passive_skills row that come from the form. id, name, exec_game_type (0),
/// causality_conditions and the timestamps are filled in by <see cref="PatchDb"/>.
/// </summary>
public sealed record PassiveInput
{
    /// <summary>The intro effect; 0 means none and is stored as NULL (2.0.1).</summary>
    public long? PassiveSkillEffectId { get; init => field = value is 0 ? null : value; }

    public long ExecTimingType { get; init; }
    public long EfficacyType { get; init; }
    public long TargetType { get; init; }
    public long SubTargetTypeSetId { get; init; }
    public long CalcOption { get; init; }
    public long Turn { get; init; }
    public bool IsOnce { get; init; }
    public long Probability { get; init; } = 100;
    public long EffValue1 { get; init; }
    public long EffValue2 { get; init; }
    public long EffValue3 { get; init; }
    public string EfficacyValues { get; init; } = "{}";

    /// <summary>
    /// Condition tree, or null for none. Existing conditions are referenced by ID; conditions
    /// being created in the same save are referenced as -1, -2, … (the 1st, 2nd … entry of the
    /// newConditions list), and get real IDs when saved.
    /// </summary>
    public ConditionNode? Conditions { get; init; }
}

/// <summary>A new skill_causalities row to create.</summary>
public sealed record CausalityInput(long CausalityType, long CauVal1 = 0, long CauVal2 = 0, long CauVal3 = 0);

/// <summary>A skill_causalities row (from either DB).</summary>
public sealed record SkillCausality(
    long Id, long CausalityType, long CauVal1, long CauVal2, long CauVal3, string CreatedAt, string UpdatedAt);

/// <summary>A passive_skills row as stored.</summary>
public sealed record PassiveRow
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public long ExecTimingType { get; init; }
    public long ExecGameType { get; init; }
    public long EfficacyType { get; init; }
    public long TargetType { get; init; }
    public long SubTargetTypeSetId { get; init; }
    public long? PassiveSkillEffectId { get; init; }
    public long CalcOption { get; init; }
    public long Turn { get; init; }
    public bool IsOnce { get; init; }
    public long Probability { get; init; }
    public string? CausalityConditions { get; init; }
    public long EffValue1 { get; init; }
    public long EffValue2 { get; init; }
    public long EffValue3 { get; init; }
    public string? EfficacyValues { get; init; }
    public string CreatedAt { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
}

/// <summary>A passive_skill_set_relations row.</summary>
public sealed record PassiveRelation(long Id, long PassiveSkillSetId, long PassiveSkillId, string CreatedAt, string UpdatedAt);

/// <summary>An existing row that a new mod's IDs would collide with.</summary>
public sealed record IdClash(string Database, string Table, long Id)
{
    public override string ToString() => $"{Id} in {Database} {Table}";
}

/// <summary>Result of checking a typed mod ID.</summary>
public sealed record ModIdCheck(long? ModId, string? Error, IReadOnlyList<IdClash> Clashes, long? SuggestedId)
{
    public bool IsOk => Error == null;
}

public class PatchDbException(string message) : Exception(message);

/// <summary>Another program (SQLiteStudio, DB Browser …) is holding a lock on the database.</summary>
public sealed class DatabaseLockedException(string path) : PatchDbException(
    $"\"{System.IO.Path.GetFileName(path)}\" is locked by another program. It probably has unsaved changes " +
    "in SQLiteStudio or DB Browser: save them there (\"Commit\" / \"Write Changes\") or close the database, " +
    "then try again. Nothing was changed.")
{
    public string DatabasePath { get; } = path;
}
