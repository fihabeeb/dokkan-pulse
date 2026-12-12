using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>V2.6: active_skill_sets, active_skills, card_active_skills (and ultimate_specials), on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class ActiveSkillDbTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    private long NewModWithCards()
    {
        var id = Db.SuggestFreeModId(123456);
        Db.CreateMod(id, $"Active test {id}", $"Active test {id}", "");
        Db.CreateCards(id, CardRarity.Lr, 13, 823, "Goku", "Goku");
        return id;
    }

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

    private static void AssertSameRows(List<Dictionary<string, object?>> expected, List<Dictionary<string, object?>> actual, params string[] except)
    {
        Assert.Equal(expected.Count, actual.Count);
        var skip = except.Concat(["id", "created_at", "updated_at"]).ToHashSet();
        for (var i = 0; i < expected.Count; i++)
        foreach (var (column, value) in expected[i].Where(kv => !skip.Contains(kv.Key)))
            Assert.True(Equals(value, actual[i][column]), $"row {i}: {column} = {actual[i][column] ?? "NULL"}, expected {value ?? "NULL"}");
    }

    /// <summary>Mod 154976's active skill, rebuilt for <paramref name="mod"/> with its own "turn" condition.</summary>
    private void Rebuild154976(long mod)
    {
        var reference = Db.GetActiveSkill(154976)!;
        Assert.Equal(("Strike of Fury", 99L, 1L, 449966L, 7725L, 473L), (reference.Set.Name, reference.Set.Turn, reference.Set.ExecLimit,
            reference.Set.UltimateSpecialId!.Value, reference.Set.SpecialViewId!.Value, reference.Set.BgmId!.Value));
        Db.CreateActiveSkill(mod, new ActiveSkillSetInput
        {
            Name = "Strike of Fury", EffectDescription = reference.Set.EffectDescription.Replace("\r\n", "\n"),
            ConditionDescription = reference.Set.ConditionDescription.Replace("\r\n", "\n"), Turn = 99, ExecLimit = 1,
            Conditions = ConditionExpression.ParseEditable("new1"), UltimateSpecialId = 449966, SpecialViewId = 7725, BgmId = 473,
        }, [new CausalityInput(5, 9)]);
        Db.AddActiveEffect(mod, new ActiveSkillInput { TargetType = 1, SubTargetTypeSetId = 0, CalcOption = 2, EfficacyType = 3, EffVal1 = 20, EffVal2 = 20, ThumbEffectId = 5015 });
    }

    [Fact]
    public void Mod_154976s_active_skill_rebuilt_matches_column_for_column()
    {
        var mod = NewModWithCards();
        Rebuild154976(mod);

        AssertSameRows(Rows("active_skill_sets", "id = 154976"), Rows("active_skill_sets", $"id = {mod}"), "causality_conditions");
        AssertSameRows(Rows("active_skills", "active_skill_set_id = 154976"), Rows("active_skills", $"active_skill_set_id = {mod}"), "active_skill_set_id");
        AssertSameRows(Rows("card_active_skills", "active_skill_set_id = 154976"), Rows("card_active_skills", $"active_skill_set_id = {mod}"),
            "card_id", "active_skill_set_id");

        // the condition is the mod's own "turn" condition, written like 154976's
        Assert.Equal($"{{\"source\": \"{mod}\", \"compiled\": {mod}}}",
            _env.Scalar($"SELECT causality_conditions FROM active_skill_sets WHERE id = {mod}"));
        AssertSameRows(Rows("skill_causalities", "id = 154976"), Rows("skill_causalities", $"id = {mod}"));

        // IDs: set = mod ID; effect and card row from their prefix counters; the card row on the awakened card only
        Assert.Equal(mod, (long)_env.Scalar($"SELECT id FROM active_skills WHERE active_skill_set_id = {mod}")!);
        var card = Assert.Single(Rows("card_active_skills", $"active_skill_set_id = {mod}"));
        Assert.Equal((mod, mod * 10 + 1), ((long)card["id"]!, (long)card["card_id"]!));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_active_skills WHERE card_id = {mod * 10}"));
        // NULL where 154976 has ''
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM active_skills WHERE active_skill_set_id = {mod} AND effect_se_id IS NULL AND efficacy_values IS NULL"));
    }

    [Fact]
    public void Unchanged_writes_nothing_and_one_active_skill_per_mod()
    {
        var mod = NewModWithCards();
        var input = new ActiveSkillSetInput { Name = "A", EffectDescription = "x\ny", ConditionDescription = "c", SpecialViewId = 7725 };
        Db.CreateActiveSkill(mod, input);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;

        Assert.False(Db.UpdateActiveSkill(mod, input));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);
        Assert.Throws<PatchDbException>(() => Db.CreateActiveSkill(mod, input));

        _env.Tick(60);
        Assert.True(Db.UpdateActiveSkill(mod, input with { Turn = 3, BgmId = 70 }));
        var set = Db.GetActiveSkill(mod)!.Set;
        Assert.Equal((3L, 70L, "x\r\ny", "2026-11-30 17:10:00"), (set.Turn, set.BgmId!.Value, set.EffectDescription, set.UpdatedAt));
        Assert.Equal(1L, set.ExecLimit);
        Assert.Null(set.UltimateSpecialId);

        var effect = Db.AddActiveEffect(mod, new ActiveSkillInput { TargetType = 2, CalcOption = 2, EfficacyType = 1, EffVal1 = 33, EfficacyValues = "{}" });
        Assert.True(Db.IsActiveEffectUnchanged(effect.Id, new ActiveSkillInput { TargetType = 2, CalcOption = 2, EfficacyType = 1, EffVal1 = 33, EfficacyValues = " {} " }));
        Assert.Null(effect.SubTargetTypeSetId);
        Assert.Throws<PatchDbException>(() => Db.UpdateActiveEffect(effect.Id, new ActiveSkillInput { EfficacyValues = "{oops" }));
        Assert.Equal(44, Db.UpdateActiveEffect(effect.Id, new ActiveSkillInput { TargetType = 2, CalcOption = 2, EfficacyType = 1, EffectSeId = 44 }).EffectSeId);
        Db.DeleteActiveEffect(effect.Id);
        Assert.Empty(Db.GetActiveSkill(mod)!.Effects);
        Assert.Throws<PatchDbException>(() => Db.DeleteActiveEffect(154976));      // not an app mod's effect
    }

    [Fact]
    public void Needs_the_cards_and_a_name()
    {
        var mod = Db.SuggestFreeModId(123456);
        Db.CreateMod(mod, "No cards", "No cards", "");
        Assert.Contains("Create the cards first", Assert.Throws<PatchDbException>(() => Db.CreateActiveSkill(mod, new ActiveSkillSetInput { Name = "A" })).Message);
        Db.CreateCards(mod, CardRarity.Tur, 10, 1, "x", "x");
        Assert.Throws<PatchDbException>(() => Db.CreateActiveSkill(mod, new ActiveSkillSetInput { Name = " " }));
        Assert.Throws<PatchDbException>(() => Db.AddActiveEffect(mod, new ActiveSkillInput()));
        Assert.Null(Db.GetActiveSkill(mod));
    }

    [Fact]
    public void Removing_leaves_nothing_behind_and_asks_about_the_own_ultimate_special()
    {
        var mod = NewModWithCards();
        Rebuild154976(mod);
        Db.AddActiveEffect(mod, new ActiveSkillInput { TargetType = 1, CalcOption = 2, EfficacyType = 1, EffVal1 = 10 });
        Assert.False(Db.CanDeleteOwnUltimateSpecial(mod));                     // uses 449966, not its own

        Db.DeleteActiveSkill(mod, alsoUltimateSpecial: true);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM active_skill_sets WHERE id = {mod}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM active_skills WHERE active_skill_set_id = {mod}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_active_skills WHERE active_skill_set_id = {mod} OR card_id IN ({mod * 10}, {mod * 10 + 1})"));
        Assert.Empty(Db.GetModConditions(mod));                                // its "turn" condition was only used there
        Assert.NotNull(Db.GetUltimateSpecial(449966));                         // not the mod's: never deleted
        Assert.NotNull(Db.GetActiveSkill(154976));

        // the mod's own ultimate special: kept unless asked, deleted when asked and unused elsewhere
        Db.CreateUltimateSpecial(mod, "Mine", "Big damage", 650);
        Assert.Equal(("Mine", 650L, 0L), (Db.GetUltimateSpecial(mod)!.Name, Db.GetUltimateSpecial(mod)!.IncreaseRate, Db.GetUltimateSpecial(mod)!.AimTarget));
        Assert.Throws<PatchDbException>(() => Db.CreateUltimateSpecial(mod, "Again", "", 1));
        Assert.Throws<PatchDbException>(() => Db.CreateUltimateSpecial(mod + 1, "Not a mod", "", 1));
        var input = new ActiveSkillSetInput { Name = "A", UltimateSpecialId = mod };
        Db.CreateActiveSkill(mod, input);
        Db.DeleteActiveSkill(mod);
        Assert.NotNull(Db.GetUltimateSpecial(mod));
        Db.CreateActiveSkill(mod, input);
        Assert.True(Db.CanDeleteOwnUltimateSpecial(mod));
        Db.DeleteActiveSkill(mod, alsoUltimateSpecial: true);
        Assert.Null(Db.GetUltimateSpecial(mod));
    }

    [Fact]
    public void Own_ultimate_special_used_by_another_active_skill_is_not_deleted()
    {
        var mod = NewModWithCards();
        Db.CreateUltimateSpecial(mod, "Shared", "x", 700);
        Db.CreateActiveSkill(mod, new ActiveSkillSetInput { Name = "A", UltimateSpecialId = mod });
        using (var conn = _env.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"UPDATE active_skill_sets SET ultimate_special_id = {mod} WHERE id = 154976";
            cmd.ExecuteNonQuery();
        }
        Assert.False(Db.CanDeleteOwnUltimateSpecial(mod));
        Db.DeleteActiveSkill(mod, alsoUltimateSpecial: true);
        Assert.NotNull(Db.GetUltimateSpecial(mod));
    }

    [Fact]
    public void The_actives_condition_survives_passive_leader_and_sa_saves()
    {
        var mod = NewModWithCards();
        Rebuild154976(mod);
        var condition = Assert.Single(Db.GetModConditions(mod)).Id;

        var passive = Db.AddPassive(mod, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 10 });
        Db.UpdatePassive(passive.Id, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 20 });
        Db.DeletePassive(passive.Id);
        Db.CreateLeaderSkillSet(mod, "L", "");
        Db.DeleteLeaderSkill(Db.AddLeaderSkill(mod, new LeaderSkillInput { TargetType = 2, EfficacyType = 5, EfficacyValues = "[3,0,0]" }).Id);
        var sa = Db.AddSuperAttack(mod, new SpecialSetInput { Name = "SA", IncreaseRate = 200, LvBonus = 5 }, new CardSpecialInput { BaseViewId = 1, AwakenedViewId = 2 });
        Db.DeleteSpecial(Db.AddSpecial(sa, new SpecialInput { EfficacyType = 1, TargetType = 1, CalcOption = 2, Turn = 1 }).Id);
        Db.DeleteSuperAttack(sa);

        Assert.True(Db.HasOwnCondition(condition));

        // dropping it from the active skill cleans it up
        var set = Db.GetActiveSkill(mod)!.Set;
        Db.UpdateActiveSkill(mod, new ActiveSkillSetInput
        {
            Name = set.Name, EffectDescription = set.EffectDescription, ConditionDescription = set.ConditionDescription, Turn = 99,
            UltimateSpecialId = 449966, SpecialViewId = 7725, BgmId = 473,
        });
        Assert.False(Db.HasOwnCondition(condition));
        Assert.Null(Db.GetActiveSkill(mod)!.Set.CausalityConditions);
    }

    [Fact]
    public void A_missing_card_row_is_added_back_on_save()
    {
        var mod = NewModWithCards();
        var input = new ActiveSkillSetInput { Name = "A" };
        Db.CreateActiveSkill(mod, input);
        using (var conn = _env.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"DELETE FROM card_active_skills WHERE active_skill_set_id = {mod}";
            cmd.ExecuteNonQuery();
        }
        Assert.Null(Db.GetActiveSkill(mod)!.CardRow);
        Assert.True(Db.UpdateActiveSkill(mod, input));
        Assert.Equal(mod * 10 + 1, Db.GetActiveSkill(mod)!.CardRow!.CardId);
    }

    [Fact]
    public void Ultimate_specials_of_both_dbs_are_offered_with_their_multiplier()
    {
        var list = new UltimateSpecialPickList(game.Game.UltimateSpecials, () => Db.GetUltimateSpecials());
        Assert.Equal("449966 – For MY blue fusions (×700)", list.FindItem(449966)!.Display);
        Assert.Equal("For Goku (Youth) (×650)", list.FindItem(3)!.Name);
        Assert.Contains(list.SearchItems("blue fusions"), i => i.Id == 449966);
        Assert.Contains(list.SearchItems(""), i => i.Id == 2);
    }
}

