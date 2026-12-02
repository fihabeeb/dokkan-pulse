using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

/// <summary>new1, new2 … placeholders and pasted JSON in condition text (milestone 6).</summary>
public class ConditionPlaceholderTests
{
    [Fact]
    public void New_placeholders_parse_and_print_only_when_allowed()
    {
        var node = ConditionExpression.ParseSource("new1 & (2122 | NEW2)", allowNew: true);
        Assert.Equal(And(Ref(-1), Or(Ref(2122), Ref(-2))), node);
        Assert.Equal("new1&(2122|new2)", ConditionExpression.ToSource(node));

        Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseSource("new1"));   // saved data never has them
        Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseSource("new0", allowNew: true));
        Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseSource("newx", allowNew: true));
    }

    [Fact]
    public void Editable_text_accepts_an_expression_a_compiled_list_or_the_column_value()
    {
        var expected = Or(Ref(2122), And(Ref(1742), Ref(1743)));
        Assert.Equal(expected, ConditionExpression.ParseEditable("2122|(1742&1743)"));
        Assert.Equal(expected, ConditionExpression.ParseEditable("[\"|\", 2122, [\"&\", 1742, 1743]]"));
        Assert.Equal(expected, ConditionExpression.ParseEditable(
            "{\"source\": \"2122|(1742&1743)\", \"compiled\": [\"|\", 2122, [\"&\", 1742, 1743]]}"));
        Assert.Null(ConditionExpression.ParseEditable("  "));
        Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseEditable("{\"source\": \"1\", \"compiled\": 2}"));
    }
}

