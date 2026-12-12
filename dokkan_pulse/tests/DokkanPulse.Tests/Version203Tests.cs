using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using DokkanPulse.Core.Templates;

namespace DokkanPulse.Tests;

/// <summary>
/// 2.0.3 – the Passive tab's sub-target set is a dropdown like the Leader Skill tab's, in a sandbox on a
/// COPY of the patches DB: the list and its default 0, load → save keeping the ID (also one missing from the
/// game DB), Clear / Add / Copy to new / templates, the details panel, and the table text and search.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class PassiveSubTargetTests : IDisposable
{
    private const long SuperHeroes = 329;
    private const long Missing = 987654321;

    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly GameDbFixture _game;
    private readonly string _patchCopy;
    private readonly AppServices _services;

    public PassiveSubTargetTests(GameDbFixture game)
    {
        _game = game;
        _patchCopy = TestFiles.CopyOfPatchDb(_tmp);
        _services = new AppServices(new StartupOptions(PatchDb: _patchCopy, Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    private ModEditorViewModel NewModEditor(string passiveName = "Sub-target Test")
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = passiveName;
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    private long AddGuard(ModEditorViewModel vm, long? subTarget)
    {
        vm.EfficacyId = 78;
        vm.SubTargetId = subTarget;
        vm.AddNewCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        return vm.Rows.Max(r => r.Id);
    }

    private void Sql(string sql)
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_patchCopy};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void The_picker_lists_no_sub_target_first_plus_the_game_sets_and_starts_on_0()
    {
        var vm = NewModEditor();
        Assert.Equal(0L, vm.SubTargetId);
        Assert.Equal("no sub-target", vm.SubTargetText);

        var all = vm.SubTargets.SearchItems("");
        Assert.Equal(0L, all[0].Id);
        Assert.Equal(Math.Min(_game.Game.SubTargetSets.Items.Count, 1000) + 1, all.Count);
        Assert.Contains(vm.SubTargets.SearchItems("Super Heroes"), i => i.Id == SuperHeroes);
        Assert.Contains(vm.SubTargets.SearchItems("329"), i => i.Id == SuperHeroes);

        vm.SubTargetId = SuperHeroes;
        Assert.Equal("\"Super Heroes\" category", vm.SubTargetText);
    }

    [Fact]
    public void Load_then_save_keeps_the_id_including_one_not_in_the_game_db()
    {
        var vm = NewModEditor();
        var heroes = AddGuard(vm, SuperHeroes);
        var other = AddGuard(vm, 0);
        Sql($"UPDATE passive_skills SET sub_target_type_set_id = {Missing} WHERE id = {other}");
        vm = new ModEditorViewModel(_services, _dialogs, vm.ModId, () => { });

        foreach (var (id, expected) in new[] { (heroes, SuperHeroes), (other, Missing) })
        {
            vm.SelectedRow = vm.Rows.Single(r => r.Id == id);
            Assert.Equal(expected, vm.SubTargetId);
            Assert.False(vm.HasUnsavedRowChanges);
            vm.TurnText = "3";                                  // change something else and save
            vm.SaveChangesCommand.Execute(null);
            Assert.False(vm.MessageIsError, vm.Message);
            Assert.Equal(expected, Db.GetPassives(vm.ModId).Single(p => p.Id == id).SubTargetTypeSetId);
        }

        vm.SelectedRow = vm.Rows.Single(r => r.Id == other);
        Assert.Equal("not in the game DB's sub_target_types", vm.SubTargetText);
        Assert.Equal($"{Missing} – not in the game DB's sub_target_types", vm.Rows.Single(r => r.Id == other).SubTarget);
    }

    [Fact]
    public void Without_the_game_db_typed_numbers_still_work()
    {
        var list = new SubTargetPickList(null);
        Assert.Equal(0L, list.SearchItems("")[0].Id);
        Assert.Null(list.FindItem(SuperHeroes));
        Assert.Equal("not in the game DB's sub_target_types", list.Describe(SuperHeroes));
    }

    [Fact]
    public void An_empty_sub_target_is_refused()
    {
        var vm = NewModEditor();
        vm.EfficacyId = 78;
        vm.SubTargetId = null;
        Assert.Null(vm.BuildInput(out var error));
        Assert.Contains("sub_target_type_set_id", error);
    }

    [Fact]
    public void Clear_add_and_copy_to_new_use_the_sub_target()
    {
        var vm = NewModEditor();
        vm.SubTargetId = SuperHeroes;
        vm.ClearCommand.Execute(null);
        Assert.Equal(0L, vm.SubTargetId);

        var id = AddGuard(vm, SuperHeroes);
        Assert.Equal(0L, vm.SubTargetId);                           // back to the default after Add
        Assert.Equal(SuperHeroes, Db.GetPassives(vm.ModId).Single(p => p.Id == id).SubTargetTypeSetId);

        vm.SelectedRow = vm.Rows.Single(r => r.Id == id);
        vm.NewFromThisCommand.Execute(null);
        Assert.Equal(SuperHeroes, vm.SubTargetId);                  // Copy to new keeps it
        vm.AddNewCommand.Execute(null);
        Assert.All(Db.GetPassives(vm.ModId), p => Assert.Equal(SuperHeroes, p.SubTargetTypeSetId));

        vm.SelectedRow = vm.Rows[0];
        vm.SubTargetId = 0;
        Assert.True(vm.HasUnsavedRowChanges);
    }

    [Fact]
    public void Templates_save_and_load_the_sub_target_even_one_not_in_the_game_db()
    {
        var vm = NewModEditor();
        vm.EfficacyId = 78;
        vm.SubTargetId = SuperHeroes;
        _dialogs.TextAnswers.Enqueue("Heroes guard");
        vm.SaveAsTemplateCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        var saved = _services.Templates.Find("Heroes guard")!;
        Assert.Equal(SuperHeroes, saved.SubTargetTypeSetId);

        vm.ClearCommand.Execute(null);
        vm.LoadTemplate(saved);
        Assert.Equal(SuperHeroes, vm.SubTargetId);

        vm.LoadTemplate(new PassiveTemplate { Name = "Odd", ExecTimingType = 1, EfficacyType = 78, TargetType = 1, CalcOption = 2, SubTargetTypeSetId = Missing });
        Assert.Equal(Missing, vm.SubTargetId);
        vm.AddNewCommand.Execute(null);
        Assert.Equal(Missing, Db.GetPassives(vm.ModId).Single().SubTargetTypeSetId);
    }

    [Fact]
    public void The_details_panel_explains_the_chosen_set()
    {
        var vm = NewModEditor();
        vm.FocusField(ModEditorViewModel.FieldSubTarget);
        Assert.Equal("sub_target_type_set_id", vm.DetailsTitle);
        Assert.Contains(vm.DetailsSections, s => s.Heading == "Set 0" && s.Text == "no sub-target");

        vm.SubTargetId = SuperHeroes;                               // follows the choice while focused
        Assert.Contains(vm.DetailsSections, s => s.Heading == "Set 329" && s.Text == "\"Super Heroes\" category" && s.Highlight);
    }

    [Fact]
    public void The_table_shows_id_and_name_and_search_matches_both()
    {
        var vm = NewModEditor();
        var heroes = AddGuard(vm, SuperHeroes);
        var none = AddGuard(vm, 0);

        Assert.Equal("329 – \"Super Heroes\" category", vm.Rows.Single(r => r.Id == heroes).SubTarget);
        Assert.Equal("0 – no sub-target", vm.Rows.Single(r => r.Id == none).SubTarget);

        vm.RowFilter = "329";                                       // the set's number
        Assert.Contains(heroes, vm.ShownRows.Select(r => r.Id));
        if (!none.ToString().Contains("329")) Assert.DoesNotContain(none, vm.ShownRows.Select(r => r.Id));
        vm.RowFilter = "heroes";                                    // the set's name, any case
        Assert.Equal([heroes], vm.ShownRows.Select(r => r.Id));
        vm.RowFilter = "no sub-target";
        Assert.Equal([none], vm.ShownRows.Select(r => r.Id));
    }
}
