using System.Text.Json.Serialization;
using DokkanPulse.Core.Conditions;

namespace DokkanPulse.Core.Data;

/// <summary>
/// A mod in the app's own list (app_data\mods.json). <paramref name="Forms"/> (V3): the forms it transforms
/// into; left out of the file when there are none, so mods.json files from before V3 load and save unchanged.
/// <paramref name="IdentityFrom"/> (V3.2): where the mod's own card identity was copied from, shown on the Card tab.
/// </summary>
public sealed record ModInfo(long ModId, string DisplayName, string CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FormInfo>? Forms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IdentityFrom = null)
{
    /// <summary>The forms in their order (empty when there are none).</summary>
    [JsonIgnore]
    public IReadOnlyList<FormInfo> FormList => Forms is { Count: > 0 } f ? [.. f.OrderBy(x => x.Order).ThenBy(x => x.FormId)] : [];

    [JsonIgnore]
    public bool HasForms => Forms is { Count: > 0 };

    public FormInfo? FindForm(long formId) => Forms?.FirstOrDefault(f => f.FormId == formId);
}

/// <summary>
/// A form of a mod (V3): its own 6-digit form mod ID (starts with 4), the name shown in the app, its order
/// (1 = Form 1 …), and the form it transforms from (the base mod ID or another form's ID; used from V3.3).
/// <paramref name="IdentityFrom"/> (V3.2): where its own card identity was copied from.
/// </summary>
/// <remarks>V3.4: <see cref="ModStore.NoTransformsFrom"/> (0) when the form it transformed from was deleted.</remarks>
public sealed record FormInfo(long FormId, string DisplayName, int Order, long TransformsFrom, string CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IdentityFrom = null);

/// <summary>Whose an ID is: a mod in mods.json (Form = null) or one of its forms.</summary>
public sealed record ModOwner(ModInfo Mod, FormInfo? Form)
{
    /// <summary>The ID whose rows are meant: the form's ID, or the mod's.</summary>
    public long Id => Form?.FormId ?? Mod.ModId;
    public bool IsForm => Form != null;
}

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
