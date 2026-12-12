using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>V2.8: Delete mod removes every row the mod owns and nothing else, on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class ModDeletionTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    private static readonly string[] Tables = [.. IdAllocator.Schemes.Keys, "ultimate_specials"];

    private Dictionary<string, long> Counts() => Tables.ToDictionary(t => t, t => _env.Count($"SELECT count(*) FROM {t}"));

    [Fact]
    public void Deleting_a_copy_of_154976_removes_exactly_what_the_copy_added()
    {
        var before = Counts();
        var mod = Db.SuggestFreeModId(123456);
        var source = Db.SourcePassiveSet(CopySource.Mine, 1549760)!;
        Db.CreateModFromCopy(mod, "", source.Name!, source.ItemizedDescription!, CopySource.Mine, 1549760);
        Assert.NotEqual(before, Counts());

        var owned = Db.GetOwnedRows(mod);
        Assert.Equal(2, owned.Count("cards"));
        Assert.Equal(36, owned.Count("card_card_categories"));
        Assert.Equal(51, owned.Count("passive_skills"));
        Assert.Equal(5, owned.Count("skill_causalities"));
        Assert.Equal(0, owned.Count("ultimate_specials"));          // 449966 isn't the copy's
        Assert.StartsWith("2 cards, 36 category rows, 2 SAs (9 effects, 4 card rows), the leader skill (2 rows), " +
                          "the active skill (1 effect, 1 card row), its own card identity (3 set relations), the passive set (51 passive rows, 51 relations), 5 own conditions", owned.Text);

        Db.DeleteMod(mod);
        Assert.Equal(before, Counts());
        Assert.Null(Db.Mods.SingleOrDefault(m => m.ModId == mod));
        Assert.NotNull(Db.LastBackupPath);
        Assert.True(File.Exists(Db.LastBackupPath));
        Assert.NotNull(Db.GetCards(154976).Base);                    // the source is still there
    }

    [Fact]
    public void Conditions_and_an_ultimate_special_used_outside_the_mod_are_kept()
    {
        var mod = Db.SuggestFreeModId(123456);
        Db.CreateMod(mod, "", "Doomed", "");
        Db.CreateCards(mod, CardRarity.Tur, 13, 823, "Goku", "Goku");
        Db.AddPassive(mod, new PassiveInput { EfficacyType = 1, Conditions = Core.Conditions.ConditionExpression.ParseEditable("new1") },
            [new CausalityInput(5, 9)]);
        Db.CreateUltimateSpecial(mod, "Own attack", "", 500);
        Db.CreateActiveSkill(mod, new ActiveSkillSetInput { Name = "Active", UltimateSpecialId = mod });

        // Another (hand-made) row outside the mod uses its condition and its ultimate special.
        _env.Execute($"UPDATE passive_skills SET causality_conditions = '{{\"source\": \"{mod}\", \"compiled\": {mod}}}' WHERE id = 50154976");
        _env.Execute($"INSERT INTO active_skill_sets (id, name, effect_description, condition_description, costume_special_view_id, ultimate_special_id, created_at, updated_at) " +
                     $"VALUES (999999991, 'Other', '', '', 0, {mod}, 'x', 'x')");

        var owned = Db.GetOwnedRows(mod);
        Assert.Equal([mod], owned.KeptConditions);
        Assert.True(owned.KeptUltimateSpecial);

        Db.DeleteMod(mod);
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM skill_causalities WHERE id = {mod}"));
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM ultimate_specials WHERE id = {mod}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM active_skill_sets WHERE id = {mod}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM cards WHERE id IN ({mod * 10}, {mod * 10 + 1})"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM passive_skill_sets WHERE id = {mod}"));
    }

    [Fact]
    public void An_unused_own_ultimate_special_goes_with_the_mod_and_mods_made_before_the_app_cant_be_deleted()
    {
        var mod = Db.SuggestFreeModId(123456);
        Db.CreateMod(mod, "", "Doomed", "");
        Db.CreateUltimateSpecial(mod, "Own attack", "", 500);
        Assert.Equal(1, Db.GetOwnedRows(mod).Count("ultimate_specials"));
        Db.DeleteMod(mod);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM ultimate_specials WHERE id = {mod}"));

        var rows = _env.Count("SELECT count(*) FROM cards");
        Assert.Throws<PatchDbException>(() => Db.DeleteMod(154976));
        Assert.Equal(rows, _env.Count("SELECT count(*) FROM cards"));
    }
}