/// <summary>
/// The condition builder and the passive form using it, on a COPY of mine 2.sqlite in sandbox mode
/// (game DB and codes read-only). Covers new, this-mod's and built-in conditions, AND/OR with
/// brackets, the preview, text mode, and what ends up in skill_causalities / causality_conditions.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class ConditionBuilderTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();

    public ConditionBuilderTests(GameDbFixture game)
    {
        var copy = TestFiles.CopyOfPatchDb(_tmp);
        _services = new AppServices(new StartupOptions(PatchDb: copy, Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    private ModEditorViewModel NewModEditor()
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Builder Test";
        list.NewMod.CreateCommand.Execute(null);
        var vm = new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
        vm.ExecTimingId = 1;
        vm.EfficacyId = 78;
        vm.TargetId = 1;
        vm.CalcOptionId = 0;
        return vm;
    }

    /// <summary>Opens the builder from the form, lets <paramref name="use"/> work in it, and clicks "Use these conditions".</summary>
    private ConditionBuilderViewModel InBuilder(ModEditorViewModel vm, Action<ConditionBuilderViewModel> use)
    {
        _dialogs.OnConditionBuilder = b =>
        {
            use(b);
            b.OkCommand.Execute(null);
            return b.Result != null;
        };
        vm.OpenConditionBuilderCommand.Execute(null);
        return _dialogs.Builders[^1];
    }

    private static void AddBuiltIn(ConditionBuilderViewModel b, long id)
    {
        b.BuiltInQuery = id.ToString();
        Assert.Equal(id, b.SelectedBuiltIn!.Id);
        b.AddBuiltInCommand.Execute(null);
    }

    private static void AddNew(ConditionBuilderViewModel b, long type, long v1 = 0, long v2 = 0, long v3 = 0)
    {
        b.NewTypeId = type;
        b.NewValue1Text = v1.ToString();
        b.NewValue2Text = v2.ToString();
        b.NewValue3Text = v3.ToString();
        b.AddNewCommand.Execute(null);
    }

    // ------------------------------------------------------------------ combining

    [Fact]
    public void Builds_or_with_an_and_bracket_and_previews_it_in_the_existing_style()
    {
        var vm = NewModEditor();
        var b = InBuilder(vm, b =>
        {
            b.SetOrCommand.Execute(null);
            AddBuiltIn(b, 2122);
            b.Select(b.Root);
            b.AddBracketsCommand.Execute(null);            // ( AND ) – selected, so the next go inside
            AddBuiltIn(b, 1742);
            AddBuiltIn(b, 1743);

            Assert.Equal("2122|(1742&1743)", b.Expression);
            Assert.Equal("2122|(1742&1743)", b.SourcePreview);
            Assert.Equal("[\"|\", 2122, [\"&\", 1742, 1743]]", b.CompiledPreview);
            Assert.Equal("{\"source\": \"2122|(1742&1743)\", \"compiled\": [\"|\", 2122, [\"&\", 1742, 1743]]}", b.SavedAsPreview);
            Assert.Equal("", b.PreviewProblem);
        });

        Assert.Equal("2122|(1742&1743)", vm.ConditionsText);
        Assert.Empty(vm.NewConditions);
        vm.AddNewCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        Assert.Equal("{\"source\": \"2122|(1742&1743)\", \"compiled\": [\"|\", 2122, [\"&\", 1742, 1743]]}",
            Db.GetPassive(vm.ModId)!.CausalityConditions);
        Assert.Equal(ConditionOrigin.BuiltIn, Assert.IsType<ConditionLeafItem>(b.Root.Children[0]).Info!.Origin);
    }

    [Fact]
    public void Move_remove_and_clear_change_the_expression()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            AddBuiltIn(b, 2122);
            AddBuiltIn(b, 1742);
            AddBuiltIn(b, 1743);
            Assert.Equal("2122&1742&1743", b.Expression);

            b.Select(b.Root.Children[2]);
            b.MoveUpCommand.Execute(null);
            Assert.Equal("2122&1743&1742", b.Expression);

            b.Select(b.Root.Children[0]);
            b.RemoveCommand.Execute(null);
            Assert.Equal("1743&1742", b.Expression);

            b.SetOrCommand.Execute(null);                  // a condition is selected: its group changes
            Assert.Equal("1743|1742", b.Expression);

            b.ClearAllCommand.Execute(null);
            Assert.Equal("", b.Expression);
            Assert.Equal("NULL (no conditions)", b.SavedAsPreview);
        });
        Assert.Equal("", vm.ConditionsText);
    }

    [Fact]
    public void Empty_brackets_are_left_out_and_a_group_of_one_is_just_that_condition()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            AddBuiltIn(b, 2122);
            b.Select(b.Root);
            b.AddBracketsCommand.Execute(null);
            Assert.Equal("2122", b.Expression);
            Assert.Contains("Empty brackets", b.PreviewProblem);

            AddBuiltIn(b, 1742);                           // a bracket of one = no bracket
            Assert.Equal("2122&1742", b.Expression);
        });
    }

    // ------------------------------------------------------------------ new conditions

    [Fact]
    public void A_new_condition_relabels_and_is_created_with_the_mods_next_condition_id()
    {
        var vm = NewModEditor();
        var mod = vm.ModId;

        var b = InBuilder(vm, b =>
        {
            b.NewTypeId = 1;                               // 1 – HP is above %
            Assert.Equal("HP Percent", b.NewValue1Label);
            Assert.False(b.NewValue2Used);
            Assert.Equal("1 – HP is above %", b.NewTypeTitle);

            AddNew(b, 1, 50);
            Assert.Equal("new1", b.Expression);
            Assert.Equal(mod.ToString(), b.SourcePreview);     // will be the mod's first condition ID
            var leaf = Assert.IsType<ConditionLeafItem>(Assert.Single(b.Root.Children));
            Assert.Equal($"new1 → will be {mod} – HP is above % (HP Percent = 50)", leaf.Info!.Text);
        });

        Assert.Equal("new1", vm.ConditionsText);
        Assert.Equal(new CausalityInput(1, 50), Assert.Single(vm.NewConditions));
        Assert.Equal($"{{\"source\": \"{mod}\", \"compiled\": {mod}}}", vm.ConditionsPreview);

        vm.AddNewCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);

        var created = Assert.Single(Db.GetModConditions(mod));
        Assert.Equal((mod, 1L, 50L, 0L, 0L), (created.Id, created.CausalityType, created.CauVal1, created.CauVal2, created.CauVal3));
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d$", created.CreatedAt);
        Assert.Equal(created.CreatedAt, created.UpdatedAt);
        Assert.Equal($"{{\"source\": \"{mod}\", \"compiled\": {mod}}}", Db.GetPassive(mod)!.CausalityConditions);

        // The form went back to the defaults; Copy to new shows the real ID, so a similar row reuses the condition.
        Assert.Equal("", vm.ConditionsText);
        Assert.Empty(vm.NewConditions);
        vm.SelectedRow = vm.Rows[0];
        vm.NewFromThisCommand.Execute(null);
        Assert.Equal(mod.ToString(), vm.ConditionsText);
        vm.AddNewCommand.Execute(null);
        Assert.Single(Db.GetModConditions(mod));
    }

    [Fact]
    public void Reusing_this_mods_condition_with_another_new_one()
    {
        var vm = NewModEditor();
        var mod = vm.ModId;
        InBuilder(vm, b => AddNew(b, 1, 50));
        vm.AddNewCommand.Execute(null);

        vm.ClearCommand.Execute(null);
        vm.ExecTimingId = 1; vm.EfficacyId = 78; vm.TargetId = 1;
        var b = InBuilder(vm, b =>
        {
            var own = Assert.Single(b.ModConditions);
            Assert.Equal(mod, own.Id);
            Assert.Equal("this mod", own.Tag);
            b.SelectedModCondition = own;
            b.AddModConditionCommand.Execute(null);

            AddNew(b, 2, 70);                              // HP is below 70%
            Assert.Equal($"{mod}&new1", b.Expression);
            Assert.Equal($"{mod}&1{mod}", b.SourcePreview);
            Assert.Contains(b.ModConditions, c => c.Id == -1);   // new ones can be reused in the same builder
        });

        vm.AddNewCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        var second = Db.GetPassive(IdAllocator.IdFor(mod, 1))!;
        Assert.Equal($"{{\"source\": \"{mod}&1{mod}\", \"compiled\": [\"&\", {mod}, 1{mod}]}}", second.CausalityConditions);
        Assert.Equal([mod, IdAllocator.IdFor(mod, 1)], Db.GetModConditions(mod).Select(c => c.Id));
        Assert.Equal(2, Db.GetModConditions(mod)[1].CausalityType);
    }

    [Fact]
    public void Unused_new_conditions_are_dropped_and_the_rest_renumbered()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            AddNew(b, 1, 50);
            AddNew(b, 2, 70);
            Assert.Equal("new1&new2", b.Expression);
            b.Select(b.Root.Children[0]);
            b.RemoveCommand.Execute(null);
            Assert.Equal("new2", b.Expression);
        });

        Assert.Equal("new1", vm.ConditionsText);
        Assert.Equal(new CausalityInput(2, 70), Assert.Single(vm.NewConditions));
    }

    [Fact]
    public void Selecting_a_new_condition_loads_it_and_update_changes_it()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            AddNew(b, 1, 50);
            b.NewTypeId = 2;
            b.NewValue1Text = "0";
            Assert.True(b.UpdateNewCommand.CanExecute(null));    // the new leaf is selected after adding

            b.Select(b.Root);
            Assert.False(b.UpdateNewCommand.CanExecute(null));
            b.Select(b.Root.Children[0]);
            Assert.Equal(1, b.NewTypeId);                         // loaded back from new1
            Assert.Equal("50", b.NewValue1Text);
            Assert.Equal("Update new1", b.UpdateNewText);

            b.NewValue1Text = "80";
            b.UpdateNewCommand.Execute(null);
        });
        Assert.Equal(new CausalityInput(1, 80), Assert.Single(vm.NewConditions));
    }

    [Fact]
    public void A_new_condition_needs_a_type_and_whole_numbers()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            b.AddNewCommand.Execute(null);
            Assert.True(b.MessageIsError);
            Assert.Contains("Choose a causality type", b.Message);

            b.NewTypeId = 1;
            b.NewValue1Text = "fifty";
            b.AddNewCommand.Execute(null);
            Assert.Contains("HP Percent must be a whole number", b.Message);
            Assert.Empty(b.Root.Children);
        });
    }

    // ------------------------------------------------------------------ built-in

    [Fact]
    public void Built_in_search_finds_plain_words_and_typed_ids()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            b.BuiltInQuery = "slot position";
            Assert.Contains(b.BuiltInResults, c => c.Id == 2122);
            Assert.All(b.BuiltInResults, c => Assert.Contains("slot position", c.Text, StringComparison.OrdinalIgnoreCase));

            b.BuiltInQuery = "2122";
            Assert.Equal(2122, b.BuiltInResults[0].Id);
            Assert.StartsWith("2122 – ", b.BuiltInNote);

            b.BuiltInQuery = "999999999";
            Assert.Contains("doesn't exist", b.BuiltInNote);
            Assert.Empty(b.BuiltInResults);
            Assert.False(b.AddBuiltInCommand.CanExecute(null));
        });
    }

    // ------------------------------------------------------------------ text mode

    [Fact]
    public void Text_mode_round_trips_with_the_tree_and_takes_pasted_json()
    {
        var vm = NewModEditor();
        InBuilder(vm, b =>
        {
            AddBuiltIn(b, 2122);
            b.IsTextMode = true;
            Assert.Equal("2122", b.Text);

            b.Text = "{\"source\": \"2122|(1742&1743)\", \"compiled\": [\"|\", 2122, [\"&\", 1742, 1743]]}";
            Assert.Equal("[\"|\", 2122, [\"&\", 1742, 1743]]", b.CompiledPreview);   // live preview in text mode
            b.IsTextMode = false;
            Assert.Equal(ConditionOp.Or, b.Root.Op);
            Assert.Equal(ConditionOp.And, Assert.IsType<ConditionGroupItem>(b.Root.Children[1]).Op);
            Assert.Equal("2122|(1742&1743)", b.Expression);

            b.IsTextMode = true;
            b.Text = "1|2&3";
            Assert.StartsWith("⚠ Mixed & and | need brackets", b.PreviewProblem);
            b.IsTextMode = false;                                  // refused: stays in text mode
            Assert.True(b.IsTextMode);
            Assert.True(b.MessageIsError);

            b.Text = "2122|new1";                                  // there are no new conditions
            b.IsTextMode = false;
            Assert.True(b.IsTextMode);
            Assert.Contains("new1 isn't one of the new conditions", b.Message);

            b.Text = "1742 | 1743";
        });
        Assert.Equal("1742|1743", vm.ConditionsText);
    }

    [Fact]
    public void Text_the_tree_cannot_show_opens_in_text_mode()
    {
        var vm = NewModEditor();
        vm.ConditionsText = "1|2&3";
        var b = InBuilder(vm, b =>
        {
            Assert.True(b.IsTextMode);
            Assert.Equal("1|2&3", b.Text);
            Assert.True(b.MessageIsError);
            b.Text = "1|(2&3)";
        });
        Assert.Equal("1|(2&3)", vm.ConditionsText);
    }

    // ------------------------------------------------------------------ the form

    [Fact]
    public void Cancel_leaves_the_form_alone()
    {
        var vm = NewModEditor();
        vm.ConditionsText = "2122";
        _dialogs.OnConditionBuilder = b =>
        {
            AddNew(b, 1, 50);
            b.CancelCommand.Execute(null);
            return false;
        };
        vm.OpenConditionBuilderCommand.Execute(null);
        Assert.Equal("2122", vm.ConditionsText);
        Assert.Empty(vm.NewConditions);
    }

    [Fact]
    public void The_builder_opens_on_the_forms_conditions_including_new_ones()
    {
        var vm = NewModEditor();
        InBuilder(vm, b => { AddBuiltIn(b, 2122); AddNew(b, 1, 50); });
        Assert.Equal("2122&new1", vm.ConditionsText);

        var again = InBuilder(vm, b =>
        {
            Assert.Equal("2122&new1", b.Expression);
            Assert.Equal(2, b.Root.Children.Count);
            Assert.Equal(ConditionOrigin.New, ((ConditionLeafItem)b.Root.Children[1]).Info!.Origin);
        });
        Assert.Equal(new CausalityInput(1, 50), Assert.Single(vm.NewConditions));
    }

    [Fact]
    public void Typing_new1_without_a_new_condition_is_refused()
    {
        var vm = NewModEditor();
        vm.ConditionsText = "2122&new1";
        Assert.Null(vm.BuildInput(out var error));
        Assert.Contains("new1 isn't defined", error);
        Assert.StartsWith("⚠", vm.ConditionsPreview);
    }

    [Fact]
    public void Editing_a_row_to_a_new_condition_creates_it_and_removes_the_unused_old_one()
    {
        var vm = NewModEditor();
        var mod = vm.ModId;
        InBuilder(vm, b => AddNew(b, 1, 50));
        vm.AddNewCommand.Execute(null);
        vm.SelectedRow = vm.Rows[0];
        Assert.Equal(mod.ToString(), vm.ConditionsText);

        InBuilder(vm, b =>
        {
            b.ClearAllCommand.Execute(null);
            AddNew(b, 2, 70);
            Assert.Equal($"1{mod}", b.SourcePreview);
        });
        Assert.True(vm.HasUnsavedRowChanges);

        vm.SaveChangesCommand.Execute(null);
        Assert.False(vm.MessageIsError, vm.Message);
        Assert.Equal($"1{mod}", vm.ConditionsText);
        Assert.False(vm.HasUnsavedRowChanges);
        var only = Assert.Single(Db.GetModConditions(mod));            // the first one is no longer used
        Assert.Equal((IdAllocator.IdFor(mod, 1), 2L, 70L), (only.Id, only.CausalityType, only.CauVal1));
    }

    [Fact]
    public void Details_panel_describes_new_this_mod_and_built_in_conditions()
    {
        var vm = NewModEditor();
        var mod = vm.ModId;
        InBuilder(vm, b => AddNew(b, 1, 50));
        vm.AddNewCommand.Execute(null);
        vm.ConditionsText = mod.ToString();                      // the form went back to the defaults
        InBuilder(vm, b => { AddBuiltIn(b, 2122); AddNew(b, 2, 70); });

        vm.FocusField(ModEditorViewModel.FieldConditions);
        var used = vm.DetailsSections.Single(s => s.Heading == "Conditions used").Text;
        Assert.Contains($"{mod} – HP is above % (HP Percent = 50)   [this mod]", used);
        Assert.Contains("2122 – ", used);
        Assert.Contains("[built-in]", used);
        Assert.Contains($"new1 → will be 1{mod} – HP is below % (HP Percent = 70)   [new]", used);
    }
}

