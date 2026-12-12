using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>V2.3: card_card_categories for both cards, on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class CategoryDbTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;
    private const string Now = "2026-11-30 17:09:00";

    /// <summary>Mod 154976's 18 categories, in its order (all official).</summary>
    private static readonly long[] Eighteen = [66, 22, 8, 17, 6, 30, 65, 67, 39, 77, 79, 80, 81, 83, 87, 89, 88, 91];

    public void Dispose() => _env.Dispose();

    private long NewModWithCards()
    {
        var id = Db.SuggestFreeModId(123456);
        Db.CreateMod(id, $"Category test {id}", $"Category test {id}", "");
        Db.CreateCards(id, CardRarity.Tur, 13, 823, "Goku", "Goku");
        return id;
    }

    private List<(long Id, long Card, long Cat, long Num)> Rows(long modId)
    {
        using var conn = _env.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, card_id, card_category_id, num FROM card_card_categories WHERE card_id IN ($a, $b) ORDER BY card_id, num";
        cmd.Parameters.AddWithValue("$a", modId * 10);
        cmd.Parameters.AddWithValue("$b", modId * 10 + 1);
        using var r = cmd.ExecuteReader();
        var rows = new List<(long, long, long, long)>();
        while (r.Read()) rows.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)));
        return rows;
    }

    private static long Id(int index, long modId) => index == 0 ? modId : long.Parse($"{index}{modId}");

    /// <summary>Exactly mod 154976's layout: 0 card rows 0…n-1, 1 card rows n…2n-1, num 1…n each.</summary>
    private void AssertLayout(long modId, IReadOnlyList<long> categories)
    {
        var n = categories.Count;
        var expected = Enumerable.Range(0, 2 * n)
            .Select(i => (Id: Id(i, modId), Card: modId * 10 + (i < n ? 0 : 1), Cat: categories[i % n], Num: (long)(i % n) + 1))
            .ToList();
        Assert.Equal(expected, Rows(modId));
    }

    [Fact]
    public void Eighteen_categories_give_36_rows_laid_out_like_mod_154976()
    {
        var mod = NewModWithCards();
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;

        Assert.True(Db.SetCategories(mod, Eighteen));

        var rows = Rows(mod);
        Assert.Equal(36, rows.Count);
        AssertLayout(mod, Eighteen);
        Assert.Equal(mod, rows[0].Id);
        Assert.Equal(Id(17, mod), rows[17].Id);
        Assert.Equal(Id(18, mod), rows[18].Id);
        Assert.Equal(Id(35, mod), rows[35].Id);
        Assert.Equal(backups + 1, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);     // one save
        Assert.Equal(36, _env.Count($"SELECT count(*) FROM card_card_categories WHERE card_id IN ({mod * 10}, {mod * 10 + 1}) AND created_at = '{Now}' AND updated_at = '{Now}'"));

        // Same layout as the hand-made mod 154976 (same categories, same order, same ID pattern)
        var reference = Db.GetCategories(154976);
        Assert.Equal(Eighteen, reference.Base);
        Assert.Equal(Eighteen, reference.Awakened);
        Assert.Equal(Enumerable.Range(0, 36).Select(i => Id(i, 154976)), reference.Rows.Select(r => r.Id));
    }

    [Fact]
    public void Reorder_and_remove_keep_num_1_to_n_and_leave_other_cards_alone()
    {
        var mod = NewModWithCards();
        Db.SetCategories(mod, Eighteen);
        var others = _env.Count($"SELECT count(*) FROM card_card_categories WHERE card_id NOT IN ({mod * 10}, {mod * 10 + 1})");
        var othersSum = _env.Scalar($"SELECT total(id) + total(card_category_id) + total(num) FROM card_card_categories WHERE card_id NOT IN ({mod * 10}, {mod * 10 + 1})");

        // reorder: last to first
        var reordered = Eighteen.Skip(17).Concat(Eighteen.Take(17)).ToList();
        Assert.True(Db.SetCategories(mod, reordered));
        AssertLayout(mod, reordered);

        // remove three
        var fewer = reordered.Where(x => x is not (22 or 80 or 91)).ToList();
        Assert.True(Db.SetCategories(mod, fewer));
        AssertLayout(mod, fewer);
        Assert.Equal(30, Rows(mod).Count);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_card_categories WHERE id IN ({Id(30, mod)}, {Id(35, mod)})"));   // old rows gone

        // empty list removes all of the mod's rows
        Assert.True(Db.SetCategories(mod, []));
        Assert.Empty(Rows(mod));

        Assert.Equal(others, _env.Count($"SELECT count(*) FROM card_card_categories WHERE card_id NOT IN ({mod * 10}, {mod * 10 + 1})"));
        Assert.Equal(othersSum, _env.Scalar($"SELECT total(id) + total(card_category_id) + total(num) FROM card_card_categories WHERE card_id NOT IN ({mod * 10}, {mod * 10 + 1})"));
    }

    [Fact]
    public void Unchanged_list_writes_nothing()
    {
        var mod = NewModWithCards();
        Db.SetCategories(mod, [66, 22, 8]);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;
        Assert.False(Db.SetCategories(mod, [66, 22, 8]));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);
    }

    [Fact]
    public void A_clashing_row_id_is_refused_and_nothing_changes()
    {
        var mod = NewModWithCards();
        Db.SetCategories(mod, [66, 22]);
        // someone else's row (another card) already has the ID this mod's row 5 would get
        using (var conn = _env.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"INSERT INTO card_card_categories (id, card_id, card_category_id, num, created_at, updated_at) VALUES ({Id(5, mod)}, 1549760, 7777, 99, '{Now}', '{Now}')";
            cmd.ExecuteNonQuery();
        }
        var before = Rows(mod);
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;

        var ex = Assert.Throws<PatchDbException>(() => Db.SetCategories(mod, [66, 22, 8]));     // needs rows 0…5
        Assert.Contains($"{Id(5, mod)} (patches DB)", ex.Message);
        Assert.Equal(before, Rows(mod));
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM card_card_categories WHERE id = {Id(5, mod)} AND card_id = 1549760"));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);

        Assert.True(Db.SetCategories(mod, [8, 66]));     // two categories need rows 0…3 only: fine
        AssertLayout(mod, [8, 66]);
    }

    [Fact]
    public void Only_official_categories_no_duplicates_and_cards_required()
    {
        var mod = NewModWithCards();
        Assert.Contains("isn't an official category", Assert.Throws<PatchDbException>(() => Db.SetCategories(mod, [66, 7777])).Message);
        Assert.Contains("more than once", Assert.Throws<PatchDbException>(() => Db.SetCategories(mod, [66, 22, 66])).Message);
        Assert.Empty(Rows(mod));

        var noCards = Db.SuggestFreeModId(mod + 1);
        Db.CreateMod(noCards, "No cards", "No cards", "");
        Assert.Contains("Create the cards first", Assert.Throws<PatchDbException>(() => Db.SetCategories(noCards, [66])).Message);
    }

    [Fact]
    public void Row_ids_follow_the_prefix_scheme_across_both_cards()
    {
        Assert.Equal([154976L, 1154976, 2154976, 3154976], PatchDb.CategoryRowIds(154976, 2));
        Assert.Equal(35154976L, PatchDb.CategoryRowIds(154976, 18)[^1]);
    }
}

