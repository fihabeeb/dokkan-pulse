using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using DokkanPulse.Core.Templates;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

/// <summary>Passive templates without a DB: conditions conversion and templates.json (milestone 7).</summary>
public class PassiveTemplateTests
{
    private const long ModA = 166472, ModB = 154976;
    private static readonly long OwnA = IdAllocator.IdFor(ModA, 0), OwnA2 = IdAllocator.IdFor(ModA, 1);

    private static SkillCausality Causality(long id, long type, long v1 = 0, long v2 = 0, long v3 = 0) =>
        new(id, type, v1, v2, v3, "", "");

    private static PassiveInput Guard(ConditionNode? conditions = null) => new()
    {
        ExecTimingType = 1, EfficacyType = 78, TargetType = 1, CalcOption = 0, SubTargetTypeSetId = 0,
        PassiveSkillEffectId = 1001, Turn = 99, IsOnce = true, Probability = 100,
        EffValue1 = 5, EffValue2 = 6, EffValue3 = 7, EfficacyValues = "{\"x\": 1}", Conditions = conditions,
    };

    [Fact]
    public void Template_keeps_every_field_and_built_in_ids_but_saves_own_and_new_conditions_as_definitions()
    {
        // 2122 built-in | (own condition of mod A & new1 & own again)
        var conditions = Or(Ref(2122), And(Ref(OwnA), Ref(-1), Ref(OwnA)));
        var own = new Dictionary<long, SkillCausality> { [OwnA] = Causality(OwnA, 1, 50) };

        var t = PassiveTemplate.FromForm("  Guard – whole battle ", Guard(conditions), [new CausalityInput(36, 2)], ModA,
            id => own.GetValueOrDefault(id), "2026-12-01 10:00:00");

        Assert.Equal("Guard – whole battle", t.Name);
        Assert.Equal((1L, 78L, 1L, 0L, 0L, (long?)1001, 99L, true, 100L, 5L, 6L, 7L, "{\"x\": 1}"),
            (t.ExecTimingType, t.EfficacyType, t.TargetType, t.CalcOption, t.SubTargetTypeSetId, t.PassiveSkillEffectId,
             t.Turn, t.IsOnce, t.Probability, t.EffValue1, t.EffValue2, t.EffValue3, t.EfficacyValues));
        Assert.Equal("2122|(new1&new2&new1)", t.Conditions);
        Assert.Equal([new TemplateCondition(1, 50), new TemplateCondition(36, 2)], t.NewConditions);
        Assert.Equal(3, t.ConditionCount);
    }

    [Fact]
    public void Own_condition_missing_from_the_patches_db_is_refused()
    {
        var ex = Assert.Throws<TemplateException>(() =>
            PassiveTemplate.FromForm("x", Guard(Ref(OwnA)), [], ModA, _ => null));
        Assert.Contains(OwnA.ToString(), ex.Message);
    }

    [Fact]
    public void Loading_turns_definitions_into_new_conditions_and_reuses_identical_ones_the_mod_has()
    {
        var t = PassiveTemplate.FromForm("x", Guard(Or(Ref(2122), And(Ref(OwnA), Ref(OwnA2)))), [], ModA,
            id => id == OwnA ? Causality(OwnA, 1, 50) : Causality(OwnA2, 36, 2));

        // another mod with none of them: both become new conditions
        var (text, created) = t.ConditionsFor([]);
        Assert.Equal("2122|(new1&new2)", text);
        Assert.Equal([new CausalityInput(1, 50), new CausalityInput(36, 2)], created);

        // a mod that already has an identical condition reuses it instead of a duplicate
        var ownB = IdAllocator.IdFor(ModB, 3);
        (text, created) = t.ConditionsFor([Causality(ownB, 36, 2)]);
        Assert.Equal($"2122|(new1&{ownB})", text);
        Assert.Equal([new CausalityInput(1, 50)], created);

        Assert.Equal(("", 0), (PassiveTemplate.FromForm("y", Guard(), [], ModA, _ => null).ConditionsFor([]).Text, 0));
    }

