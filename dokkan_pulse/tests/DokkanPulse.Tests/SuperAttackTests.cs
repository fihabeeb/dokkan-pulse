using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>V2.5: special_sets, specials and card_specials, on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class SuperAttackDbTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;
    private const string Now = "2026-11-30 17:09:00";

    public void Dispose() => _env.Dispose();

    private long NewModWithCards()
    {
        var id = Db.SuggestFreeModId(123456);
        Db.CreateMod(id, $"SA test {id}", $"SA test {id}", "");
        Db.CreateCards(id, CardRarity.Lr, 13, 823, "Goku", "Goku");
        return id;
    }

    private static long Id(int index, long modId) => index == 0 ? modId : long.Parse($"{index}{modId}");

    /// <summary>A table's rows as stored (DBNull → null, '' → null as the app writes NULL there).</summary>
    private List<Dictionary<string, object?>> Rows(string table, string where)
    {
        using var conn = _env.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM {table} WHERE {where} ORDER BY id";
        using var r = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < r.FieldCount; i++)
                row[r.GetName(i)] = r.IsDBNull(i) || r.GetValue(i) is string { Length: 0 } ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Equal apart from the given columns (IDs, links to IDs, timestamps).</summary>
    private static void AssertSameRows(List<Dictionary<string, object?>> expected, List<Dictionary<string, object?>> actual, params string[] except)
    {
        Assert.Equal(expected.Count, actual.Count);
        var skip = except.Concat(["id", "created_at", "updated_at"]).ToHashSet();
        for (var i = 0; i < expected.Count; i++)
        foreach (var (column, value) in expected[i].Where(kv => !skip.Contains(kv.Key)))
            Assert.True(Equals(value, actual[i][column]), $"row {i}: {column} = {actual[i][column] ?? "NULL"}, expected {value ?? "NULL"}");
    }

    /// <summary>Rebuilds mod 154976's two SAs for <paramref name="mod"/> from the values in Concept/the reference rows.</summary>
    private (long Sa1, long Sa2) Rebuild154976(long mod)
    {
        var reference = Db.GetSuperAttacks(154976);
        Assert.Equal(2, reference.Count);

        long Add(SuperAttack r, string style, long eball, long view0, long view1)
        {
            var set = new SpecialSetInput
            {
                Name = r.Set.Name, Description = r.Set.Description, CausalityDescription = r.Set.CausalityDescription,
                AimTarget = 0, IncreaseRate = r.Set.IncreaseRate, LvBonus = r.Set.LvBonus, IsInactive = 0,
            };
            var setId = Db.AddSuperAttack(mod, set, new CardSpecialInput { Style = style, EballNumStart = eball, BaseViewId = view0, AwakenedViewId = view1 });
            foreach (var e in r.Effects)
                Db.AddSpecial(setId, new SpecialInput
                {
                    Type = e.Type, EfficacyType = e.EfficacyType, TargetType = e.TargetType, CalcOption = e.CalcOption,
                    Turn = e.Turn, Prob = e.Prob, EffValue1 = e.EffValue1, EffValue2 = e.EffValue2, EffValue3 = e.EffValue3,
                });
            return setId;
        }

        Assert.Equal(("Perfect Instinct", 200L, 5L, 3), (reference[0].Set.Name, reference[0].Set.IncreaseRate, reference[0].Set.LvBonus, reference[0].Effects.Count));
        Assert.Equal(("Supreme Kamehameha", 300L, 10L, 6), (reference[1].Set.Name, reference[1].Set.IncreaseRate, reference[1].Set.LvBonus, reference[1].Effects.Count));
        return (Add(reference[0], "Normal", 12, 14522, 14523), Add(reference[1], "Hyper", 18, 7637, 7638));
    }

    [Fact]
    public void Mod_154976s_two_super_attacks_rebuilt_match_column_for_column()
    {
        var mod = NewModWithCards();
        var (sa1, sa2) = Rebuild154976(mod);

        // IDs: each table its own prefix counter; specials shared by both sets; card_specials 0 card then 1 card per SA
        Assert.Equal((mod, Id(1, mod)), (sa1, sa2));
        Assert.Equal(Enumerable.Range(0, 9).Select(i => Id(i, mod)), Rows("specials", $"special_set_id IN ({sa1}, {sa2})").Select(r => (long)r["id"]!));
        var cardRows = Rows("card_specials", $"card_id IN ({mod * 10}, {mod * 10 + 1})");
        Assert.Equal([Id(0, mod), Id(1, mod), Id(2, mod), Id(3, mod)], cardRows.Select(r => (long)r["id"]!));
        Assert.Equal([mod * 10, mod * 10 + 1, mod * 10, mod * 10 + 1], cardRows.Select(r => (long)r["card_id"]!));
        Assert.Equal([sa1, sa1, sa2, sa2], cardRows.Select(r => (long)r["special_set_id"]!));

        AssertSameRows(Rows("special_sets", "id IN (154976, 1154976)"), Rows("special_sets", $"id IN ({sa1}, {sa2})"));
        AssertSameRows(Rows("specials", "special_set_id IN (154976, 1154976)"), Rows("specials", $"special_set_id IN ({sa1}, {sa2})"), "special_set_id");
        AssertSameRows(Rows("card_specials", "card_id IN (1549760, 1549761)"), cardRows, "card_id", "special_set_id");

        // NULL where the old rows have ''
        Assert.All(cardRows, r => Assert.Null(r["special_asset_id"]));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM specials WHERE special_set_id IN ({sa1}, {sa2}) AND causality_conditions IS NOT NULL"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_specials WHERE card_id IN ({mod * 10}, {mod * 10 + 1}) AND (causality_conditions IS NOT NULL OR special_asset_id IS NOT NULL)"));
        Assert.Equal(4, _env.Count($"SELECT count(*) FROM card_specials WHERE card_id IN ({mod * 10}, {mod * 10 + 1}) AND created_at = '{Now}'"));
    }

    [Fact]
    public void Defaults_of_a_new_sa_are_the_12_ki_normal_with_bonus_5_at_lv_20()
    {
        var input = new CardSpecialInput();
        Assert.Equal(("Normal", 12L, 5L, 20L, 0L, 0L), (input.Style, input.EballNumStart, input.SpecialBonusId1, input.SpecialBonusLv1, input.SpecialBonusId2, input.Priority));
        Assert.Null(input.SpecialAssetId);
        Assert.Equal(14523, SuperAttackDefaults.AwakenedView(14522));
        Assert.Equal(["Normal", "Hyper", "Extra", "Condition", "FullPower"], SuperAttackDefaults.Styles);
    }

    [Fact]
    public void Unchanged_sa_writes_nothing_and_changes_write_set_and_both_cards()
    {
        var mod = NewModWithCards();
        var (sa1, _) = Rebuild154976(mod);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;
        var sa = Db.GetSuperAttack(sa1)!;
        var set = new SpecialSetInput { Name = sa.Set.Name, Description = sa.Set.Description, IncreaseRate = 200, LvBonus = 5 };
        var cards = new CardSpecialInput { BaseViewId = 14522, AwakenedViewId = 14523 };

        Assert.False(Db.UpdateSuperAttack(sa1, set, cards));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);

        _env.Tick(60);
        Assert.True(Db.UpdateSuperAttack(sa1, set with { IncreaseRate = 220 }, cards with { AwakenedViewId = 14524, EballNumStart = 14 }));
        sa = Db.GetSuperAttack(sa1)!;
        Assert.Equal(220, sa.Set.IncreaseRate);
        Assert.Equal((14522L, 14524L), (sa.Base!.ViewId, sa.Awakened!.ViewId));
        Assert.Equal((14L, 14L), (sa.Base.EballNumStart, sa.Awakened.EballNumStart));
        Assert.Equal("2026-11-30 17:10:00", sa.Awakened.UpdatedAt);
    }

    [Fact]
    public void Deleting_an_sa_leaves_nothing_behind_and_keeps_the_other()
    {
        var mod = NewModWithCards();
        var (sa1, sa2) = Rebuild154976(mod);
        // own conditions on an effect and on the card rows of SA 2
        var sa = Db.GetSuperAttack(sa2)!;
        Db.UpdateSuperAttack(sa2, new SpecialSetInput { Name = sa.Set.Name, Description = sa.Set.Description, IncreaseRate = 300, LvBonus = 10 },
            new CardSpecialInput { Style = "Hyper", EballNumStart = 18, BaseViewId = 7637, AwakenedViewId = 7638, Conditions = ConditionExpression.ParseEditable("new1") },
            [new CausalityInput(1, 40)]);
        var effect = Db.AddSpecial(sa2, new SpecialInput { EfficacyType = 1, TargetType = 1, CalcOption = 2, Turn = 1, Conditions = ConditionExpression.ParseEditable("new1") },
            [new CausalityInput(2, 3)]);
        var ownConditions = Db.GetModConditions(mod).Select(c => c.Id).ToList();
        Assert.Equal(2, ownConditions.Count);

        Db.DeleteSuperAttack(sa2);

        Assert.Equal(0, _env.Count($"SELECT count(*) FROM special_sets WHERE id = {sa2}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM specials WHERE special_set_id = {sa2}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_specials WHERE special_set_id = {sa2}"));
        Assert.Empty(Db.GetModConditions(mod));
        Assert.Null(Db.GetSpecial(effect.Id));
        var left = Assert.Single(Db.GetSuperAttacks(mod));
        Assert.Equal(sa1, left.Set.Id);
        Assert.Equal(3, left.Effects.Count);
        Assert.NotNull(left.Base);
        Assert.NotNull(left.Awakened);
        Assert.Equal(2, Db.GetSuperAttacks(154976).Count);           // other mods untouched
    }

    [Fact]
    public void Conditions_used_only_by_sa_rows_survive_passive_and_leader_saves()
    {
        var mod = NewModWithCards();
        var (sa1, _) = Rebuild154976(mod);
        var effect = Db.AddSpecial(sa1, new SpecialInput { EfficacyType = 1, TargetType = 1, CalcOption = 2, Turn = 1, Conditions = ConditionExpression.ParseEditable("new1&2122") },
            [new CausalityInput(1, 50)]);
        var effectCondition = ConditionExpression.FromColumnValue(effect.CausalityConditions)!.Ids().First(id => id != 2122);
        var sa = Db.GetSuperAttack(sa1)!;
        Db.UpdateSuperAttack(sa1, new SpecialSetInput { Name = sa.Set.Name, Description = sa.Set.Description, IncreaseRate = 200, LvBonus = 5 },
            new CardSpecialInput { BaseViewId = 14522, AwakenedViewId = 14523, Conditions = ConditionExpression.ParseEditable("new1") }, [new CausalityInput(3, 18)]);
        var cardCondition = ConditionExpression.FromColumnValue(Db.GetSuperAttack(sa1)!.Base!.CausalityConditions)!.Ids().Single();
        Assert.Equal(cardCondition, ConditionExpression.FromColumnValue(Db.GetSuperAttack(sa1)!.Awakened!.CausalityConditions)!.Ids().Single());

        // passive and leader saves run the cleanup
        var passive = Db.AddPassive(mod, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 10 });
        Db.UpdatePassive(passive.Id, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 20 });
        Db.DeletePassive(passive.Id);
        Db.CreateLeaderSkillSet(mod, "L", "");
        var leader = Db.AddLeaderSkill(mod, new LeaderSkillInput { TargetType = 2, EfficacyType = 5, EfficacyValues = "[3,0,0]" });
        Db.DeleteLeaderSkill(leader.Id);

        Assert.True(Db.HasOwnCondition(effectCondition));
        Assert.True(Db.HasOwnCondition(cardCondition));

        // dropping them from the SA rows cleans them up
        Db.UpdateSpecial(effect.Id, new SpecialInput { EfficacyType = 1, TargetType = 1, CalcOption = 2, Turn = 1 });
        Assert.False(Db.HasOwnCondition(effectCondition));
        Db.UpdateSuperAttack(sa1, new SpecialSetInput { Name = sa.Set.Name, Description = sa.Set.Description, IncreaseRate = 200, LvBonus = 5 },
            new CardSpecialInput { BaseViewId = 14522, AwakenedViewId = 14523 });
        Assert.False(Db.HasOwnCondition(cardCondition));
        Assert.Null(Db.GetSuperAttack(sa1)!.Base!.CausalityConditions);
    }

    [Fact]
    public void Effects_edit_and_delete()
    {
        var mod = NewModWithCards();
        var (sa1, _) = Rebuild154976(mod);
        var e = Db.GetSuperAttack(sa1)!.Effects[0];
        var input = new SpecialInput { Type = e.Type, EfficacyType = e.EfficacyType, TargetType = e.TargetType, CalcOption = e.CalcOption, Turn = e.Turn, Prob = e.Prob, EffValue1 = e.EffValue1 };
        Assert.True(Db.IsSpecialUnchanged(e.Id, input));
        Assert.Equal(55, Db.UpdateSpecial(e.Id, input with { EffValue1 = 55, Type = SuperAttackDefaults.ExtraEfficacy }).EffValue1);
        Assert.Throws<PatchDbException>(() => Db.UpdateSpecial(e.Id, input with { Type = "Special::Nope" }));
        Db.DeleteSpecial(e.Id);
        Assert.Equal(2, Db.GetSuperAttack(sa1)!.Effects.Count);
        Assert.Throws<PatchDbException>(() => Db.DeleteSpecial(154976));                  // not an app mod's effect
        Assert.Throws<PatchDbException>(() => Db.DeleteSuperAttack(154976));
    }

    [Fact]
    public void An_sa_needs_both_cards_a_name_and_views()
    {
        var mod = Db.SuggestFreeModId(123456);
        Db.CreateMod(mod, "No cards", "No cards", "");
        var set = new SpecialSetInput { Name = "X", IncreaseRate = 200, LvBonus = 5 };
        Assert.Contains("Create the cards first", Assert.Throws<PatchDbException>(() =>
            Db.AddSuperAttack(mod, set, new CardSpecialInput { BaseViewId = 1, AwakenedViewId = 2 })).Message);
        Db.CreateCards(mod, CardRarity.Tur, 10, 1, "x", "x");
        Assert.Throws<PatchDbException>(() => Db.AddSuperAttack(mod, set with { Name = " " }, new CardSpecialInput { BaseViewId = 1, AwakenedViewId = 2 }));
        Assert.Throws<PatchDbException>(() => Db.AddSuperAttack(mod, set, new CardSpecialInput { BaseViewId = 1 }));
        Assert.Throws<PatchDbException>(() => Db.AddSuperAttack(mod, set, new CardSpecialInput { Style = "Big", BaseViewId = 1, AwakenedViewId = 2 }));
        Assert.Empty(Db.GetSuperAttacks(mod));
    }
}