/// <summary>What the builder shows for groups and conditions (UI polish step 8; display only).</summary>
public class ConditionBuilderDisplayTests
{
    [Fact]
    public void Groups_show_an_and_or_pill_and_say_when_they_are_brackets()
    {
        var root = new ConditionGroupItem { Op = ConditionOp.And };
        var inner = new ConditionGroupItem { Op = ConditionOp.Or };
        root.Add(inner);

        Assert.Equal("AND", root.OpText);
        Assert.False(root.IsOr);
        Assert.Equal("all of these", root.Hint);
        Assert.Equal("OR", inner.OpText);
        Assert.True(inner.IsOr);
        Assert.Contains("brackets", inner.Hint);

        var changed = new List<string?>();
        inner.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        inner.Op = ConditionOp.And;
        Assert.Contains(nameof(ConditionGroupItem.OpText), changed);
        Assert.Contains(nameof(ConditionGroupItem.IsOr), changed);
        Assert.Contains(nameof(ConditionGroupItem.Hint), changed);
    }

    [Fact]
    public void Conditions_are_labelled_with_where_they_come_from()
    {
        Assert.Equal("New", new ConditionInfo(1, ConditionOrigin.New, "new1 – x", "new").OriginLabel);
        Assert.Equal("This mod", new ConditionInfo(1, ConditionOrigin.ThisMod, "x", "this mod").OriginLabel);
        Assert.Equal("Built-in", new ConditionInfo(1, ConditionOrigin.BuiltIn, "x", "built-in").OriginLabel);
        Assert.Equal("Patches DB", new ConditionInfo(1, ConditionOrigin.PatchesDb, "x", "patches DB").OriginLabel);
        Assert.Equal("Missing", new ConditionInfo(1, ConditionOrigin.Missing, "⚠ x", "missing").OriginLabel);

        // A built-in changed by the patches DB keeps its warning, shown under the words.
        var changed = new ConditionInfo(1, ConditionOrigin.BuiltIn, "x", "⚠ built-in, changed by the patches DB – the game's is: y");
        Assert.StartsWith("⚠ built-in, changed", changed.Warning);
        Assert.True(changed.IsWarning);
        Assert.Equal("", new ConditionInfo(1, ConditionOrigin.BuiltIn, "x", "built-in").Warning);
    }
}