    [Fact]
    public void Store_saves_loads_renames_deletes_and_searches_by_name()
    {
        using var tmp = new TempFolder();
        var store = new TemplateStore(tmp.Combine("sandbox", "templates.json"));
        Assert.Empty(store.Load());                                   // no file yet

        PassiveTemplate T(string name, long efficacy) =>
            PassiveTemplate.FromForm(name, Guard() with { EfficacyType = efficacy }, [], ModA, _ => null);
        store.Save(T("Guard – whole battle", 78));
        store.Save(T("ATK boost", 1));
        store.Save(T("guard – WHOLE battle", 79));                    // same name, any case: replaces

        Assert.Equal(["ATK boost", "guard – WHOLE battle"], store.Load().Select(t => t.Name));
        Assert.Equal(79, store.Find("Guard – whole battle")!.EfficacyType);
        Assert.Equal(["guard – WHOLE battle"], store.Search("GUARD").Select(t => t.Name));
        Assert.Equal(["guard – WHOLE battle"], store.Search("battle guard").Select(t => t.Name));   // every word
        Assert.Equal(2, store.Search("  ").Count);

        store.Rename("ATK boost", "  ATK +50% ");
        Assert.NotNull(store.Find("ATK +50%"));
        Assert.Throws<TemplateException>(() => store.Rename("ATK +50%", "Guard – whole battle"));   // taken
        Assert.Throws<TemplateException>(() => store.Rename("ATK +50%", " "));
        Assert.Throws<TemplateException>(() => store.Rename("nope", "x"));

        store.Delete("atk +50%");
        Assert.Equal(["guard – WHOLE battle"], store.Load().Select(t => t.Name));
        Assert.Throws<TemplateException>(() => store.Delete("atk +50%"));

        // round-trips through the file with its conditions
        var withConditions = PassiveTemplate.FromForm("C", Guard(And(Ref(2122), Ref(-1))), [new CausalityInput(1, 50)], ModA, _ => null);
        store.Save(withConditions);
        var back = new TemplateStore(store.FilePath).Find("c")!;
        Assert.Equal("2122&new1", back.Conditions);
        Assert.Equal([new TemplateCondition(1, 50)], back.NewConditions);
        Assert.Equal("{\"x\": 1}", back.EfficacyValues);
    }

    [Fact]
    public void A_broken_templates_file_is_reported_and_never_overwritten()
    {
        using var tmp = new TempFolder();
        var file = tmp.Combine("templates.json");
        File.WriteAllText(file, "[ { \"name\": \"half");
        var store = new TemplateStore(file);

        Assert.Throws<TemplateException>(() => store.Load());
        Assert.Throws<TemplateException>(() => store.Save(PassiveTemplate.FromForm("x", Guard(), [], ModA, _ => null)));
        Assert.Equal("[ { \"name\": \"half", File.ReadAllText(file));
    }
}

