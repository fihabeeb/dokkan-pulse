using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>V2.4: leader_skill_sets + leader_skills, on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class LeaderSkillDbTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;
    private const string Now = "2026-11-30 17:09:00";

    public void Dispose() => _env.Dispose();

    private long NewMod()
    {
        var id = Db.SuggestFreeModId(123456);
        Db.CreateMod(id, $"Leader test {id}", $"Leader test {id}", "");
        return id;
    }

    private static long Id(int index, long modId) => index == 0 ? modId : long.Parse($"{index}{modId}");

    /// <summary>"Super Heroes" Category Ki +3, HP +250% and ATK & DEF +220%, as in mod 154976.</summary>
    private static readonly LeaderSkillInput HpAtkDef = new()
    {
        ExecTimingType = 1, TargetType = 2, SubTargetTypeSetId = 329, EfficacyType = 104,
        EfficacyValues = LeaderValues.Format(250, 220, 220), CalcOption = 2,
    };

    private static readonly LeaderSkillInput Ki = HpAtkDef with { EfficacyType = 5, EfficacyValues = LeaderValues.Format(3, 0, 0), CalcOption = 0 };

    [Fact]
    public void Super_heroes_leader_skill_matches_mod_154976_column_for_column()
    {
        var mod = NewMod();
        var reference = Db.GetLeaderSkillSet(154976)!;
        Db.CreateLeaderSkillSet(mod, reference.Name, reference.Description);
        var row0 = Db.AddLeaderSkill(mod, HpAtkDef);
        var row1 = Db.AddLeaderSkill(mod, Ki);

        var set = Db.GetLeaderSkillSet(mod)!;
        Assert.Equal((reference.Name, reference.Description), (set.Name, set.Description));
        Assert.Equal((Now, Now), (set.CreatedAt, set.UpdatedAt));

        Assert.Equal(mod, row0.Id);
        Assert.Equal(Id(1, mod), row1.Id);
        var mine = Db.GetLeaderSkills(mod);
        var theirs = Db.GetLeaderSkills(154976);
        Assert.Equal(2, mine.Count);
        Assert.Equal(2, theirs.Count);
        for (var i = 0; i < 2; i++)
        {
            var (a, b) = (mine[i], theirs[i]);
            Assert.Equal(mod, a.LeaderSkillSetId);
            Assert.Equal(b.ExecTimingType, a.ExecTimingType);
            Assert.Equal(b.TargetType, a.TargetType);
            Assert.Equal(b.SubTargetTypeSetId, a.SubTargetTypeSetId);
            Assert.Equal(b.CausalityConditions, a.CausalityConditions);         // NULL
            Assert.Equal(b.EfficacyType, a.EfficacyType);
            Assert.True(LeaderValues.SameJson(b.EfficacyValues, a.EfficacyValues), $"{a.EfficacyValues} vs {b.EfficacyValues}");
            Assert.Equal(b.CalcOption, a.CalcOption);
            Assert.Equal((Now, Now), (a.CreatedAt, a.UpdatedAt));
        }
        // written like the game DB: no spaces
        Assert.Equal("[250,220,220]", mine[0].EfficacyValues);
        Assert.Equal("[3,0,0]", mine[1].EfficacyValues);
        Assert.Null(mine[0].CausalityConditions);
        Assert.True(Db.HasLeaderSkillSet(mod));
    }

    [Fact]
    public void Sub_target_set_329_is_the_super_heroes_category()
    {
        Assert.Equal("\"Super Heroes\" category", game.Game.SubTargetSets.Find(329)!.Name);
        Assert.Contains(game.Game.SubTargetSets.Search("Super Heroes"), i => i.Id == 329);
        var list = new SubTargetPickList(game.Game.SubTargetSets);
        Assert.Equal("no sub-target", list.Describe(0));
        Assert.Contains("not in the game DB", list.Describe(987654321));
    }

    [Fact]
    public void Description_is_kept_exactly_as_typed_and_unchanged_set_writes_nothing()
    {
        var mod = NewMod();
        Db.CreateLeaderSkillSet(mod, "  Name  ", "Line 1\nLine 2");
        Assert.Equal("Name", Db.GetLeaderSkillSet(mod)!.Name);
        Assert.Equal("Line 1\r\nLine 2", Db.GetLeaderSkillSet(mod)!.Description);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;
        Assert.False(Db.UpdateLeaderSkillSet(mod, "Name", "Line 1\nLine 2"));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);
        Assert.True(Db.UpdateLeaderSkillSet(mod, "Name 2", "Line 1\nLine 2"));
        Assert.Throws<PatchDbException>(() => Db.CreateLeaderSkillSet(mod, "Again", ""));
    }

    [Fact]
    public void Unchanged_row_writes_nothing_and_spacing_of_values_does_not_count()
    {
        var mod = NewMod();
        Db.CreateLeaderSkillSet(mod, "L", "");
        var row = Db.AddLeaderSkill(mod, HpAtkDef);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;

        Db.UpdateLeaderSkill(row.Id, HpAtkDef with { EfficacyValues = "[250, 220, 220]" });
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);

        _env.Tick(60);
        var changed = Db.UpdateLeaderSkill(row.Id, HpAtkDef with { EfficacyValues = LeaderValues.Format(200, 180, 180) });
        Assert.Equal("[200,180,180]", changed.EfficacyValues);
        Assert.Equal("2026-11-30 17:10:00", changed.UpdatedAt);
        Assert.Equal(Now, changed.CreatedAt);
        Assert.Throws<PatchDbException>(() => Db.UpdateLeaderSkill(row.Id, HpAtkDef with { EfficacyValues = "[1,2" }));
    }

    [Fact]
    public void Conditions_on_a_leader_row_are_created_kept_by_passive_saves_and_cleaned_up_on_delete()
    {
        var mod = NewMod();
        Db.CreateLeaderSkillSet(mod, "L", "");
        var conditionId = Db.NextConditionIds(mod, 1)[0];

        // new1 & 2122 (built-in)
        var tree = ConditionExpression.ParseEditable("new1&2122");
        var row = Db.AddLeaderSkill(mod, HpAtkDef with { Conditions = tree }, [new CausalityInput(1, 50)]);
        // same column format as passives
        Assert.Equal(ConditionExpression.ToColumnValue(tree!.MapIds(id => id < 0 ? conditionId : id)), row.CausalityConditions);
        Assert.Contains($"\"source\": \"{conditionId}&2122\"", row.CausalityConditions);
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM skill_causalities WHERE id = {conditionId} AND causality_type = 1 AND cau_val1 = 50"));

        // Saving a passive of the mod (which cleans up unused conditions) must keep the leader row's condition.
        var passive = Db.AddPassive(mod, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 10 });
        Db.UpdatePassive(passive.Id, new PassiveInput { ExecTimingType = 1, EfficacyType = 1, TargetType = 1, Turn = 1, EffValue1 = 20 });
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM skill_causalities WHERE id = {conditionId}"));

        // Removing the condition from the leader row cleans it up.
        Db.UpdateLeaderSkill(row.Id, HpAtkDef with { Conditions = ConditionExpression.ParseEditable("2122") });
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM skill_causalities WHERE id = {conditionId}"));

        // And deleting a row with a condition removes it too.
        var row2 = Db.AddLeaderSkill(mod, Ki with { Conditions = ConditionExpression.ParseEditable("new1") }, [new CausalityInput(2, 3)]);
        var id2 = ConditionExpression.FromColumnValue(row2.CausalityConditions)!.Ids().Single();
        Db.DeleteLeaderSkill(row2.Id);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM skill_causalities WHERE id = {id2}"));
        Assert.Null(Db.GetLeaderSkill(row2.Id));
        Assert.NotNull(Db.GetLeaderSkill(row.Id));
    }

    [Fact]
    public void Remove_leader_skill_deletes_the_set_and_its_rows_only()
    {
        var mod = NewMod();
        Db.CreateLeaderSkillSet(mod, "L", "");
        Db.AddLeaderSkill(mod, HpAtkDef);
        Db.AddLeaderSkill(mod, Ki with { Conditions = ConditionExpression.ParseEditable("new1") }, [new CausalityInput(1, 30)]);
        var others = _env.Count($"SELECT count(*) FROM leader_skills WHERE leader_skill_set_id <> {mod}");
        var otherSets = _env.Count($"SELECT count(*) FROM leader_skill_sets WHERE id <> {mod}");
        var ownConditions = _env.Count("SELECT count(*) FROM skill_causalities");

        Db.DeleteLeaderSkillSet(mod);

        Assert.Null(Db.GetLeaderSkillSet(mod));
        Assert.Empty(Db.GetLeaderSkills(mod));
        Assert.Equal(others, _env.Count($"SELECT count(*) FROM leader_skills WHERE leader_skill_set_id <> {mod}"));
        Assert.Equal(otherSets, _env.Count($"SELECT count(*) FROM leader_skill_sets WHERE id <> {mod}"));
        Assert.Equal(ownConditions - 1, _env.Count("SELECT count(*) FROM skill_causalities"));
        Assert.NotNull(Db.GetSet(mod));                                // the passive set is untouched
    }

    [Fact]
    public void A_row_id_that_exists_in_the_game_db_is_refused()
    {
        // 189700's rows 0…9 are free, but row 10 (10189700) is an official leader_skills row.
        // (189700 can't be made as a new mod; an older mod could have it.)
        _env.Mods.Add(new ModInfo(189700, "Old mod", Now));
        Assert.Contains(10189700L, game.Game.IdsIn("leader_skills"));
        Db.CreateLeaderSkillSet(189700, "L", "");
        for (var i = 0; i < 10; i++) Db.AddLeaderSkill(189700, Ki);
        var rows = _env.Count("SELECT count(*) FROM leader_skills");

        var ex = Assert.Throws<PatchDbException>(() => Db.AddLeaderSkill(189700, Ki));
        Assert.Contains("10189700", ex.Message);
        Assert.Contains("game DB", ex.Message);
        Assert.Equal(rows, _env.Count("SELECT count(*) FROM leader_skills"));
    }

    [Fact]
    public void A_set_id_that_exists_in_the_game_db_is_refused()
    {
        _env.Mods.Add(new ModInfo(100001, "Old mod", Now));
        Assert.Contains(100001L, game.Game.IdsIn("leader_skill_sets"));
        var ex = Assert.Throws<PatchDbException>(() => Db.CreateLeaderSkillSet(100001, "L", ""));
        Assert.Contains("game DB", ex.Message);
        Assert.Null(Db.GetLeaderSkillSet(100001));
    }

    [Fact]
    public void Rows_need_the_set_and_belong_to_an_app_mod()
    {
        var mod = NewMod();
        Assert.Contains("Create the leader skill first", Assert.Throws<PatchDbException>(() => Db.AddLeaderSkill(mod, Ki)).Message);
        Assert.Throws<PatchDbException>(() => Db.DeleteLeaderSkill(154976));          // not an app mod
    }

    [Fact]
    public void Leader_values_format_and_labels()
    {
        Assert.Equal("[250,220,220]", LeaderValues.Format(250, 220, 220));
        Assert.Equal([250L, 220, 220], LeaderValues.TryParse("[250, 220, 220]"));
        Assert.Null(LeaderValues.TryParse("[1,2]"));
        Assert.Null(LeaderValues.TryParse("{}"));
        Assert.Equal(["HP %", "ATK %", "DEF %"], LeaderValues.Labels(104));
        Assert.Equal("Ki", LeaderValues.Labels(5)![0]);
        Assert.Null(LeaderValues.Labels(0));
    }
}

