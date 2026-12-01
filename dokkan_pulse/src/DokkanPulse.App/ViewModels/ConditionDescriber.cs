using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>Where a condition ID comes from.</summary>
public enum ConditionOrigin { New, ThisMod, BuiltIn, PatchesDb, Missing }

/// <summary>One condition in plain words, e.g. "2122 – Checks card slot position (Slot = 0)" [built-in].</summary>
public sealed record ConditionInfo(long Id, ConditionOrigin Origin, string Text, string Tag)
{
    public bool IsWarning => Origin == ConditionOrigin.Missing || Tag.StartsWith('⚠');
    public string Display => Tag.Length == 0 ? Text : $"{Text}   [{Tag}]";
    public override string ToString() => Display;

    /// <summary>The small origin tag in the builder: New / This mod / Built-in / Patches DB / Missing.</summary>
    public string OriginLabel => Origin switch
    {
        ConditionOrigin.New => "New",
        ConditionOrigin.ThisMod => "This mod",
        ConditionOrigin.BuiltIn => "Built-in",
        ConditionOrigin.PatchesDb => "Patches DB",
        _ => "Missing",
    };

    /// <summary>Extra warning carried in the tag (e.g. a built-in changed by the patches DB); "" if none.</summary>
    public string Warning => Origin != ConditionOrigin.Missing && Tag.StartsWith('⚠') ? Tag : "";
}

/// <summary>
/// Describes condition IDs for the editor and the builder: saved ones from the patches DB or the
/// game DB, and new ones (new1, new2 …, read as -1, -2 …) that are created when the passive is saved.
/// </summary>
public sealed class ConditionDescriber(AppServices services, long modId)
{
    private PatchDb Db => services.Db ?? throw new PatchDbException("No patches DB is open.");

    /// <summary>
    /// The IDs the new conditions used in <paramref name="node"/> will get when saved: placeholders in
    /// order (new1 before new2 …), from the mod's next free condition ID. Same rule as the save.
    /// </summary>
    public IReadOnlyDictionary<long, long> PredictIds(ConditionNode? node)
    {
        var used = node?.Ids().Where(id => id < 0).Distinct().OrderByDescending(id => id).ToList() ?? [];
        if (used.Count == 0) return new Dictionary<long, long>();
        var ids = Db.NextConditionIds(modId, used.Count);
        return used.Zip(ids).ToDictionary(p => p.First, p => p.Second);
    }

    public ConditionInfo Describe(long id, IReadOnlyList<CausalityInput> pending, IReadOnlyDictionary<long, long>? predicted = null)
    {
        if (id < 0)
        {
            var token = ConditionExpression.NewToken(id);
            var index = (int)-id - 1;
            if (index >= pending.Count)
                return new ConditionInfo(id, ConditionOrigin.Missing, $"⚠ {token} – no such new condition", "missing");
            var c = pending[index];
            var words = WithoutId(GameReference.DescribeCausality(
                new SkillCausality(0, c.CausalityType, c.CauVal1, c.CauVal2, c.CauVal3, "", ""), services.Codes));
            var willBe = predicted != null && predicted.TryGetValue(id, out var real) ? $" → will be {real}" : "";
            return new ConditionInfo(id, ConditionOrigin.New, $"{token}{willBe} – {words}", "new");
        }

        var found = Db.FindCondition(id);
        if (found == null)
            return new ConditionInfo(id, ConditionOrigin.Missing,
                $"⚠ {id} – doesn't exist in the patches DB or the game DB", "missing");

        var text = GameReference.DescribeCausality(found, services.Codes);
        if (IdAllocator.BelongsTo(id, modId)) return new ConditionInfo(id, ConditionOrigin.ThisMod, text, "this mod");

        var inGame = services.Game?.HasCausality(id) == true;
        var inPatches = Db.HasOwnCondition(id);
        if (inGame && inPatches)
        {
            var game = services.Game!.GetCausality(id)!;
            var same = game.CausalityType == found.CausalityType && game.CauVal1 == found.CauVal1 &&
                       game.CauVal2 == found.CauVal2 && game.CauVal3 == found.CauVal3;
            return new ConditionInfo(id, ConditionOrigin.BuiltIn, text,
                same ? "built-in" : "⚠ built-in, changed by the patches DB – the game's is: " +
                                    WithoutId(GameReference.DescribeCausality(game, services.Codes)));
        }
        return inGame
            ? new ConditionInfo(id, ConditionOrigin.BuiltIn, text, "built-in")
            : new ConditionInfo(id, ConditionOrigin.PatchesDb, text, "patches DB");
    }

    /// <summary>"0 – HP is above % (…)" → "HP is above % (…)".</summary>
    private static string WithoutId(string described)
    {
        var at = described.IndexOf(" – ", StringComparison.Ordinal);
        return at < 0 ? described : described[(at + 3)..];
    }
}