/// <summary>Templates and the row filter in the mod editor, on a COPY of the patches DB in a sandbox (milestone 7).</summary>
[Collection(GameDbCollection.Name)]
public sealed class TemplateEditorTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();
    private readonly string _realTemplatesBefore;

    public TemplateEditorTests(GameDbFixture game)
    {
        _realTemplatesBefore = File.Exists(TestFiles.RealPaths.TemplatesFile) ? File.ReadAllText(TestFiles.RealPaths.TemplatesFile) : "";
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose()
    {
        var after = File.Exists(TestFiles.RealPaths.TemplatesFile) ? File.ReadAllText(TestFiles.RealPaths.TemplatesFile) : "";
        Assert.Equal(_realTemplatesBefore, after);
        _tmp.Dispose();
    }

    private PatchDb Db => _services.Db!;

    private ModEditorViewModel NewModEditor(string passiveName)
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = passiveName;
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    private static void FillGuard(ModEditorViewModel vm)
    {
        vm.ExecTimingId = 1;          // at the start of turn
        vm.EfficacyId = 78;           // Guard Against All Attacks
        vm.TargetId = 1;
        vm.CalcOptionId = 0;
        vm.TurnText = "99";
        vm.EffectIdText = "1001";
        vm.IsOnce = true;
        vm.EffValue1Text = "1";
    }

    /// <summary>Adds a new condition in the builder (type 1 – HP is above %, value <paramref name="hp"/>) next to the given text.</summary>
    private void UseBuilder(ModEditorViewModel vm, string builtIn, long hp)
    {
        _dialogs.OnConditionBuilder = b =>
        {
            b.BuiltInQuery = builtIn;
            b.AddBuiltInCommand.Execute(null);
            b.NewTypeId = 1;
            b.NewValue1Text = hp.ToString();
            b.AddNewCommand.Execute(null);
            b.OkCommand.Execute(null);
            return b.Result != null;
        };
        vm.OpenConditionBuilderCommand.Execute(null);
    }

    private void SaveTemplate(ModEditorViewModel vm, string name)
    {
        _dialogs.TextAnswers.Enqueue(name);
        vm.SaveAsTemplateCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        Assert.Equal($"Saved template \"{name}\".", vm.Message);
    }

    private void LoadTemplate(ModEditorViewModel vm, string search)
    {
        _dialogs.OnTemplates = t =>
        {
            t.Query = search;
            Assert.Single(t.Items);
            t.LoadCommand.Execute(null);
            return t.Result != null;
        };
        vm.LoadTemplateCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
    }

    private static PassiveRow WithoutIdNameAndTimes(PassiveRow r) => r with { Id = 0, Name = "", CreatedAt = "", UpdatedAt = "" };

    [Fact]
    public void Guard_template_saved_on_one_mod_adds_an_identical_row_on_another()
    {
        var a = NewModEditor("Template Source");
        FillGuard(a);
        a.ConditionsText = "2122";
        a.AddNewCommand.Execute(null);
        a.SelectedRow = a.Rows[0];
        SaveTemplate(a, "Guard – whole battle");
        Assert.True(File.Exists(_tmp.Combine("sandbox", "templates.json")));   // sandbox, not app_data

        var b = NewModEditor("Template Target");
        Assert.NotEqual(a.ModId, b.ModId);
        LoadTemplate(b, "guard");
        Assert.Empty(b.Rows);                                   // nothing written by loading
        Assert.Equal("Loaded template \"Guard – whole battle\" – click Add to write it.", b.Message);
        b.AddNewCommand.Execute(null);

        var rowA = a.Rows[0].Row;
        var rowB = Assert.Single(b.Rows).Row;
        Assert.Equal(WithoutIdNameAndTimes(rowA), WithoutIdNameAndTimes(rowB));
        Assert.Equal("Template Target", rowB.Name);
        Assert.True(IdAllocator.BelongsTo(rowB.Id, b.ModId));
    }

    [Fact]
    public void A_condition_of_the_first_mod_becomes_a_new_condition_of_the_second()
    {
        var a = NewModEditor("Own Condition Source");
        FillGuard(a);
        UseBuilder(a, "2122", hp: 70);
        a.AddNewCommand.Execute(null);
        var ownA = Assert.Single(Db.GetModConditions(a.ModId));
        Assert.Equal((1L, 70L), (ownA.CausalityType, ownA.CauVal1));
        a.SelectedRow = a.Rows[0];
        Assert.Equal($"2122&{ownA.Id}", a.ConditionsText);
        SaveTemplate(a, "Guard when HP 70");

        var saved = _services.Templates.Find("Guard when HP 70")!;
        Assert.Equal("2122&new1", saved.Conditions);
        Assert.Equal([new TemplateCondition(1, 70)], saved.NewConditions);

        var b = NewModEditor("Own Condition Target");
        LoadTemplate(b, "hp 70");
        Assert.Equal("2122&new1", b.ConditionsText);
        Assert.Equal([new CausalityInput(1, 70)], b.NewConditions);
        b.AddNewCommand.Execute(null);

        var ownB = Assert.Single(Db.GetModConditions(b.ModId));
        Assert.True(IdAllocator.BelongsTo(ownB.Id, b.ModId));
        Assert.False(IdAllocator.BelongsTo(ownB.Id, a.ModId));
        Assert.Equal((1L, 70L, 0L, 0L), (ownB.CausalityType, ownB.CauVal1, ownB.CauVal2, ownB.CauVal3));
        var rowB = Assert.Single(b.Rows).Row;
        Assert.Equal(And(Ref(2122), Ref(ownB.Id)), ConditionExpression.FromColumnValue(rowB.CausalityConditions));
        Assert.Single(Db.GetModConditions(a.ModId));            // mod A's condition untouched

        // loading it again on mod B reuses B's identical condition instead of making another
        LoadTemplate(b, "hp 70");
        Assert.Equal($"2122&{ownB.Id}", b.ConditionsText);
        Assert.Empty(b.NewConditions);
    }

    [Fact]
    public void Loading_asks_first_about_unsaved_changes_and_keeps_editing_the_row()
    {
        var vm = NewModEditor("Ask First");
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);
        SaveTemplate(vm, "Plain guard");
        vm.SelectedRow = vm.Rows[0];
        vm.EffValue1Text = "42";                                // unsaved edit

        _dialogs.ConfirmAnswer = false;
        LoadTemplate(vm, "plain");
        Assert.Equal("42", vm.EffValue1Text);                   // declined: form untouched
        Assert.Contains("unsaved changes", _dialogs.Confirms[^1]);

        _dialogs.ConfirmAnswer = true;
        LoadTemplate(vm, "plain");
        Assert.Equal("1", vm.EffValue1Text);
        Assert.Equal(vm.Rows[0].Id, vm.EditingId);              // still editing; Save changes writes it
        Assert.Contains("click Save changes", vm.Message);
    }

    [Fact]
    public void Template_with_a_code_no_longer_in_the_codes_files_still_loads()
    {
        var template = PassiveTemplate.FromForm("Old code", new PassiveInput
        {
            ExecTimingType = 1, EfficacyType = 987654, TargetType = 1, CalcOption = 0, Turn = 1, Probability = 100,
        }, [], 1, _ => null);
        _services.Templates.Save(template);

        var vm = NewModEditor("Old Codes");
        LoadTemplate(vm, "old");
        Assert.Equal(987654, vm.EfficacyId);
        Assert.Null(vm.Efficacies!.Find(987654));               // the picker shows "987654 – (not in the codes file)"
        var list = new TemplatesViewModel(_services, _dialogs);
        Assert.Equal("987654 – (not in the codes file)", Assert.Single(list.Items).Summary);
    }

    [Fact]
    public void Templates_list_renames_deletes_with_confirmation_and_searches()
    {
        var vm = NewModEditor("Manage");
        FillGuard(vm);
        SaveTemplate(vm, "Guard – whole battle");
        vm.EfficacyId = 1;
        SaveTemplate(vm, "ATK boost");

        var list = new TemplatesViewModel(_services, _dialogs);
        Assert.Equal("2 templates", list.CountText);
        list.Query = "guard";
        Assert.Equal("1 of 2 templates", list.CountText);
        Assert.Equal("Guard – whole battle", list.Selected!.Name);

        _dialogs.TextAnswers.Enqueue("Guard – all turns");
        list.RenameCommand.Execute(null);
        Assert.NotNull(_services.Templates.Find("Guard – all turns"));
        Assert.Null(_services.Templates.Find("Guard – whole battle"));

        list.Query = "";
        list.Selected = list.Items.First(i => i.Name == "ATK boost");
        _dialogs.TextAnswers.Enqueue("Guard – all turns");      // taken
        list.RenameCommand.Execute(null);
        Assert.True(list.MessageIsError);

        _dialogs.ConfirmAnswer = false;
        list.DeleteCommand.Execute(null);
        Assert.Equal(2, _services.Templates.Load().Count);
        _dialogs.ConfirmAnswer = true;
        list.DeleteCommand.Execute(null);
        Assert.Contains("Delete the template \"ATK boost\"", _dialogs.Confirms[^1]);
        Assert.Equal(["Guard – all turns"], _services.Templates.Load().Select(t => t.Name));

        // saving under an existing name asks before replacing it
        _dialogs.ConfirmAnswer = false;
        _dialogs.TextAnswers.Enqueue("guard – ALL turns");
        vm.SaveAsTemplateCommand.Execute(null);
        Assert.Contains("Replace it?", _dialogs.Confirms[^1]);
        Assert.Equal(78, _services.Templates.Find("Guard – all turns")!.EfficacyType);
    }

    [Fact]
    public void Save_as_template_explains_an_incomplete_form_and_cancel_saves_nothing()
    {
        var vm = NewModEditor("Incomplete");
        vm.SaveAsTemplateCommand.Execute(null);
        Assert.True(vm.MessageIsError);
        Assert.Contains("Choose efficacy_type.", vm.Message);
        Assert.Empty(_dialogs.TextPrompts);

        FillGuard(vm);
        vm.SaveAsTemplateCommand.Execute(null);                 // no answer queued = Cancel
        Assert.Empty(_services.Templates.Load());
    }

    [Fact]
    public void Filter_finds_rows_by_id_efficacy_name_and_condition_id_and_never_changes_the_edited_row()
    {
        var vm = NewModEditor("Filter");
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);                         // 0: 78 Guard, no conditions
        vm.EfficacyId = 13; vm.ConditionsText = "2122";
        vm.AddNewCommand.Execute(null);                         // 1: 13, condition 2122
        vm.EfficacyId = 90; vm.ConditionsText = "2123|2124";
        vm.AddNewCommand.Execute(null);                         // 2: 90, conditions 2123, 2124
        var ids = vm.Rows.Select(r => r.Id).ToList();
        Assert.Equal("(3)", vm.RowCountText);

        vm.RowFilter = ids[2].ToString();
        Assert.Equal([ids[2]], vm.ShownRows.Select(r => r.Id));
        Assert.Equal("(1 of 3 rows)", vm.RowCountText);

        vm.RowFilter = "guard";                                 // efficacy name, any case
        Assert.Equal([ids[0]], vm.ShownRows.Select(r => r.Id));
        vm.RowFilter = "78";                                    // efficacy number
        Assert.Contains(ids[0], vm.ShownRows.Select(r => r.Id));

        vm.RowFilter = "2124";                                  // condition ID
        Assert.Equal([ids[2]], vm.ShownRows.Select(r => r.Id));
        vm.RowFilter = "2122";
        Assert.Equal([ids[1]], vm.ShownRows.Select(r => r.Id));

        vm.RowFilter = "guard 2122";                            // every word must match
        Assert.Empty(vm.ShownRows);
        Assert.True(vm.NoRowsMatch);

        // edit row 1, then hide it with the filter: still loaded in the form
        vm.RowFilter = "";
        Assert.Equal(3, vm.ShownRows.Count);
        vm.SelectedRow = vm.Rows[1];
        vm.EffValue1Text = "77";
        vm.RowFilter = "guard";
        Assert.Equal(ids[1], vm.EditingId);
        Assert.Equal("77", vm.EffValue1Text);
        Assert.Null(vm.SelectedRow);
        vm.RowFilter = "";                                      // shown again: selected again
        Assert.Equal(ids[1], vm.SelectedRow!.Id);
        Assert.Equal("(3)", vm.RowCountText);

        // saving while filtered keeps the filter
        vm.RowFilter = "2122";
        vm.SaveChangesCommand.Execute(null);
        Assert.Equal($"Saved passive {ids[1]}.", vm.Message);
        Assert.Equal([ids[1]], vm.ShownRows.Select(r => r.Id));
        Assert.Equal(77, vm.ShownRows[0].Row.EffValue1);
    }
}
