using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>
/// V2.8: the release walkthrough, through the screens' view models as a user would click, on a COPY of
/// mine 2.sqlite: copy an official card, build a TUR from scratch on every tab, copy 154976, delete things
/// on each tab, remove the cards, then Delete mod – and check nothing is left behind.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class WalkthroughTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();

    public WalkthroughTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    /// <summary>The New mod form, filled by <paramref name="fill"/>, then Create; returns the opened editor.</summary>
    private ModEditorViewModel NewMod(Action<NewModViewModel> fill)
    {
        NewModResult? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, _ => { }, r => opened = r);
        list.StartNewModCommand.Execute(null);
        var form = list.NewMod!;
        fill(form);
        form.CreateCommand.Execute(null);
        Assert.True(opened != null, form.Error);
        var editor = new ModEditorViewModel(_services, _dialogs, opened.ModId, () => { });
        editor.ShowNewMod(opened);
        return editor;
    }

    /// <summary>How many rows in each V1 / V2 table follow the mod's ID scheme or are its cards.</summary>
    private Dictionary<string, int> RowsOf(long mod)
    {
        var counts = new Dictionary<string, int>();
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Db.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        foreach (var table in IdAllocator.Schemes.Keys.Append("ultimate_specials"))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT id FROM {table}";
            using var r = cmd.ExecuteReader();
            var n = 0;
            while (r.Read())
            {
                var id = Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture);
                if (table == "cards" ? id / 10 == mod && id % 10 <= 1 : table == "ultimate_specials" ? id == mod : IdAllocator.BelongsTo(id, mod)) n++;
            }
            if (n > 0) counts[table] = n;
        }
        return counts;
    }

    private long TotalRows()
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Db.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        long total = 0;
        foreach (var table in IdAllocator.Schemes.Keys.Append("ultimate_specials"))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM {table}";
            total += Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        return total;
    }

    private void DeleteMod(ModEditorViewModel editor)
    {
        _dialogs.ConfirmAnswer = true;
        editor.DeleteModCommand.Execute(null);
        Assert.Empty(_dialogs.Errors);
        Assert.StartsWith($"Delete mod {editor.ModId} ", _dialogs.Confirms[^1]);
        Assert.Empty(RowsOf(editor.ModId));
        Assert.DoesNotContain(Db.Mods, m => m.ModId == editor.ModId);
    }

    // ------------------------------------------------------------------ 1. copy an official card

    [Fact]
    public void Copy_the_official_LR_Goku_UI_every_tab_shows_it_then_delete_the_mod()
    {
        var before = TotalRows();
        var editor = NewMod(f =>
        {
            f.IsCopyOfficial = true;
            f.SourceCardId = 1020310;
        });

        Assert.Equal(ModEditorViewModel.CardTab, editor.SelectedTab);
        Assert.StartsWith("Copied official card 1020310", editor.Card.Message);
        Assert.True(editor.Card.HasCards);
        Assert.Equal("Goku (Ultra Instinct)", editor.Card.Name);
        Assert.Equal(10L, editor.Card.ElementId);
        Assert.Equal(18, editor.Categories.Items.Count);
        Assert.True(editor.Leader.HasSet);
        Assert.Equal(5, editor.Leader.Rows.Count);
        Assert.Equal(4, editor.SuperAttacks.SuperAttacks.Count);
        Assert.True(editor.Active.HasActive);
        Assert.Equal("Strike of Fury", editor.Active.Name);
        Assert.Equal(6, editor.Rows.Count);
        Assert.False(string.IsNullOrWhiteSpace(editor.PassiveName));

        DeleteMod(editor);
        Assert.Equal(before, TotalRows());
    }

    // ------------------------------------------------------------------ 2. from scratch, every tab

    [Fact]
    public void From_scratch_TUR_fill_every_tab_delete_on_each_tab_remove_cards_then_delete_the_mod()
    {
        var before = TotalRows();
        var editor = NewMod(f =>
        {
            f.IsFromScratch = true;
            f.PassiveName = "Walkthrough";
            f.NewIsTur = true;
            f.NewElementId = 21;
            f.NewCharacterId = 823;
            f.NewName = "Goku (Ultra Instinct)";
        });
        var mod = editor.ModId;

        // Card
        var card = editor.Card;
        Assert.True(card.HasCards);
        var hp = card.Groups.SelectMany(g => g.Fields).First(f => f.Name == "hp_max");
        hp.Base = "10000";
        hp.Awakened = "12000";
        card.SaveCommand.Execute(null);
        Assert.False(card.MessageIsError, card.Message);
        Assert.Equal((10000L, 12000L), (Db.GetCards(mod).Base!.Long("hp_max")!.Value, Db.GetCards(mod).Awakened!.Long("hp_max")!.Value));

        // Categories
        var cats = editor.Categories;
        foreach (var id in new long[] { 66, 22, 8 })
        {
            cats.NewCategoryId = id;
            cats.AddCommand.Execute(null);
        }
        cats.SaveCommand.Execute(null);
        Assert.Equal([66L, 22, 8], Db.GetCategories(mod).Base);
        Assert.True(Db.GetCategories(mod).Same);

        // Leader skill: set + 2 rows
        var leader = editor.Leader;
        leader.SetName = "Silver Radiance of Might";
        leader.SetDescription = "Ki +3, HP/ATK/DEF +220%";
        leader.CreateSetCommand.Execute(null);
        foreach (var (eff, a, b, c, calc) in new[] { (104L, 220L, 220L, 220L, 2L), (5L, 3L, 0L, 0L, 0L) })
        {
            leader.ExecTimingId = 1;
            leader.TargetId = 2;
            leader.SubTargetId = 329;
            leader.EfficacyId = eff;
            leader.Value1Text = a.ToString();
            leader.Value2Text = b.ToString();
            leader.Value3Text = c.ToString();
            leader.CalcOptionId = calc;
            leader.AddNewCommand.Execute(null);
            Assert.False(leader.MessageIsError, leader.Message);
        }
        Assert.Equal(2, Db.GetLeaderSkills(mod).Count);

        // Super Attacks: the default 12-Ki (started by From scratch), then an 18-Ki Hyper with a condition
        var sa = editor.SuperAttacks;
        Assert.True(sa.IsDraft);
        sa.Name = "Perfect Instinct";
        sa.Description = "Raises DEF";
        sa.IncreaseRateText = "200";
        sa.LvBonusText = "5";
        sa.BaseViewId = 14522;
        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        sa.EfficacyId = 2; sa.TargetId = 1; sa.CalcOptionId = 2; sa.TurnText = "99"; sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);

        sa.AddSaCommand.Execute(null);
        Assert.Equal(("Hyper", "18"), (sa.Style, sa.EballText));
        sa.Name = "Supreme Kamehameha";
        sa.Description = "Raises ATK";
        sa.IncreaseRateText = "300";
        sa.LvBonusText = "10";
        sa.BaseViewId = 7637;
        sa.CardConditions.Set("new1", [new CausalityInput(1, 40)]);
        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        sa.EfficacyId = 1; sa.TargetId = 1; sa.CalcOptionId = 2; sa.TurnText = "99"; sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        sa.EfficacyId = 2; sa.TargetId = 1; sa.CalcOptionId = 2; sa.TurnText = "5"; sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        var sas = Db.GetSuperAttacks(mod);
        Assert.Equal([12L, 18], sas.Select(s => s.Base!.EballNumStart));
        Assert.Equal([1, 2], sas.Select(s => s.Effects.Count));
        Assert.All(sas, s => Assert.NotNull(s.Awakened));

        // Active skill + effect
        var active = editor.Active;
        active.CreateCommand.Execute(null);
        active.Name = "Strike of Fury";
        active.EffectDescription = "Causes catastrophic damage";
        active.ConditionDescription = "From turn 7";
        active.TurnText = "99";
        active.UltimateSpecialId = 11;
        active.SpecialViewId = 7725;
        active.Conditions.Set("new1", [new CausalityInput(5, 9)]);
        active.SaveSetCommand.Execute(null);
        Assert.False(active.MessageIsError, active.Message);
        active.EfficacyId = 3; active.TargetId = 1; active.EffVal1Text = "20"; active.EffVal2Text = "20";
        active.AddEffectCommand.Execute(null);
        Assert.False(active.MessageIsError, active.Message);
        Assert.Single(Db.GetActiveSkill(mod)!.Effects);

        // Passives: one with a new condition (builder), one with a built-in, one with none
        _dialogs.OnConditionBuilder = b =>
        {
            b.NewTypeId = 1;
            b.NewValue1Text = "50";
            b.AddNewCommand.Execute(null);
            b.OkCommand.Execute(null);
            return b.Result != null;
        };
        editor.SelectedTab = ModEditorViewModel.PassiveTab;
        void Passive(long efficacy, string value1, Action? conditions)
        {
            editor.ClearCommand.Execute(null);
            editor.ExecTimingId = 1; editor.EfficacyId = efficacy; editor.TargetId = 1; editor.CalcOptionId = 2;
            editor.EffValue1Text = value1;
            conditions?.Invoke();
            editor.AddNewCommand.Execute(null);
        }
        Passive(1, "100", () => editor.OpenConditionBuilderCommand.Execute(null));
        Passive(2, "100", () => editor.ConditionsText = "2122");
        Passive(78, "0", null);
        Assert.Equal(3, editor.Rows.Count);
        Assert.Equal(3, Db.GetModConditions(mod).Count);             // SA, active, passive – each its own

        var full = RowsOf(mod);
        Assert.Equal(2, full["cards"]);
        Assert.Equal(6, full["card_card_categories"]);
        Assert.Equal(4, full["card_specials"]);
        Assert.Equal(3, full["specials"]);

        // ---------------- delete things on each tab
        _dialogs.ConfirmAnswer = true;

        editor.SelectedRow = editor.Rows.First(r => r.Row.CausalityConditions?.Contains(mod.ToString()) == true);
        editor.DeleteCommand.Execute(null);
        Assert.Equal(2, editor.Rows.Count);

        leader.SelectedRow = leader.Rows[1];
        leader.DeleteCommand.Execute(null);
        Assert.Single(Db.GetLeaderSkills(mod));
        leader.RemoveLeaderSkillCommand.Execute(null);
        Assert.Null(Db.GetLeaderSkillSet(mod));
        Assert.Empty(Db.GetLeaderSkills(mod));

        sa.Load(sas[1].Set.Id);
        sa.SelectedEffect = sa.Effects[0];
        sa.DeleteEffectCommand.Execute(null);
        Assert.Single(Db.GetSuperAttacks(mod)[1].Effects);
        sa.DeleteSaCommand.Execute(null);
        Assert.Single(Db.GetSuperAttacks(mod));

        active.SelectedEffect = active.Effects[0];
        active.DeleteEffectCommand.Execute(null);
        Assert.Empty(Db.GetActiveSkill(mod)!.Effects);
        active.RemoveCommand.Execute(null);
        Assert.Null(Db.GetActiveSkill(mod));

        while (cats.Items.Count > 0) cats.RemoveCommand.Execute(cats.Items[0]);
        cats.SaveCommand.Execute(null);
        Assert.Empty(Db.GetCategories(mod).Rows);

        sa.Load();
        sa.DeleteSaCommand.Execute(null);
        Assert.Empty(Db.GetSuperAttacks(mod));

        card.RemoveCommand.Execute(null);
        Assert.Equal((null, null), Db.GetCards(mod));

        // Only the passive set, its 2 rows and their relations, and the mod's own card identity (V3.2; it stays when
        // the cards are removed, so making them again reuses it) are left; every own condition went with its row.
        var left = RowsOf(mod);
        Assert.Equal(new Dictionary<string, int>
        {
            ["passive_skills"] = 2, ["passive_skill_set_relations"] = 2, ["passive_skill_sets"] = 1, [PatchDb.IdentityTable] = 1,
        }, left);
        Assert.Empty(_dialogs.Errors);

        DeleteMod(editor);
        Assert.Equal(before, TotalRows());
    }

    // ------------------------------------------------------------------ 3. copy one of my mods

    [Fact]
    public void Copy_my_mod_154976_every_tab_shows_it_then_delete_the_mod()
    {
        var before = TotalRows();
        var source = RowsOf(154976);
        var editor = NewMod(f =>
        {
            f.IsCopyMine = true;
            f.SourceCardId = 1549760;
        });

        Assert.Equal("True Ultra Instinct", editor.PassiveName);
        Assert.Equal("Goku (Ultra Instinct)", editor.Card.Name);
        Assert.Equal(18, editor.Categories.Items.Count);
        Assert.Equal(2, editor.Leader.Rows.Count);
        Assert.Equal(2, editor.SuperAttacks.SuperAttacks.Count);
        Assert.Equal("Strike of Fury", editor.Active.Name);
        Assert.Single(editor.Active.Effects);
        Assert.Equal(51, editor.Rows.Count);

        var copy = RowsOf(editor.ModId);
        // Same rows per table as 154976, plus its own card identity (V3.2) with identity 594's 3 set relations.
        var expected = source.Where(kv => kv.Key != "ultimate_specials").ToDictionary();
        expected[PatchDb.IdentityTable] = 1;
        expected[PatchDb.IdentitySetTable] = 3;
        Assert.Equal(expected, copy);

        DeleteMod(editor);
        Assert.Equal(before, TotalRows());
        Assert.Equal(source, RowsOf(154976));
    }
}