/// <summary>
/// New SA IDs that exist in the game DB are refused. The real game DB has no rows a valid mod's SA IDs
/// can reach, so this uses a stand-in game DB: the real schemas, with one planted clashing row each.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class SuperAttackClashTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private const long Mod = 345678;
    private readonly PatchDbEnv _env;

    public SuperAttackClashTests(GameDbFixture game)
    {
        var path = _tmp.Combine("mini_game.db");
        using (var real = new SqliteConnection($"Data Source={game.GamePath};Mode=ReadOnly"))
        using (var mini = new SqliteConnection($"Data Source={path}"))
        {
            real.Open();
            mini.Open();
            foreach (var table in new[] { "passive_skills", "passive_skill_set_relations", "passive_skill_sets", "skill_causalities", "special_sets", "specials", "card_specials" })
            {
                using var read = real.CreateCommand();
                read.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $n";
                read.Parameters.AddWithValue("$n", table);
                using var create = mini.CreateCommand();
                create.CommandText = (string)read.ExecuteScalar()!;
                create.ExecuteNonQuery();
            }
            using var plant = mini.CreateCommand();
            // the 2nd SA's set, the 2nd effect, and the 1 card's row of the 1st SA would land on these
            plant.CommandText = $"""
                INSERT INTO special_sets (id, name, description, aim_target, increase_rate, lv_bonus, is_inactive, created_at, updated_at) VALUES (1{Mod}, 'x', 'x', 0, 0, 0, 0, 'x', 'x');
                INSERT INTO specials (id, special_set_id, type, efficacy_type, target_type, calc_option, turn, prob, eff_value1, eff_value2, eff_value3, created_at, updated_at) VALUES (1{Mod}, 1, 'x', 0, 0, 0, 0, 0, 0, 0, 0, 'x', 'x');
                """;
            plant.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        _env = new PatchDbEnv(new GameReference(path, game.Codes));
        _env.Mods.Add(new ModInfo(Mod, "Older mod", "2026-11-30 17:09:00"));
    }

    public void Dispose()
    {
        _env.Dispose();
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    [Fact]
    public void Clashing_set_and_effect_ids_are_refused_and_nothing_is_written()
    {
        var db = _env.Db;
        db.CreateCards(Mod, CardRarity.Tur, 13, 1, "x", "x");
        var set = new SpecialSetInput { Name = "SA", IncreaseRate = 200, LvBonus = 5 };
        var cards = new CardSpecialInput { BaseViewId = 1, AwakenedViewId = 2 };
        var sa1 = db.AddSuperAttack(Mod, set, cards);                          // set 345678: free
        Assert.Equal(Mod, sa1);
        db.AddSpecial(sa1, new SpecialInput { EfficacyType = 1, TargetType = 1, CalcOption = 2, Turn = 1 });   // effect 345678: free

        var before = (_env.Count("SELECT count(*) FROM special_sets"), _env.Count("SELECT count(*) FROM specials"), _env.Count("SELECT count(*) FROM card_specials"));
        Assert.Contains($"1{Mod}", Assert.Throws<PatchDbException>(() => db.AddSuperAttack(Mod, set, cards)).Message);
        Assert.Contains("game DB", Assert.Throws<PatchDbException>(() => db.AddSpecial(sa1, new SpecialInput { EfficacyType = 1, TargetType = 1 })).Message);
        Assert.Equal(before, (_env.Count("SELECT count(*) FROM special_sets"), _env.Count("SELECT count(*) FROM specials"), _env.Count("SELECT count(*) FROM card_specials")));
    }
}

/// <summary>The Super Attacks tab (view model).</summary>
[Collection(GameDbCollection.Name)]
public sealed class SuperAttacksTabTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public SuperAttacksTabTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private ModEditorViewModel NewModEditor(bool cards = true, Action? back = null)
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "SA Tab Test";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(_services, _dialogs, opened!.Value, back ?? (() => { }));
        if (cards)
        {
            editor.Card.NewElementId = 13;
            editor.Card.NewCharacterId = 823;
            editor.Card.NewName = "Goku (Ultra Instinct)";
            editor.Card.CreateCardsCommand.Execute(null);
            Assert.True(editor.Card.HasCards);
        }
        return editor;
    }

    private static void FillDefaultSa(SuperAttacksEditorViewModel sa)
    {
        sa.AddDefaultSaCommand.Execute(null);
        sa.Name = "Perfect Instinct";
        sa.Description = "Raises DEF, raises ATK for 1 turn;\nhigh chance of greatly raising ATK";
        sa.IncreaseRateText = "200";
        sa.LvBonusText = "5";
        sa.BaseViewId = 14522;
    }

    [Fact]
    public void Tab_needs_the_cards_and_follows_the_card_tab()
    {
        var editor = NewModEditor(cards: false);
        Assert.Equal(3, ModEditorViewModel.SuperAttacksTab);
        Assert.Equal(5, ModEditorViewModel.PassiveTab);
        var sa = editor.SuperAttacks;
        Assert.True(sa.HasNoCards);
        editor.SelectedTab = ModEditorViewModel.SuperAttacksTab;
        sa.GoToCardTabCommand.Execute(null);
        Assert.Equal(ModEditorViewModel.CardTab, editor.SelectedTab);

        editor.Card.NewElementId = 13;
        editor.Card.NewCharacterId = 823;
        editor.Card.NewName = "Goku (Ultra Instinct)";
        editor.Card.CreateCardsCommand.Execute(null);
        Assert.True(sa.HasCards);
        Assert.True(sa.CanAddDefault);
    }

    [Fact]
    public void Default_12_ki_sa_view_plus_one_and_effects()
    {
        var editor = NewModEditor();
        var sa = editor.SuperAttacks;
        FillDefaultSa(sa);
        Assert.True(sa.IsDraft);
        Assert.Equal(("Normal", "12", 5L, "20", 0L), (sa.Style, sa.EballText, sa.Bonus1Id, sa.Bonus1LvText, sa.Bonus2Id));
        Assert.Equal(14523, sa.AwakenedViewId);                          // 1 card = 0 card + 1
        sa.BaseViewId = 7637;
        Assert.Equal(7638, sa.AwakenedViewId);                           // still following
        sa.AwakenedViewId = 7640;
        sa.BaseViewId = 14522;
        Assert.Equal(7640, sa.AwakenedViewId);                           // changed by hand: kept
        sa.AwakenedViewId = 14523;
        Assert.False(sa.AddEffectCommand.CanExecute(null));              // save the SA first

        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        Assert.Equal(editor.ModId, sa.SetId);
        Assert.False(sa.HasUnsavedChanges);
        var stored = _services.Db!.GetSuperAttack(editor.ModId)!;
        Assert.Equal("Raises DEF, raises ATK for 1 turn;\r\nhigh chance of greatly raising ATK", stored.Set.Description);
        Assert.Equal((14522L, 14523L), (stored.Base!.ViewId, stored.Awakened!.ViewId));
        Assert.Equal(("Normal", 12L, 5L, 20L), (stored.Base.Style, stored.Base.EballNumStart, stored.Base.SpecialBonusId1, stored.Base.SpecialBonusLv1));

        // an effect, labelled from the passive codes
        sa.EfficacyId = 2;
        sa.TargetId = 1;
        sa.CalcOptionId = 2;
        sa.TurnText = "99";
        sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        Assert.Single(sa.Effects);
        Assert.Equal(editor.ModId, sa.Effects[0].Id);
        Assert.Contains("1 effect", sa.SuperAttacks[0].Subtitle);

        // second SA defaults to an 18-Ki Hyper
        sa.AddSaCommand.Execute(null);
        Assert.Equal(("Hyper", "18"), (sa.Style, sa.EballText));
        sa.Name = "Supreme Kamehameha";
        sa.IncreaseRateText = "300";
        sa.LvBonusText = "10";
        sa.BaseViewId = 7637;
        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        Assert.Equal(2, sa.SuperAttacks.Count);
        Assert.StartsWith("18 Ki · Hyper", sa.SuperAttacks[1].Title);
        var cards = _services.Db.GetSuperAttack(long.Parse($"1{editor.ModId}"))!;
        Assert.Equal((long.Parse($"2{editor.ModId}"), long.Parse($"3{editor.ModId}")), (cards.Base!.Id, cards.Awakened!.Id));
        Assert.Equal((7637L, 7638L), (cards.Base.ViewId, cards.Awakened.ViewId));
    }

    [Fact]
    public void Missing_fields_are_refused_and_delete_sa_asks()
    {
        var editor = NewModEditor();
        var sa = editor.SuperAttacks;
        sa.AddDefaultSaCommand.Execute(null);
        sa.SaveSaCommand.Execute(null);
        Assert.True(sa.MessageIsError);
        Assert.Contains("name", sa.Message);
        Assert.Contains("view_id", sa.Message);
        Assert.Empty(_services.Db!.GetSuperAttacks(editor.ModId));

        FillDefaultSa(sa);
        sa.SaveSaCommand.Execute(null);
        _dialogs.ConfirmAnswer = false;
        sa.DeleteSaCommand.Execute(null);
        Assert.Single(_services.Db.GetSuperAttacks(editor.ModId));
        _dialogs.ConfirmAnswer = true;
        sa.DeleteSaCommand.Execute(null);
        Assert.Empty(_services.Db.GetSuperAttacks(editor.ModId));
        Assert.True(sa.CanAddDefault);
    }

    [Fact]
    public void Unsaved_changes_ask_before_leaving_and_ctrl_s_saves()
    {
        var left = false;
        var editor = NewModEditor(back: () => left = true);
        var sa = editor.SuperAttacks;
        FillDefaultSa(sa);
        Assert.True(sa.HasUnsavedChanges);                               // a draft

        _dialogs.ConfirmAnswer = false;
        editor.BackCommand.Execute(null);
        Assert.False(left);
        Assert.Contains("Super Attacks tab", _dialogs.Confirms[^1]);

        sa.SaveAll();                                                    // Ctrl+S
        Assert.False(sa.HasUnsavedChanges);
        sa.IncreaseRateText = "250";
        Assert.True(sa.HasUnsavedChanges);
        sa.SaveAll();
        Assert.Equal(250, _services.Db!.GetSuperAttack(editor.ModId)!.Set.IncreaseRate);
        editor.BackCommand.Execute(null);
        Assert.True(left);
    }

    [Fact]
    public void Card_conditions_are_written_to_both_cards()
    {
        var editor = NewModEditor();
        var sa = editor.SuperAttacks;
        FillDefaultSa(sa);
        sa.CardConditions.Set("new1", [new CausalityInput(1, 40)]);
        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        var stored = _services.Db!.GetSuperAttack(editor.ModId)!;
        Assert.NotNull(stored.Base!.CausalityConditions);
        Assert.Equal(stored.Base.CausalityConditions, stored.Awakened!.CausalityConditions);
        Assert.Single(_services.Db.GetModConditions(editor.ModId));
    }
}
