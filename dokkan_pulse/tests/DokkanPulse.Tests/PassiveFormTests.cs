using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using DokkanPulse.Core.Templates;

namespace DokkanPulse.Tests;

/// <summary>
/// 2.0.1 Passive tab fixes, in a sandbox on a COPY of the patches DB: the form's defaults, Clear and Add
/// going back to them, a new effect resetting the values, passive_skill_effect_id 0 = NULL, and the
/// one-time fix of the app's own rows.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class PassiveFormTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly GameDbFixture _game;
    private readonly string _patchCopy;
    private AppServices _services;

    public PassiveFormTests(GameDbFixture game)
    {
        _game = game;
        _patchCopy = TestFiles.CopyOfPatchDb(_tmp);
        _services = Start();
    }

    public void Dispose() => _tmp.Dispose();

    /// <summary>A fresh start of the app on the same copy and sandbox (like closing and reopening it).</summary>
    private AppServices Start() =>
        new(new StartupOptions(PatchDb: _patchCopy, Sandbox: _tmp.Combine("sandbox")), preloadedGame: _game.Game);

    private PatchDb Db => _services.Db!;

    private ModEditorViewModel NewModEditor(string passiveName = "Form Test")
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = passiveName;
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    private static void AssertDefaults(ModEditorViewModel vm)
    {
        Assert.Null(vm.EditingId);
        Assert.Equal((1L, 1L, 2L), (vm.ExecTimingId!.Value, vm.TargetId!.Value, vm.CalcOptionId!.Value));
        Assert.Null(vm.EfficacyId);
        Assert.Equal((0L, "", "1", false, "100"), (vm.SubTargetId!.Value, vm.EffectIdText, vm.TurnText, vm.IsOnce, vm.ProbabilityText));
        Assert.Equal(("0", "0", "0", "{}"), (vm.EffValue1Text, vm.EffValue2Text, vm.EffValue3Text, vm.EfficacyValuesText));
        Assert.Equal("", vm.ConditionsText);
        Assert.Empty(vm.NewConditions);
    }

    /// <summary>A guard row with everything changed from the defaults.</summary>
    private static void FillAll(ModEditorViewModel vm)
    {
        vm.ExecTimingId = 17;
        vm.EfficacyId = 78;
        vm.TargetId = 2;
        vm.CalcOptionId = 0;
        vm.SubTargetId = 329;
        vm.EffectIdText = "5";
        vm.TurnText = "99";
        vm.IsOnce = true;
        vm.ProbabilityText = "50";
        vm.EffValue1Text = "1";
        vm.EffValue2Text = "2";
        vm.EffValue3Text = "3";
        vm.EfficacyValuesText = "{\"a\":1}";
        vm.ConditionsText = "2122";
    }

    private object? StoredEffectId(long passiveId)
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_patchCopy};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT passive_skill_effect_id FROM passive_skills WHERE id = {passiveId}";
        return cmd.ExecuteScalar();
    }

    private void Sql(string sql)
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_patchCopy};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ defaults, Clear, Add

    [Fact]
    public void The_empty_form_starts_with_timing_1_target_1_calc_2()
    {
        AssertDefaults(NewModEditor());
    }

    [Fact]
    public void Clear_goes_back_to_the_defaults_not_to_empty()
    {
        var vm = NewModEditor();
        FillAll(vm);
        vm.ClearCommand.Execute(null);
        AssertDefaults(vm);

        // also after editing a saved row
        FillAll(vm);
        vm.AddNewCommand.Execute(null);
        vm.SelectedRow = vm.Rows[0];
        Assert.Equal(17L, vm.ExecTimingId);
        vm.ClearCommand.Execute(null);
        AssertDefaults(vm);
    }

    [Fact]
    public void Adding_a_row_resets_the_form_to_the_defaults_with_add_and_ctrl_s()
    {
        var vm = NewModEditor();
        FillAll(vm);
        vm.AddNewCommand.Execute(null);                             // Add as new row / Ctrl+Enter
        Assert.False(vm.MessageIsError, vm.Message);
        Assert.StartsWith("Added passive ", vm.Message);
        AssertDefaults(vm);
        var row = Assert.Single(vm.Rows).Row;
        Assert.Equal((17L, 78L, 2L, 0L, 99L, 5L), (row.ExecTimingType, row.EfficacyType, row.TargetType, row.CalcOption, row.Turn, row.PassiveSkillEffectId!.Value));

        FillAll(vm);
        vm.SaveOrAdd();                                             // Ctrl+S on a new row
        Assert.Equal(2, vm.Rows.Count);
        AssertDefaults(vm);

        // Copy to new still makes a similar row.
        vm.SelectedRow = vm.Rows[0];
        vm.NewFromThisCommand.Execute(null);
        Assert.Equal((17L, 78L, "99"), (vm.ExecTimingId!.Value, vm.EfficacyId!.Value, vm.TurnText));
    }

    [Fact]
    public void A_template_fills_the_form_with_its_own_values()
    {
        var vm = NewModEditor();
        vm.LoadTemplate(new PassiveTemplate
        {
            Name = "T", ExecTimingType = 4, EfficacyType = 13, TargetType = 3, CalcOption = 0,
            Turn = 5, Probability = 70, EffValue1 = 30, EffValue2 = 7, EfficacyValues = "{\"x\":2}",
        });
        Assert.Equal((4L, 13L, 3L, 0L), (vm.ExecTimingId!.Value, vm.EfficacyId!.Value, vm.TargetId!.Value, vm.CalcOptionId!.Value));
        Assert.Equal(("30", "7", "{\"x\":2}", "5", "70"), (vm.EffValue1Text, vm.EffValue2Text, vm.EfficacyValuesText, vm.TurnText, vm.ProbabilityText));
    }

    // ------------------------------------------------------------------ changing the effect resets the values

    [Fact]
    public void Changing_the_efficacy_resets_the_values_but_not_picking_the_same_one()
    {
        var vm = NewModEditor();
        vm.EfficacyId = 13;
        vm.EffValue1Text = "30";
        vm.EffValue2Text = "4";
        vm.EffValue3Text = "5";
        vm.EfficacyValuesText = "{\"a\":1}";

        vm.EfficacyId = 13;                                         // same one again: nothing changes
        Assert.Equal(("30", "4", "5", "{\"a\":1}"), (vm.EffValue1Text, vm.EffValue2Text, vm.EffValue3Text, vm.EfficacyValuesText));

        vm.EfficacyId = 78;
        Assert.Equal(("0", "0", "0", "{}"), (vm.EffValue1Text, vm.EffValue2Text, vm.EffValue3Text, vm.EfficacyValuesText));

        // an option-list choice goes too
        vm.EffValue1Text = "2";
        vm.EfficacyId = 90;
        Assert.Equal("0", vm.EffValue1Text);

        // the rest of the form stays
        Assert.Equal((1L, 1L, 2L), (vm.ExecTimingId!.Value, vm.TargetId!.Value, vm.CalcOptionId!.Value));
    }

    [Fact]
    public void Loading_a_row_or_a_template_keeps_their_values()
    {
        var vm = NewModEditor();
        vm.EfficacyId = 13;
        vm.EffValue1Text = "30";
        vm.EfficacyValuesText = "{\"a\":1}";
        vm.AddNewCommand.Execute(null);
        vm.EfficacyId = 78;
        vm.EffValue1Text = "1";
        vm.AddNewCommand.Execute(null);

        vm.SelectedRow = vm.Rows.Single(r => r.Row.EfficacyType == 13);
        Assert.Equal(("30", "{\"a\":1}"), (vm.EffValue1Text, vm.EfficacyValuesText));
        vm.SelectedRow = vm.Rows.Single(r => r.Row.EfficacyType == 78);     // a different efficacy loaded
        Assert.Equal("1", vm.EffValue1Text);
        Assert.False(vm.HasUnsavedRowChanges);

        // then changing it by hand on the loaded row does reset
        vm.EfficacyId = 13;
        Assert.Equal("0", vm.EffValue1Text);

        vm.ClearCommand.Execute(null);                              // asks: unsaved changes (answered yes)
        vm.EfficacyId = 5;
        vm.LoadTemplate(new PassiveTemplate { Name = "T", ExecTimingType = 1, EfficacyType = 13, TargetType = 1, CalcOption = 2, EffValue1 = 44 });
        Assert.Equal(("44", 13L), (vm.EffValue1Text, vm.EfficacyId!.Value));
    }

    // ------------------------------------------------------------------ passive_skill_effect_id: 0 = NULL

    [Theory]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData(" 0 ", null)]
    [InlineData("12", 12L)]
    public void Effect_id_0_or_empty_is_stored_as_null(string typed, long? stored)
    {
        var vm = NewModEditor();
        vm.EfficacyId = 78;
        vm.EffectIdText = typed;
        vm.AddNewCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        var id = vm.Rows[0].Id;
        Assert.Equal(stored, StoredEffectId(id) is long l ? l : null);
        Assert.Equal(stored == null ? DBNull.Value : stored, StoredEffectId(id));

        // saving an edited row too
        vm.SelectedRow = vm.Rows[0];
        vm.EffectIdText = "0";
        vm.SaveChangesCommand.Execute(null);
        Assert.Equal(DBNull.Value, StoredEffectId(id));
    }

    [Fact]
    public void An_old_0_shows_as_an_empty_box_and_saving_makes_it_null()
    {
        var vm = NewModEditor();
        vm.EfficacyId = 78;
        vm.AddNewCommand.Execute(null);
        var id = vm.Rows[0].Id;
        Sql($"UPDATE passive_skills SET passive_skill_effect_id = 0 WHERE id = {id}");
        vm = new ModEditorViewModel(_services, _dialogs, vm.ModId, () => { });

        vm.SelectedRow = vm.Rows[0];
        Assert.Equal("", vm.EffectIdText);
        Assert.False(vm.HasUnsavedRowChanges);
        vm.SaveChangesCommand.Execute(null);
        Assert.Equal(DBNull.Value, StoredEffectId(id));
    }

    [Fact]
    public void Templates_keep_no_effect_id_as_null()
    {
        Assert.Null(new PassiveTemplate { PassiveSkillEffectId = 0 }.PassiveSkillEffectId);
        Assert.Null(new PassiveInput { PassiveSkillEffectId = 0 }.PassiveSkillEffectId);

        // Save as template with 0 typed: stored as none
        var a = NewModEditor("Template Zero");
        a.EfficacyId = 78;
        a.EffectIdText = "0";
        _dialogs.TextAnswers.Enqueue("Zero effect");
        a.SaveAsTemplateCommand.Execute(null);
        Assert.False(a.MessageIsError, a.Message);
        Assert.Null(_services.Templates.Find("Zero effect")!.PassiveSkillEffectId);
        Assert.DoesNotContain("\"passiveSkillEffectId\": 0", File.ReadAllText(_services.Templates.FilePath));

        // an old templates.json with 0 loads as none
        var store = _services.Templates;
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "[{\"name\":\"Old\",\"execTimingType\":1,\"efficacyType\":78,\"targetType\":1,\"passiveSkillEffectId\":0}]");
        var old = Assert.Single(store.Load());
        Assert.Null(old.PassiveSkillEffectId);

        var vm = NewModEditor();
        vm.EffectIdText = "7";
        vm.LoadTemplate(old);
        Assert.Equal("", vm.EffectIdText);
        vm.AddNewCommand.Execute(null);
        Assert.Equal(DBNull.Value, StoredEffectId(vm.Rows[0].Id));
    }

    [Fact]
    public void Copying_a_mod_turns_effect_id_0_into_null()
    {
        Sql("UPDATE passive_skills SET passive_skill_effect_id = 0 WHERE id IN " +
            "(SELECT passive_skill_id FROM passive_skill_set_relations WHERE passive_skill_set_id = 154976)");
        _services = Start();
        var mod = Db.SuggestFreeModId(123456);
        var source = Db.SourcePassiveSet(CopySource.Mine, 1549760)!;
        Db.CreateModFromCopy(mod, "", source.Name!, source.ItemizedDescription!, CopySource.Mine, 1549760);

        var rows = Db.GetPassives(mod);
        Assert.Equal(51, rows.Count);
        Assert.All(rows, r => Assert.Null(r.PassiveSkillEffectId));
        Assert.Equal(0L, StoredEffectId(Db.GetPassives(154976)[0].Id));      // the source isn't changed
    }

    // ------------------------------------------------------------------ the one-time fix

    [Fact]
    public void Opening_the_db_fixes_0_in_the_apps_own_mods_once_with_a_backup_and_says_how_many()
    {
        var vm = NewModEditor("Fix Me");
        for (var i = 0; i < 3; i++)
        {
            vm.EfficacyId = 78;
            vm.AddNewCommand.Execute(null);
        }
        var own = vm.Rows.Select(r => r.Id).ToList();
        Sql($"UPDATE passive_skills SET passive_skill_effect_id = 0 WHERE id IN ({own[0]}, {own[1]})");
        // a mod made before the app (not in mods.json): never touched
        long preApp;
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_patchCopy};Mode=ReadOnly;Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM passive_skills WHERE CAST(passive_skill_effect_id AS TEXT) = '0'";
            preApp = (long)cmd.ExecuteScalar()! - 2;
        }
        Assert.True(preApp > 0);
        var backups = Directory.Exists(_services.BackupsFolder) ? Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length : 0;

        _services = Start();                                        // 2.0.1 opens the DB
        Assert.Empty(_services.Problems);
        var list = new ModsListViewModel(_services, _dialogs, _ => { });
        Assert.Equal("Fixed 2 passive rows in your mods: passive_skill_effect_id 0 is now empty (NULL = no intro effect). A backup was made first.",
            list.Notice);
        Assert.All(own, id => Assert.Equal(DBNull.Value, StoredEffectId(id)));
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);
        Assert.Empty(Db.ZeroEffectIdRows());
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_patchCopy};Mode=ReadOnly;Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM passive_skills WHERE CAST(passive_skill_effect_id AS TEXT) = '0'";
            Assert.Equal(preApp, (long)cmd.ExecuteScalar()!);           // pre-app rows keep their 0
        }

        // once: the next start finds nothing, says nothing and makes no backup
        Assert.Equal("", new ModsListViewModel(_services, _dialogs, _ => { }).Notice);    // the notice is shown once
        _services = Start();
        Assert.Equal("", new ModsListViewModel(_services, _dialogs, _ => { }).Notice);
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);
    }

    [Fact]
    public void Nothing_to_fix_means_no_save_and_no_notice()
    {
        Assert.Empty(Db.ZeroEffectIdRows());
        Assert.Equal(0, Db.FixZeroEffectIds());
        Assert.False(Directory.Exists(_services.BackupsFolder) && Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length > 0);
        Assert.Equal("", new ModsListViewModel(_services, _dialogs, _ => { }).Notice);
    }
}