/// <summary>The Leader Skill tab (view model).</summary>
[Collection(GameDbCollection.Name)]
public sealed class LeaderSkillTabTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public LeaderSkillTabTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private ModEditorViewModel NewModEditor(Action? back = null)
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Leader Tab Test";
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, back ?? (() => { }));
    }

    private static LeaderSkillEditorViewModel Created(ModEditorViewModel editor)
    {
        var leader = editor.Leader;
        leader.SetName = "Silver Radiance of Might";
        leader.SetDescription = "\"Super Heroes\" Category Ki + 3, HP + 250% and ATK & DEF +220%";
        leader.CreateSetCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        return leader;
    }

    private static void Fill(LeaderSkillEditorViewModel leader, long efficacy, long a, long b, long c, long calc)
    {
        leader.ExecTimingId = 1;
        leader.TargetId = 2;
        leader.SubTargetId = 329;
        leader.EfficacyId = efficacy;
        leader.Value1Text = a.ToString();
        leader.Value2Text = b.ToString();
        leader.Value3Text = c.ToString();
        leader.CalcOptionId = calc;
    }

    [Fact]
    public void Tabs_and_creating_the_set_removes_the_card_note()
    {
        var editor = NewModEditor();
        Assert.Equal((0, 1, 2), (ModEditorViewModel.CardTab, ModEditorViewModel.CategoriesTab, ModEditorViewModel.LeaderTab));   // Super Attacks and Passive follow
        Assert.Equal(ModEditorViewModel.PassiveTab, editor.SelectedTab);
        Assert.True(editor.Leader.HasNoSet);
        Assert.False(editor.Leader.AddNewCommand.CanExecute(null));
        Assert.Contains("Leader skill not made yet", editor.Card.LeaderSkillNote);

        var leader = Created(editor);
        Assert.True(leader.HasSet);
        Assert.Equal("", editor.Card.LeaderSkillNote);
        Assert.False(leader.HasUnsavedChanges);

        _dialogs.ConfirmAnswer = true;
        leader.RemoveLeaderSkillCommand.Execute(null);
        Assert.True(leader.HasNoSet);
        Assert.Contains("Leader skill not made yet", editor.Card.LeaderSkillNote);
    }

    [Fact]
    public void Building_the_super_heroes_leader_skill_in_the_tab()
    {
        var editor = NewModEditor();
        var leader = Created(editor);

        Fill(leader, 104, 250, 220, 220, 2);
        Assert.Equal(("HP %", "ATK %", "DEF %"), (leader.Value1Label, leader.Value2Label, leader.Value3Label));
        Assert.Equal("\"Super Heroes\" category", leader.SubTargetText);
        leader.AddNewCommand.Execute(null);
        Assert.Equal($"Added leader row {editor.ModId}.", leader.Message);

        Fill(leader, 5, 3, 0, 0, 0);
        Assert.Equal("Ki", leader.Value1Label);
        leader.AddNewCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);

        var rows = _services.Db!.GetLeaderSkills(editor.ModId);
        Assert.Equal(["[250,220,220]", "[3,0,0]"], rows.Select(r => r.EfficacyValues));
        Assert.Equal([104L, 5], rows.Select(r => r.EfficacyType));
        Assert.Equal([2L, 0], rows.Select(r => r.CalcOption));
        Assert.All(rows, r => Assert.Equal((1L, 2L, 329L), (r.ExecTimingType, r.TargetType, r.SubTargetTypeSetId)));
        Assert.Equal(2, leader.Rows.Count);
        Assert.Equal("329 – \"Super Heroes\" category", leader.Rows[0].SubTarget);
    }

    [Fact]
    public void Efficacy_list_shows_uses_and_an_example_and_allows_unused_codes()
    {
        var leader = Created(NewModEditor());
        var item = leader.Efficacies.Find(104)!;
        Assert.Contains("HP % / ATK % / DEF %", item.Name);
        Assert.Contains("used", item.Name);
        Assert.Contains("[", item.Summary);

        leader.FocusField(LeaderSkillEditorViewModel.FieldEfficacy);
        leader.EfficacyId = 104;
        Assert.Contains(leader.DetailsSections, s => s.Heading == "Official example");

        leader.EfficacyId = 99999;
        Assert.Null(leader.Efficacies.Find(99999));
        Assert.Equal("(not used by any leader skill yet)", ((IPickList)leader.Efficacies).MissingText);
        Assert.Contains(leader.DetailsSections, s => s.Heading.Contains("Not used by any leader skill yet"));
        Assert.Equal("Value 1", leader.Value1Label);
    }

    [Fact]
    public void Editing_a_row_raw_json_and_unchanged_save()
    {
        var editor = NewModEditor();
        var leader = Created(editor);
        Fill(leader, 104, 250, 220, 220, 2);
        leader.AddNewCommand.Execute(null);

        leader.SelectedRow = leader.Rows[0];
        Assert.Equal(editor.ModId, leader.EditingId);
        Assert.Equal("250", leader.Value1Text);
        leader.SaveChangesCommand.Execute(null);
        Assert.Equal($"No changes to save in leader row {editor.ModId}.", leader.Message);

        leader.RawValues = true;
        Assert.Equal("[250,220,220]", leader.RawValuesText);
        leader.RawValuesText = "[260,230,230]";
        leader.RawValues = false;
        Assert.Equal("260", leader.Value1Text);
        leader.SaveChangesCommand.Execute(null);
        Assert.Equal("[260,230,230]", _services.Db!.GetLeaderSkill(editor.ModId)!.EfficacyValues);

        leader.RawValues = true;
        leader.RawValuesText = "{\"x\":1}";
        leader.SaveChangesCommand.Execute(null);
        Assert.Equal("{\"x\":1}", _services.Db.GetLeaderSkill(editor.ModId)!.EfficacyValues);
        leader.RawValues = false;                                   // can't become 3 numbers: stays raw
        Assert.True(leader.RawValues);
        Assert.True(leader.MessageIsError);
    }

    [Fact]
    public void Conditions_from_the_builder_text_and_delete_row_asks()
    {
        var editor = NewModEditor();
        var leader = Created(editor);
        Fill(leader, 5, 3, 0, 0, 0);
        leader.SetConditions("new1", [new CausalityInput(1, 50)]);
        var predicted = _services.Db!.NextConditionIds(editor.ModId, 1)[0];
        Assert.Contains(predicted.ToString(), leader.ConditionsPreview);
        leader.AddNewCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        Assert.Contains(predicted.ToString(), _services.Db.GetLeaderSkill(editor.ModId)!.CausalityConditions);
        Assert.Equal("", leader.ConditionsText);                     // 2.0.2: Add resets the form to the defaults

        leader.SelectedRow = leader.Rows[0];
        Assert.Equal(predicted.ToString(), leader.ConditionsText);   // the saved row shows its real condition ID
        _dialogs.ConfirmAnswer = false;
        leader.DeleteCommand.Execute(null);
        Assert.Single(leader.Rows);
        _dialogs.ConfirmAnswer = true;
        leader.DeleteCommand.Execute(null);
        Assert.Empty(leader.Rows);
        Assert.False(_services.Db.HasOwnCondition(predicted));      // its condition was cleaned up
    }

    [Fact]
    public void Leaving_with_unsaved_leader_changes_asks()
    {
        var left = false;
        var editor = NewModEditor(() => left = true);
        var leader = Created(editor);
        leader.SetName = "Changed";
        Assert.True(leader.HasUnsavedChanges);

        _dialogs.ConfirmAnswer = false;
        editor.BackCommand.Execute(null);
        Assert.False(left);
        Assert.Contains("Leader Skill tab", _dialogs.Confirms[^1]);

        leader.SaveAll();                                           // Ctrl+S
        Assert.False(leader.HasUnsavedChanges);
        Assert.Equal("Changed", _services.Db!.GetLeaderSkillSet(editor.ModId)!.Name);
        editor.BackCommand.Execute(null);
        Assert.True(left);
    }
}
