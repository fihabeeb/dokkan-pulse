using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

/// <summary>The category value kinds table (3.0.2), no DB needed.</summary>
public class CausalityValueKindTests
{
    [Fact]
    public void Category_values_of_34_45_and_67()
    {
        Assert.Equal(CausalityValueKind.Category, CausalityValueKinds.KindOf(34, 2));
        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(34, 1));
        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(34, 3));
        Assert.Equal(CausalityValueKind.Category, CausalityValueKinds.KindOf(45, 2, 2, 9, 45));
        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(45, 3, 2, 9, 45));

        // 67: cau_val2 is a category only when cau_val1 = 0 (1 = name set, 2 = element bitset).
        Assert.Equal(CausalityValueKind.Category, CausalityValueKinds.KindOf(67, 2, 0, 26));
        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(67, 2, 1, 26));
        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(67, 2, 2, 64));
        Assert.True(CausalityValueKinds.CanBe(67, 2, CausalityValueKind.Category));

        Assert.Equal(CausalityValueKind.Number, CausalityValueKinds.KindOf(1, 1, 50));
        Assert.Equal([34L, 45, 67], CausalityValueKinds.TypesWith(CausalityValueKind.Category));
        Assert.Equal("Category ID – the category the cards must have", CausalityValueKinds.Explain(CausalityValueKind.Category));
    }
}