/// <summary>New active skill IDs that exist in the game DB are refused (a stand-in game DB with planted rows).</summary>
[Collection(GameDbCollection.Name)]
public sealed class ActiveSkillClashTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private const long SetClash = 345678, CardRowClash = 345679, EffectClash = 345680;
    private readonly PatchDbEnv _env;

    public ActiveSkillClashTests(GameDbFixture game)
    {
        var path = _tmp.Combine("mini_game.db");
        using (var real = new SqliteConnection($"Data Source={game.GamePath};Mode=ReadOnly"))
        using (var mini = new SqliteConnection($"Data Source={path}"))
        {
            real.Open();
            mini.Open();
            foreach (var table in new[] { "passive_skills", "passive_skill_set_relations", "passive_skill_sets", "skill_causalities",
                         "active_skill_sets", "active_skills", "card_active_skills", "ultimate_specials" })
            {
                using var read = real.CreateCommand();
                read.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $n";
                read.Parameters.AddWithValue("$n", table);
                using var create = mini.CreateCommand();
                create.CommandText = (string)read.ExecuteScalar()!;
                create.ExecuteNonQuery();
            }
            using var plant = mini.CreateCommand();
            plant.CommandText = $"""
                INSERT INTO active_skill_sets (id, name, effect_description, condition_description, costume_special_view_id, created_at, updated_at) VALUES ({SetClash}, 'x', 'x', 'x', 0, 'x', 'x');
                INSERT INTO card_active_skills (id, card_id, active_skill_set_id, created_at, updated_at) VALUES ({CardRowClash}, 1, 1, 'x', 'x');
                INSERT INTO active_skills (id, active_skill_set_id, created_at, updated_at) VALUES (1{EffectClash}, 1, 'x', 'x');
                INSERT INTO ultimate_specials (id, name, description, increase_rate, created_at, updated_at) VALUES ({EffectClash}, 'x', 'x', 1, 'x', 'x');
                """;
            plant.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        _env = new PatchDbEnv(new GameReference(path, game.Codes));
        foreach (var m in new[] { SetClash, CardRowClash, EffectClash })
        {
            _env.Mods.Add(new ModInfo(m, $"Older mod {m}", "2026-11-30 17:09:00"));
            _env.Db.CreateCards(m, CardRarity.Tur, 13, 1, "x", "x");
        }
    }

    public void Dispose()
    {
        _env.Dispose();
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private (long, long, long, long) Counts() => (_env.Count("SELECT count(*) FROM active_skill_sets"), _env.Count("SELECT count(*) FROM active_skills"),
        _env.Count("SELECT count(*) FROM card_active_skills"), _env.Count("SELECT count(*) FROM ultimate_specials"));

    [Fact]
    public void Clashing_set_card_row_effect_and_ultimate_ids_are_refused_and_nothing_is_written()
    {
        var db = _env.Db;
        var input = new ActiveSkillSetInput { Name = "A" };
        var before = Counts();
        Assert.Contains("game DB", Assert.Throws<PatchDbException>(() => db.CreateActiveSkill(SetClash, input)).Message);
        Assert.Contains("game DB", Assert.Throws<PatchDbException>(() => db.CreateActiveSkill(CardRowClash, input)).Message);
        Assert.Equal(before, Counts());

        db.CreateActiveSkill(EffectClash, input);
        db.AddActiveEffect(EffectClash, new ActiveSkillInput { TargetType = 1, CalcOption = 2, EfficacyType = 1 });       // 345680: free
        before = Counts();
        Assert.Contains($"1{EffectClash}", Assert.Throws<PatchDbException>(() => db.AddActiveEffect(EffectClash, new ActiveSkillInput())).Message);
        Assert.Contains("game DB", Assert.Throws<PatchDbException>(() => db.CreateUltimateSpecial(EffectClash, "U", "", 500)).Message);
        Assert.Equal(before, Counts());
    }
}

/// <summary>The Active Skill tab (view model).</summary>
[Collection(GameDbCollection.Name)]
public sealed class ActiveSkillTabTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public ActiveSkillTabTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private ModEditorViewModel NewModEditor(bool cards = true, Action? back = null)
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Active Tab Test";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(_services, _dialogs, opened!.Value, back ?? (() => { }));
        if (cards) CreateCards(editor);
        return editor;
    }

    private static void CreateCards(ModEditorViewModel editor)
    {
        editor.Card.NewElementId = 13;
        editor.Card.NewCharacterId = 823;
        editor.Card.NewName = "Goku (Ultra Instinct)";
        editor.Card.CreateCardsCommand.Execute(null);
        Assert.True(editor.Card.HasCards);
    }

    [Fact]
    public void Tab_order_and_needs_the_cards()
    {
        Assert.Equal((3, 4, 5), (ModEditorViewModel.SuperAttacksTab, ModEditorViewModel.ActiveTab, ModEditorViewModel.PassiveTab));
        var editor = NewModEditor(cards: false);
        var a = editor.Active;
        Assert.True(a.HasNoCards);
        Assert.False(a.CanCreate);
        a.GoToCardTabCommand.Execute(null);
        Assert.Equal(ModEditorViewModel.CardTab, editor.SelectedTab);
        CreateCards(editor);
        Assert.True(a.HasCards);
        Assert.True(a.CanCreate);
        Assert.False(a.ShowForm);
    }

    [Fact]
    public void Create_the_active_skill_and_an_effect()
    {
        var editor = NewModEditor();
        var a = editor.Active;
        a.CreateCommand.Execute(null);
        Assert.True(a.IsDraft);
        Assert.True(a.ShowForm);
        Assert.Equal(("1", "1", "0"), (a.TurnText, a.ExecLimitText, a.CostumeViewText));
        Assert.True(a.HasUnsavedChanges);
        a.SaveSetCommand.Execute(null);
        Assert.True(a.MessageIsError);                                    // needs a name
        Assert.False(_services.Db!.HasActiveSkill(editor.ModId));

        a.Name = "Strike of Fury";
        a.EffectDescription = "Causes catastrophic damage to the enemy;\nATK & DEF + 20% in battle";
        a.TurnText = "99";
        a.UltimateSpecialId = 449966;
        a.SpecialViewId = 7725;
        a.BgmText = "473";
        a.SaveSetCommand.Execute(null);
        Assert.False(a.MessageIsError, a.Message);
        Assert.True(a.HasActive);
        Assert.False(a.HasUnsavedChanges);
        var stored = _services.Db.GetActiveSkill(editor.ModId)!;
        Assert.Equal((99L, 449966L, 7725L, 473L), (stored.Set.Turn, stored.Set.UltimateSpecialId!.Value, stored.Set.SpecialViewId!.Value, stored.Set.BgmId!.Value));
        Assert.Equal("Causes catastrophic damage to the enemy;\r\nATK & DEF + 20% in battle", stored.Set.EffectDescription);
        Assert.Equal(editor.ModId * 10 + 1, stored.CardRow!.CardId);
        Assert.Contains("awakened card", a.CardRowNote);

        a.EfficacyId = 3;
        a.TargetId = 1;
        a.EffVal1Text = "20";
        a.EffVal2Text = "20";
        a.ThumbText = "5015";
        Assert.Equal(0, a.SubTargetId);                                   // "0 – no sub-target" by default
        a.AddEffectCommand.Execute(null);
        Assert.False(a.MessageIsError, a.Message);
        var effect = Assert.Single(a.Effects);
        Assert.Equal((editor.ModId, 0L, 5015L), (effect.Id, effect.Row.SubTargetTypeSetId!.Value, effect.Row.ThumbEffectId!.Value));
        Assert.Null(effect.Row.EffectSeId);

        // edit it; Ctrl+S saves
        a.SelectedEffect = effect;
        a.EffVal1Text = "25";
        Assert.True(a.HasUnsavedChanges);
        a.SaveAll();
        Assert.Equal(25, _services.Db.GetActiveEffect(effect.Id)!.EffVal1);
        Assert.False(a.HasUnsavedChanges);
    }

    [Fact]
    public void Own_ultimate_special_and_remove_asks_twice()
    {
        var editor = NewModEditor();
        var a = editor.Active;
        a.CreateCommand.Execute(null);
        a.Name = "A";
        a.SaveSetCommand.Execute(null);

        a.UltimateName = "My attack";
        a.UltimateDescription = "Huge damage";
        a.UltimateRateText = "650";
        a.SaveUltimateCommand.Execute(null);
        Assert.False(a.MessageIsError, a.Message);
        Assert.True(a.HasOwnUltimate);
        Assert.Equal(editor.ModId, a.UltimateSpecialId);
        Assert.Equal($"{editor.ModId} – My attack (×650)", a.Ultimates.FindItem(editor.ModId)!.Display);
        a.SaveSetCommand.Execute(null);
        Assert.Equal(editor.ModId, _services.Db!.GetActiveSkill(editor.ModId)!.Set.UltimateSpecialId);

        _dialogs.ConfirmAnswer = false;
        a.RemoveCommand.Execute(null);
        Assert.True(_services.Db.HasActiveSkill(editor.ModId));

        _dialogs.ConfirmAnswer = true;
        var asked = _dialogs.Confirms.Count;
        a.RemoveCommand.Execute(null);
        Assert.Equal(asked + 2, _dialogs.Confirms.Count);
        Assert.Contains("ultimate special", _dialogs.Confirms[^1]);
        Assert.False(_services.Db.HasActiveSkill(editor.ModId));
        Assert.Null(_services.Db.GetUltimateSpecial(editor.ModId));
        Assert.True(a.CanCreate);
    }

    [Fact]
    public void Unsaved_changes_ask_before_leaving()
    {
        var left = false;
        var editor = NewModEditor(back: () => left = true);
        editor.Active.CreateCommand.Execute(null);
        editor.Active.Name = "Draft";
        _dialogs.ConfirmAnswer = false;
        editor.BackCommand.Execute(null);
        Assert.False(left);
        Assert.Contains("Active Skill tab", _dialogs.Confirms[^1]);
        editor.Active.SaveAll();
        Assert.False(editor.Active.HasUnsavedChanges);
        editor.BackCommand.Execute(null);
        Assert.True(left);
    }
}