/// <summary>The Categories tab (view model).</summary>
[Collection(GameDbCollection.Name)]
public sealed class CategoriesTabTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public CategoriesTabTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private ModEditorViewModel NewModEditor(Action? back = null)
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Categories Tab Test";
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, back ?? (() => { }));
    }

    private static void CreateCards(ModEditorViewModel editor)
    {
        var card = editor.Card;
        card.NewElementId = 13;
        card.NewCharacterId = 823;
        card.NewName = "Goku (Ultra Instinct)";
        card.CreateCardsCommand.Execute(null);
        Assert.True(card.HasCards, card.Message);
    }

    private static void Add(CategoriesEditorViewModel tab, long id)
    {
        tab.NewCategoryId = id;
        tab.AddCommand.Execute(null);
    }

    [Fact]
    public void Tabs_are_card_categories_passive_and_categories_need_the_cards()
    {
        var editor = NewModEditor();
        Assert.Equal(ModEditorViewModel.PassiveTab, editor.SelectedTab);
        Assert.Equal((0, 1), (ModEditorViewModel.CardTab, ModEditorViewModel.CategoriesTab));     // Leader Skill and Passive follow

        var tab = editor.Categories;
        Assert.True(tab.HasNoCards);
        Assert.False(tab.SaveCommand.CanExecute(null));
        editor.SelectedTab = ModEditorViewModel.CategoriesTab;
        tab.GoToCardTabCommand.Execute(null);
        Assert.Equal(ModEditorViewModel.CardTab, editor.SelectedTab);

        CreateCards(editor);
        Assert.True(tab.HasCards);                     // follows the Card tab
    }

    [Fact]
    public void Add_reorder_remove_and_save_write_both_cards()
    {
        var editor = NewModEditor();
        CreateCards(editor);
        var tab = editor.Categories;

        Add(tab, 66);
        Add(tab, 22);
        Add(tab, 8);
        Add(tab, 22);                                  // duplicate
        Assert.True(tab.MessageIsError);
        Add(tab, 7777);                                // not official
        Assert.True(tab.MessageIsError);
        Assert.Equal([66L, 22, 8], tab.Items.Select(x => x.Id));
        Assert.Equal("66 – Miraculous Awakening", tab.Items[0].Display);
        Assert.True(tab.HasUnsavedChanges);

        tab.MoveUpCommand.Execute(tab.Items[2]);       // 66, 8, 22
        Assert.False(tab.MoveUpCommand.CanExecute(tab.Items[0]));
        Assert.False(tab.MoveDownCommand.CanExecute(tab.Items[2]));
        tab.MoveDownCommand.Execute(tab.Items[0]);     // 8, 66, 22
        Assert.Equal([8L, 66, 22], tab.Items.Select(x => x.Id));
        Assert.Equal([1, 2, 3], tab.Items.Select(x => x.Num));

        tab.SaveCommand.Execute(null);
        Assert.False(tab.MessageIsError, tab.Message);
        Assert.Equal("Saved 3 categories to both cards.", tab.Message);
        var stored = _services.Db!.GetCategories(editor.ModId);
        Assert.Equal([8L, 66, 22], stored.Base);
        Assert.Equal([8L, 66, 22], stored.Awakened);
        Assert.False(tab.HasUnsavedChanges);

        tab.RemoveCommand.Execute(tab.Items[1]);
        tab.MoveTo(tab.Items[1], 0);                   // drag 22 to the top
        Assert.Equal([22L, 8], tab.Items.Select(x => x.Id));
        Assert.Equal([1, 2], tab.Items.Select(x => x.Num));
        tab.SaveCommand.Execute(null);
        Assert.Equal([22L, 8], _services.Db.GetCategories(editor.ModId).Awakened);

        tab.SaveCommand.Execute(null);
        Assert.Equal("No changes to save.", tab.Message);
    }

    [Fact]
    public void Leaving_with_unsaved_categories_asks_and_revert_restores()
    {
        var left = false;
        var editor = NewModEditor(() => left = true);
        CreateCards(editor);
        var tab = editor.Categories;
        Add(tab, 66);

        _dialogs.ConfirmAnswer = false;
        editor.BackCommand.Execute(null);
        Assert.False(left);
        Assert.Contains("Categories tab", _dialogs.Confirms[^1]);

        tab.RevertCommand.Execute(null);
        Assert.Empty(tab.Items);
        editor.BackCommand.Execute(null);
        Assert.True(left);
    }
}