/// <summary>
/// 3.0.2 – category list in the condition builder, and the base / forms sharing their own conditions. Always on a copy
/// of the patches DB; the game DB is only read.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class Version302Tests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly GameDbFixture _game;

    public Version302Tests(GameDbFixture game)
    {
        _game = game;
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;
    private GameReference Game => _services.Game!;

    // ------------------------------------------------------------------ helpers

    private long FreeMod(long start = 123_457)
    {
        var blocked = Db.BlockedModIds();
        for (var m = start; m < 400_000; m += 37)
        {
            var f1 = IdAllocator.FirstFormSuggestion(m, null);
            if (IdAllocator.IsValidFormId(f1) && f1 + 3 * IdAllocator.FormStep <= IdAllocator.MaxFormId && !blocked.Contains(m) &&
                Enumerable.Range(0, 4).All(k => !blocked.Contains(f1 + k * IdAllocator.FormStep)))
                return m;
        }
        throw new InvalidOperationException("No free test mod ID.");
    }

    /// <summary>A base mod with cards and <paramref name="forms"/> forms.</summary>
    private (long Mod, List<long> Forms) ModWithForms(int forms = 2)
    {
        var m = FreeMod();
        Db.CreateMod(m, "Gogeta", "Base", "");
        Db.CreateCards(m, CardRarity.Lr, 13, 823, "Gogeta", "Gogeta");
        var list = new List<long>();
        for (var i = 0; i < forms; i++)
        {
            var f = Db.SuggestFormId(m);
            Db.AddForm(m, f, $"Form {i + 1}", m, $"Form {i + 1} passive", "");
            list.Add(f);
        }
        return (m, list);
    }

    private static PassiveInput Guard(ConditionNode? conditions) =>
        new() { ExecTimingType = 1, EfficacyType = 78, TargetType = 1, CalcOption = 2, Conditions = conditions };

    private List<T> Mine<T>(string sql, Func<SqliteDataReader, T> read)
    {
        using var conn = new SqliteConnection($"Data Source={Db.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    private void Execute(string sql)
    {
        using var conn = new SqliteConnection($"Data Source={Db.Path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private bool ConditionExists(long id) => Mine($"SELECT count(*) FROM skill_causalities WHERE id = {id}", r => r.GetInt64(0)).Single() > 0;

    private ConditionBuilderViewModel Builder(long modId) => new(_services, modId, "", []);

    // ================================================================== A. categories

    [Fact]
    public void Official_34_45_67_conditions_are_described_with_category_names()
    {
        // 1206: 34, deck, category 1 (Fusion), 1 card.
        Assert.Equal((34L, 0L, 1L, 1L), Get(1206));
        Assert.Equal("1206 – 1+ \"Fusion\" (1) category allies in the deck", Game.Describe(Game.GetCausality(1206)!));

        // 694: 45, target 2, category 9 (Majin Buu Saga), set relation 45 (not a category).
        Assert.Equal((45L, 2L, 9L, 45L), Get(694));
        var t45 = Game.Describe(Game.GetCausality(694)!);
        Assert.Contains("= 9 \"Majin Buu Saga\"", t45);
        Assert.DoesNotContain(GameReference.NotOfficialCategory, t45);

        // 67 with 0: category 26 (Time Travelers); with 2: 64 is an element bitset, not category 64.
        Assert.Equal((67L, 0L, 26L, 0L), Get(3691));
        Assert.Contains("26 \"Time Travelers\"", Game.Describe(Game.GetCausality(3691)!));
        Assert.Equal((67L, 2L, 64L, 0L), Get(3693));
        var bitset = Game.Describe(Game.GetCausality(3693)!);
        Assert.DoesNotContain("Corroded Body and Mind", bitset);
        Assert.DoesNotContain(GameReference.NotOfficialCategory, bitset);

        // A number that isn't an official category is labelled; without a category list it's just the number.
        var custom = new SkillCausality(5, 34, 2, 7777, 3, "", "");
        Assert.Equal("5 – 3+ category 7777 (not an official category) allies attacking this turn",
            GameReference.DescribeCausality(custom, _game.Codes, Game.CategoryName));
        Assert.Equal("5 – 3+ category 7777 allies attacking this turn", GameReference.DescribeCausality(custom, _game.Codes));
        Assert.Contains("= 69420 (not an official category)",
            GameReference.DescribeCausality(new SkillCausality(6, 67, 0, 69420, 0, "", ""), _game.Codes, Game.CategoryName));

        (long, long, long, long) Get(long id) => Game.GetCausality(id) is { } c ? (c.CausalityType, c.CauVal1, c.CauVal2, c.CauVal3) : default;
    }

    [Fact]
    public void Built_in_search_matches_category_names()
    {
        var fusion = Game.SearchCausalities("Fusion", 2000);
        Assert.Contains(fusion, c => c.Id == 1206);
        var fusion34 = fusion.Where(c => c.CausalityType == 34 && c.CauVal2 == 1).Select(c => c.Id).ToList();
        var all34 = Game.Causalities.Where(c => c.CausalityType == 34 && c.CauVal2 == 1).Select(c => c.Id).Order().ToList();
        Assert.Equal(all34, fusion34.Order());

        var b = Builder(ModWithForms(0).Mod);
        b.BuiltInQuery = "Fusion";
        Assert.Contains(b.BuiltInResults, i => i.Id == 1206 && i.Text.Contains("\"Fusion\""));
    }

    [Fact]
    public void The_picker_shows_and_saves_the_category_in_cau_val2()
    {
        var b = Builder(ModWithForms(0).Mod);
        Assert.False(b.NewValue2IsCategory);
        b.NewTypeId = 34;
        Assert.True(b.NewValue2IsCategory);
        Assert.False(b.NewValue1IsCategory);
        Assert.False(b.NewValue3IsCategory);
        Assert.NotNull(b.Categories);
        Assert.Equal("Fusion", b.Categories!.FindItem(1)!.Display.Split(" – ")[1]);
        Assert.Equal("(not an official category)", b.Categories.MissingText);

        b.NewValue1Text = "2";
        b.NewValue2CategoryId = 1;                                 // the picker
        b.NewValue3Text = "3";
        Assert.Equal("1", b.NewValue2Text);
        Assert.Equal("\"Fusion\"", b.NewValue2CategoryText);
        Assert.Contains("Category ID – the category the cards must have", b.NewTypeDetails);
        Assert.Contains("Chosen: 1 – \"Fusion\"", b.NewTypeDetails);
        b.AddNewCommand.Execute(null);
        var leaf = Assert.Single(b.ModConditions, c => c.Id == -1);
        Assert.Contains("3+ \"Fusion\" (1) category allies attacking this turn", leaf.Text);

        // 67 switches between picker and plain number with cau_val1.
        b.NewTypeId = 67;
        b.NewValue1Text = "0";
        Assert.True(b.NewValue2IsCategory);
        b.NewValue1Text = "1";
        Assert.False(b.NewValue2IsCategory);
        b.NewValue1Text = "2";
        Assert.False(b.NewValue2IsCategory);
        Assert.DoesNotContain("Category ID – the category the cards must have", b.NewTypeDetails);
    }

    [Fact]
    public void An_unknown_category_number_is_kept_and_labelled_and_saved()
    {
        var (m, _) = ModWithForms(0);
        var b = Builder(m);
        b.NewTypeId = 45;
        b.NewValue1Text = "2";
        b.NewValue2Text = "7777";
        b.NewValue3Text = "45";
        Assert.Equal(7777, b.NewValue2CategoryId);
        Assert.Equal("not an official category", b.NewValue2CategoryText);
        b.AddNewCommand.Execute(null);
        b.OkCommand.Execute(null);
        var result = b.Result!;

        var row = Db.AddPassive(m, Guard(ConditionExpression.ParseEditable(result.Text)), result.NewConditions);
        Assert.Equal($"{{\"source\": \"{m}\", \"compiled\": {m}}}", row.CausalityConditions);
        var saved = Assert.Single(Db.GetModConditions(m));
        Assert.Equal((45L, 2L, 7777L, 45L), (saved.CausalityType, saved.CauVal1, saved.CauVal2, saved.CauVal3));

        // The passive table's tooltip and the details show the label.
        var editor = new ModEditorViewModel(_services, _dialogs, m, () => { });
        var item = Assert.Single(editor.Rows);
        Assert.Contains("= 7777 (not an official category)", item.ConditionsTip);
    }

    [Fact]
    public void The_categories_list_fills_the_focused_category_field_and_copies_ids()
    {
        var b = Builder(ModWithForms(0).Mod);
        var copied = new List<string>();
        var list = new CategoryListViewModel(b.Categories!.Categories, b.UseCategory, copied.Add);
        Assert.True(list.CanUse);
        Assert.Equal(99, list.Items.Count);
        list.Query = "fusion";
        Assert.Contains(list.Items, c => c.Id == 1);
        list.Query = "26";
        Assert.Equal(26, list.Items[0].Id);

        // No category value yet (type 1): nothing is filled.
        b.NewTypeId = 1;
        list.Selected = list.Items[0];
        list.UseCommand.Execute(null);
        Assert.True(list.MessageIsError);
        Assert.Equal("0", b.NewValue2Text);

        b.NewTypeId = 34;
        b.FocusedCategoryField = 2;
        list.UseCommand.Execute(null);
        Assert.False(list.MessageIsError, list.Message);
        Assert.Equal("26", b.NewValue2Text);
        Assert.Equal("\"Time Travelers\"", b.NewValue2CategoryText);

        list.CopyIdCommand.Execute(null);
        Assert.Equal(["26"], copied);

        // The Codes screen's read-only view of the same list.
        var codes = new CodesViewModel(_services, _dialogs, () => { });
        var choice = Assert.Single(codes.Lists, l => l.IsCategories);
        Assert.False(choice.IsBattleParams);
        codes.SelectedList = choice;
        Assert.True(codes.IsCategories);
        Assert.False(codes.IsCodeList);
        Assert.False(codes.CategoryList.CanUse);
        Assert.Equal(99, codes.CategoryList.Items.Count);
        Assert.Contains("card_categories", codes.FilePath);
    }

    // ================================================================== B. forms' own conditions

    [Fact]
    public void This_mods_tab_lists_the_base_and_every_form_grouped_with_the_edited_one_first()
    {
        var (m, forms) = ModWithForms(2);
        var (f1, f2) = (forms[0], forms[1]);
        Db.AddPassive(m, Guard(Ref(-1)), [new CausalityInput(1, 50)]);              // base condition m
        Db.AddPassive(f1, Guard(Ref(-1)), [new CausalityInput(2, 70)]);             // form 1 condition f1
        Db.AddPassive(f2, Guard(Ref(-1)), [new CausalityInput(34, 2, 1, 3)]);       // form 2 condition f2 (Fusion)

        var b = Builder(f1);
        var groups = b.ModConditions.Select(c => c.Group).Distinct().ToList();
        Assert.Equal([$"Form 1 – Form 1 {f1} (this one)", $"Base {m}", $"Form 2 – Form 2 {f2}"], groups);
        var own = Assert.Single(b.ModConditions, c => c.Id == f1);
        Assert.Equal("this mod", own.Tag);
        Assert.Equal($"Used by form {f1} (passive {f1})", own.Uses);
        var baseOne = Assert.Single(b.ModConditions, c => c.Id == m);
        Assert.Equal(ConditionOrigin.ThisMod, baseOne.Origin);
        Assert.Equal($"base {m}", baseOne.Tag);
        Assert.Equal($"Used by the base {m} (passive {m})", baseOne.Uses);
        var other = Assert.Single(b.ModConditions, c => c.Id == f2);
        Assert.Equal($"form {f2}", other.Tag);
        Assert.Contains("\"Fusion\"", other.Text);                                   // with category names

        // A new one in the builder is listed under the form being edited.
        b.NewTypeId = 1;
        b.NewValue1Text = "30";
        b.AddNewCommand.Execute(null);
        Assert.Equal(groups[0], Assert.Single(b.ModConditions, c => c.Id == -1).Group);

        // The base (Leader Skill tab works with the base ID) sees the forms too, base first.
        var fromBase = Builder(m);
        Assert.Equal([$"Base {m} (this one)", $"Form 1 – Form 1 {f1}", $"Form 2 – Form 2 {f2}"],
            fromBase.ModConditions.Select(c => c.Group).Distinct());
    }

    [Fact]
    public void A_form_uses_the_bases_and_another_forms_condition_by_id_without_a_copy()
    {
        var (m, forms) = ModWithForms(2);
        var (f1, f2) = (forms[0], forms[1]);
        Db.AddPassive(m, Guard(Ref(-1)), [new CausalityInput(1, 50)]);
        Db.AddPassive(f2, Guard(Ref(-1)), [new CausalityInput(2, 70)]);
        var before = Mine("SELECT count(*) FROM skill_causalities", r => r.GetInt64(0)).Single();

        // Picked in the builder from This mod's tab: just the ID.
        var b = Builder(f1);
        b.SelectedModCondition = b.ModConditions.Single(c => c.Id == m);
        b.AddModConditionCommand.Execute(null);
        b.SelectedModCondition = b.ModConditions.Single(c => c.Id == f2);
        b.AddModConditionCommand.Execute(null);
        Assert.Equal($"{m}&{f2}", b.Expression);
        b.OkCommand.Execute(null);
        Assert.Empty(b.Result!.NewConditions);

        var row = Db.AddPassive(f1, Guard(ConditionExpression.ParseEditable(b.Result.Text)), b.Result.NewConditions);
        Assert.Equal($"{{\"source\": \"{m}&{f2}\", \"compiled\": [\"&\", {m}, {f2}]}}", row.CausalityConditions);
        Assert.Equal(before, Mine("SELECT count(*) FROM skill_causalities", r => r.GetInt64(0)).Single());  // nothing copied
        Assert.Empty(Db.GetModConditions(f1));                                       // still owned by the base / form 2

        // The leader skill (base) can use a form's condition too.
        Db.CreateLeaderSkillSet(m, "Leader", "");
        var leader = Db.AddLeaderSkill(m, new LeaderSkillInput { ExecTimingType = 1, TargetType = 1, EfficacyType = 1, CalcOption = 2,
            EfficacyValues = "[3,0,0]", Conditions = Ref(f2) });
        Assert.Contains(f2.ToString(CultureInfo.InvariantCulture), leader.CausalityConditions);
    }

    [Fact]
    public void Cleanup_keeps_a_condition_another_owner_uses_and_removes_it_when_nobody_does()
    {
        var (m, forms) = ModWithForms(1);
        var f = forms[0];
        var baseRow = Db.AddPassive(m, Guard(Ref(-1)), [new CausalityInput(1, 50)]);   // condition m
        var formRow = Db.AddPassive(f, Guard(Ref(m)));                                  // the form uses the base's

        Db.DeletePassive(baseRow.Id);                                                    // the base's last own use
        Assert.True(ConditionExists(m));                                                 // kept: the form uses it

        Db.DeletePassive(formRow.Id);                                                    // nobody uses it any more
        Assert.False(ConditionExists(m));                                                // the whole mod's cleanup removed it

        // A form's own condition used by the base survives the form's row going.
        var formOwn = Db.AddPassive(f, Guard(Ref(-1)), [new CausalityInput(2, 70)]);     // condition f
        var baseUses = Db.AddPassive(m, Guard(Ref(f)));
        Db.DeletePassive(formOwn.Id);
        Assert.True(ConditionExists(f));
        Db.DeletePassive(baseUses.Id);
        Assert.False(ConditionExists(f));
    }

    [Fact]
    public void Delete_form_keeps_its_condition_used_by_the_base_and_says_so()
    {
        var (m, forms) = ModWithForms(1);
        var f = forms[0];
        Db.AddPassive(f, Guard(Ref(-1)), [new CausalityInput(1, 50)]);                  // condition f, owned by the form
        var unused = Db.AddPassive(f, Guard(Ref(-1)), [new CausalityInput(2, 70)]);     // condition 1f, only the form
        var baseRow = Db.AddPassive(m, Guard(Ref(f)));                                   // the base uses the form's

        var plan = Db.PlanFormDeletion(f);
        Assert.Equal([f], plan.All.KeptConditions);
        Assert.Contains(("skill_causalities", IdAllocator.IdFor(f, 1)), plan.All.Rows);

        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(f);
        var editor = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        _dialogs.ConfirmAnswer = true;
        editor.DeleteFormCommand.Execute(null);
        var question = _dialogs.Confirms.Last(c => c.StartsWith("Delete form", StringComparison.Ordinal));
        Assert.Contains($"Kept: condition {f}, still used by the base {m} (passive {baseRow.Id}).", question);

        Assert.True(ConditionExists(f));                                                 // kept, used by the base
        Assert.False(ConditionExists(IdAllocator.IdFor(f, 1)));
        Assert.Null(Db.GetPassive(unused.Id));
        Assert.Equal($"{{\"source\": \"{f}\", \"compiled\": {f}}}", Db.GetPassive(baseRow.Id)!.CausalityConditions);
    }

    [Fact]
    public void Copying_with_forms_repoints_conditions_owned_by_another_character_of_the_copy()
    {
        // On the test copy: 449966 (form of 149966) uses a condition of 149966, and 149966 uses 449966's own one.
        Assert.False(ConditionExists(9149966));
        Execute("INSERT INTO skill_causalities (id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at) " +
                "VALUES (9149966, 1, 50, 0, 0, '2026-01-01', '2026-01-01')");
        Execute("UPDATE passive_skills SET causality_conditions = '{\"source\": \"9149966\", \"compiled\": 9149966}' WHERE id = 100449966");
        Execute("UPDATE passive_skills SET causality_conditions = '{\"source\": \"449966&2122\", \"compiled\": [\"&\", 449966, 2122]}' WHERE id = 100149966");
        var source449966 = Db.FindCondition(449966)!;

        var m = FreeMod();
        var ids = Db.SuggestChainFormIds(m, rootIsForm: false, 1);
        var f = ids[0];
        Db.CreateModFromCopy(m, "", "Gogeta", "", CopySource.Mine, 1499660, ids);

        // The form's copied row points to the base copy's condition (m's scheme), with 9149966's values.
        var formIds = ConditionIdsOfPassives(f);
        var fromBase = Assert.Single(formIds, id => IdAllocator.BelongsTo(id, m));
        var c1 = Db.FindCondition(fromBase)!;
        Assert.Equal((1L, 50L, 0L, 0L), (c1.CausalityType, c1.CauVal1, c1.CauVal2, c1.CauVal3));
        Assert.DoesNotContain(formIds, id => IdAllocator.BelongsTo(id, f) && Db.FindCondition(id) is { CausalityType: 1, CauVal1: 50 });

        // The base's copied row points to the form copy's condition (f's scheme), with 449966's values; the built-in stays.
        var baseIds = ConditionIdsOfPassives(m);
        Assert.Contains(2122L, baseIds);
        var fromForm = Assert.Single(baseIds, id => IdAllocator.BelongsTo(id, f));
        var c2 = Db.FindCondition(fromForm)!;
        Assert.Equal((source449966.CausalityType, source449966.CauVal1, source449966.CauVal2, source449966.CauVal3),
            (c2.CausalityType, c2.CauVal1, c2.CauVal2, c2.CauVal3));

        // Every condition the copy uses exists, and the source's are unchanged.
        Assert.All(formIds.Concat(baseIds), id => Assert.NotNull(Db.FindCondition(id)));
        Assert.Equal("{\"source\": \"9149966\", \"compiled\": 9149966}", Db.GetPassive(100449966)!.CausalityConditions);

        List<long> ConditionIdsOfPassives(long owner) =>
            Mine($"SELECT p.causality_conditions FROM passive_skills p JOIN passive_skill_set_relations r ON r.passive_skill_id = p.id " +
                 $"WHERE r.passive_skill_set_id = {owner} AND p.causality_conditions IS NOT NULL", r => r.GetString(0))
                .SelectMany(t => ConditionExpression.FromColumnValue(t)!.Ids()).Distinct().ToList();
    }

    [Fact]
    public void Copying_without_forms_still_recreates_conditions_as_the_copys_own()
    {
        Execute("INSERT INTO skill_causalities (id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at) " +
                "VALUES (9149966, 1, 50, 0, 0, '2026-01-01', '2026-01-01')");
        Execute("UPDATE passive_skills SET causality_conditions = '{\"source\": \"9149966\", \"compiled\": 9149966}' WHERE id = 100449966");

        var m = FreeMod();
        Db.CreateModFromCopy(m, "", "SSB", "", CopySource.Mine, 4499660);
        var used = Mine($"SELECT p.causality_conditions FROM passive_skills p JOIN passive_skill_set_relations r ON r.passive_skill_id = p.id " +
                        $"WHERE r.passive_skill_set_id = {m} AND p.causality_conditions IS NOT NULL", r => r.GetString(0))
            .SelectMany(t => ConditionExpression.FromColumnValue(t)!.Ids()).Distinct().ToList();
        Assert.DoesNotContain(9149966L, used);                                           // 149966 isn't in this copy: re-created
        Assert.Contains(used, id => IdAllocator.BelongsTo(id, m) && Db.FindCondition(id) is { CausalityType: 1, CauVal1: 50 });
        Assert.Contains(2005L, used);                                                    // built-ins keep their IDs
    }
}
