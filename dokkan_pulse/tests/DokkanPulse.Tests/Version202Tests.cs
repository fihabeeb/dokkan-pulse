using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using DokkanPulse.App.Controls;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.App.Views;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>2.0.2 – Leader Skill tab defaults and the efficacy → calc_option pairs.</summary>
[Collection(GameDbCollection.Name)]
public sealed class LeaderDefaultsTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public LeaderDefaultsTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private (ModEditorViewModel Editor, LeaderSkillEditorViewModel Leader) NewLeader()
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Leader Defaults Test";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
        var leader = editor.Leader;
        leader.SetName = "Test Leader";
        leader.SetDescription = "Ki +3";
        leader.CreateSetCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        return (editor, leader);
    }

    private static void AssertDefaults(LeaderSkillEditorViewModel leader)
    {
        Assert.Null(leader.EditingId);
        Assert.Equal((1L, 2L, 0L, 5L, 0L), (leader.ExecTimingId, leader.TargetId, leader.SubTargetId, leader.EfficacyId, leader.CalcOptionId));
        Assert.Equal(("0", "0", "0"), (leader.Value1Text, leader.Value2Text, leader.Value3Text));
        Assert.False(leader.RawValues);
        Assert.Equal("[0,0,0]", leader.ValuesToSave);
        Assert.Equal("", leader.ConditionsText);
    }

    [Fact]
    public void A_new_leader_row_starts_with_the_defaults()
    {
        var (_, leader) = NewLeader();
        AssertDefaults(leader);
        Assert.Equal("Ki", leader.Value1Label);                    // efficacy 5's labels are shown straight away
        Assert.True(leader.IsUntouchedNewRow);
    }

    [Fact]
    public void Clear_and_adding_a_row_go_back_to_the_defaults()
    {
        var (editor, leader) = NewLeader();
        leader.TargetId = 1;
        leader.EfficacyId = 104;
        leader.Value1Text = "250";
        leader.SubTargetId = 329;
        leader.ClearCommand.Execute(null);
        AssertDefaults(leader);

        leader.EfficacyId = 104;
        leader.Value1Text = "250";
        leader.Value2Text = "220";
        leader.Value3Text = "220";
        leader.AddNewCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        AssertDefaults(leader);
        var row = Assert.Single(_services.Db!.GetLeaderSkills(editor.ModId));
        Assert.Equal((104L, 2L, 2L, "[250,220,220]"), (row.EfficacyType, row.TargetType, row.CalcOption, row.EfficacyValues));
    }

    [Theory]
    [InlineData(104, 2)]
    [InlineData(82, 2)]
    [InlineData(83, 0)]
    public void Calc_option_follows_the_efficacy_picked_by_hand(long efficacy, long calc)
    {
        var (_, leader) = NewLeader();
        leader.CalcOptionId = 3;                                   // something else first
        leader.EfficacyId = efficacy;
        Assert.Equal(calc, leader.CalcOptionId);
        leader.CalcOptionId = 1;                                   // can still be changed by hand afterwards
        Assert.Equal(1, leader.CalcOptionId);
    }

    [Fact]
    public void Ki_sets_calc_0_and_codes_without_a_pair_keep_the_current_calc()
    {
        var (_, leader) = NewLeader();
        leader.EfficacyId = 104;
        Assert.Equal(2, leader.CalcOptionId);
        leader.EfficacyId = 5;
        Assert.Equal(0, leader.CalcOptionId);

        var unpaired = leader.Efficacies.Items.First(i => !LeaderSkillEditorViewModel.CalcForEfficacy.ContainsKey(i.Id)).Id;
        leader.CalcOptionId = 3;
        leader.EfficacyId = unpaired;
        Assert.Equal(3, leader.CalcOptionId);
        Assert.Equal(new Dictionary<long, long> { [104] = 2, [82] = 2, [5] = 0, [83] = 0 }, LeaderSkillEditorViewModel.CalcForEfficacy);
    }

    [Fact]
    public void Changing_the_efficacy_by_hand_resets_the_values_but_loading_a_row_keeps_them()
    {
        var (_, leader) = NewLeader();
        leader.EfficacyId = 104;
        leader.Value1Text = "250";
        leader.Value2Text = "220";
        leader.Value3Text = "220";
        leader.CalcOptionId = 1;                                   // unusual calc for 104: must survive loading
        leader.AddNewCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);

        leader.SelectedRow = leader.Rows[0];
        Assert.Equal(("250", "220", "220"), (leader.Value1Text, leader.Value2Text, leader.Value3Text));
        Assert.Equal((104L, 1L), (leader.EfficacyId, leader.CalcOptionId));
        Assert.False(leader.HasUnsavedRowChanges);

        leader.EfficacyId = 5;                                     // by hand: values back to [0,0,0], calc 0
        Assert.Equal(("0", "0", "0"), (leader.Value1Text, leader.Value2Text, leader.Value3Text));
        Assert.Equal(0, leader.CalcOptionId);

        leader.RawValues = true;                                   // raw JSON is reset too
        leader.RawValuesText = "{\"x\":1}";
        leader.EfficacyId = 104;
        Assert.False(leader.RawValues);
        Assert.Equal("[0,0,0]", leader.ValuesToSave);
    }

    [Fact]
    public void Ctrl_S_with_the_untouched_default_form_does_not_add_an_empty_ki_row()
    {
        var (editor, leader) = NewLeader();
        leader.SetName = "Renamed";
        leader.SaveAll();
        Assert.Empty(_services.Db!.GetLeaderSkills(editor.ModId));
        Assert.Equal("Renamed", _services.Db.GetLeaderSkillSet(editor.ModId)!.Name);

        leader.Value1Text = "3";                                   // filled in: Ctrl+S adds it
        leader.SaveAll();
        var row = Assert.Single(_services.Db.GetLeaderSkills(editor.ModId));
        Assert.Equal((5L, 0L, "[3,0,0]"), (row.EfficacyType, row.CalcOption, row.EfficacyValues));
    }
}

/// <summary>2.0.2 – Categories tab: copy categories from another character (game DB or patches DB).</summary>
[Collection(GameDbCollection.Name)]
public sealed class CategoryCopyTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly string _patchPath;

    public CategoryCopyTests(GameDbFixture game)
    {
        _patchPath = TestFiles.CopyOfPatchDb(_tmp);
        _services = new AppServices(new StartupOptions(PatchDb: _patchPath, Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    private static List<long> Query(string path, string sql)
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(Convert.ToInt64(r.GetValue(0)));
        return list;
    }

    /// <summary>One of my cards (patches DB copy) with official categories and custom IDs such as 7777 / 438520.</summary>
    private long MyCardWithCustomIds() => Query(_patchPath,
        "SELECT card_id FROM card_card_categories WHERE card_id % 10 = 0 GROUP BY card_id " +
        "HAVING SUM(card_category_id IN (7777, 438520)) > 0 AND SUM(card_category_id NOT IN (7777, 438520)) > 1 ORDER BY card_id LIMIT 1").Single();

    /// <summary>An official card (game DB) with several categories; the pair's 0 card.</summary>
    private long OfficialCard(GameReference game) => Query(game.Path,
        "SELECT c.card_id FROM card_card_categories c JOIN cards k ON k.id = c.card_id " +
        "WHERE c.card_id % 10 = 0 AND k.passive_skill_set_id IS NOT NULL AND k.passive_skill_set_id <> 0 " +
        "GROUP BY c.card_id HAVING COUNT(*) >= 5 ORDER BY c.card_id DESC LIMIT 1").Single();

    private (ModEditorViewModel Editor, CategoriesEditorViewModel Tab) NewModWithCards()
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Category Copy Test";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
        editor.Card.NewElementId = 13;
        editor.Card.NewCharacterId = 823;
        editor.Card.NewName = "Goku (Ultra Instinct)";
        editor.Card.CreateCardsCommand.Execute(null);
        Assert.True(editor.Card.HasCards, editor.Card.Message);
        editor.Categories.Load();
        return (editor, editor.Categories);
    }

    [Fact]
    public void Source_categories_come_in_order_from_either_db_and_custom_ids_are_marked()
    {
        var game = _services.Game!;
        var official = OfficialCard(game);
        var expected = Query(game.Path, $"SELECT card_category_id FROM card_card_categories WHERE card_id = {official} ORDER BY num, id");
        var fromGame = Db.SourceCategories(CopySource.Game, official);
        Assert.Equal(expected, fromGame.Categories.Select(c => c.Id));
        Assert.All(fromGame.Categories, c => Assert.True(c.IsOfficial));
        Assert.Equal(fromGame.Categories, Db.SourceCategories(CopySource.Game, official + 1).Categories);   // either card of the pair

        var mine = MyCardWithCustomIds();
        var mineExpected = Query(_patchPath, $"SELECT card_category_id FROM card_card_categories WHERE card_id = {mine} ORDER BY num, id");
        var fromMine = Db.SourceCategories(CopySource.Mine, mine);
        Assert.Equal(mineExpected.Distinct(), fromMine.Categories.Select(c => c.Id));
        Assert.Contains(fromMine.Skipped, id => id is 7777 or 438520);
        Assert.DoesNotContain(fromMine.Official, id => id is 7777 or 438520);
        Assert.All(fromMine.Official, id => Assert.NotNull(game.CardCategories.Find(id)));
    }

    [Fact]
    public void Either_card_of_a_pair_gives_the_pair_s_list()
    {
        var mine = MyCardWithCustomIds();
        var a = Db.SourceCategories(CopySource.Mine, mine);
        var b = Db.SourceCategories(CopySource.Mine, mine + 1);
        Assert.Equal(a.Categories, b.Categories);
        Assert.Equal(mine, a.CardId);
    }

    [Fact]
    public void Merge_replaces_or_appends_the_missing_ones_in_the_source_order_without_duplicates()
    {
        var source = new CategorySource(1, [new(10, "A", true), new(7777, "", false), new(20, "B", true), new(30, "C", true), new(20, "B", true)], "");
        Assert.Equal([10L, 20, 30], CategoryCopy.Merge([5, 6], source, CategoryCopyMode.Replace));
        Assert.Equal([5L, 20, 6, 10, 30], CategoryCopy.Merge([5, 20, 6], source, CategoryCopyMode.AddMissing));
        Assert.Equal([10L, 20, 30], CategoryCopy.Merge([10, 20, 30], source, CategoryCopyMode.AddMissing));
        Assert.Equal([7777L], source.Skipped);
    }

    [Fact]
    public void Replace_my_list_from_one_of_my_cards_skips_custom_ids_and_writes_nothing_until_save()
    {
        var (editor, tab) = NewModWithCards();
        var first = _services.Game!.CardCategories.Items[0].Id;
        tab.NewCategoryId = first;
        tab.AddCommand.Execute(null);
        tab.SaveCommand.Execute(null);
        Assert.Equal([first], Db.GetCategories(editor.ModId).Base);

        var mine = MyCardWithCustomIds();
        tab.CopyFromMine = true;
        Assert.NotNull(tab.CopyList);
        Assert.NotNull(tab.CopyList!.FindItem(mine));             // same picker as New mod's copy
        tab.CopyCardId = mine + 1;                                 // either card of the pair
        Assert.True(tab.HasCopyCategories);
        var src = tab.CopyCategories!;
        Assert.NotEmpty(src.Skipped);
        Assert.All(src.Skipped, id => Assert.Contains(id.ToString(), tab.CopySkippedNote));
        Assert.True(tab.ReplaceWithCopiedCommand.CanExecute(null));

        tab.ReplaceWithCopiedCommand.Execute(null);
        Assert.Equal(src.Official, tab.Items.Select(i => i.Id));
        Assert.Equal(Enumerable.Range(1, tab.Items.Count), tab.Items.Select(i => i.Num));
        Assert.All(tab.Items, i => Assert.True(i.IsOfficial));
        Assert.True(tab.HasUnsavedChanges);
        Assert.Contains("Skipped", tab.Message);
        Assert.Equal([first], Db.GetCategories(editor.ModId).Base);  // nothing written yet

        tab.SaveCommand.Execute(null);
        Assert.False(tab.MessageIsError, tab.Message);
        var saved = Db.GetCategories(editor.ModId);
        Assert.Equal(src.Official, saved.Base);
        Assert.Equal(src.Official, saved.Awakened);
    }

    [Fact]
    public void Add_the_missing_ones_from_an_official_card_appends_in_its_order()
    {
        var (editor, tab) = NewModWithCards();
        var official = OfficialCard(_services.Game!);
        var src = Db.SourceCategories(CopySource.Game, official);
        var already = src.Official[1];                             // one of the card's categories is already in the list
        var other = _services.Game!.CardCategories.Items.First(c => !src.Official.Contains(c.Id)).Id;
        foreach (var id in new[] { other, already })
        {
            tab.NewCategoryId = id;
            tab.AddCommand.Execute(null);
        }

        tab.CopyFromOfficial = true;
        tab.CopyCardId = official;
        Assert.Equal(src.Categories, tab.CopyCategories!.Categories);
        tab.AddMissingCopiedCommand.Execute(null);

        List<long> expected = [other, already, .. src.Official.Where(id => id != already)];
        Assert.Equal(expected, tab.Items.Select(i => i.Id));
        Assert.Equal(tab.Items.Count, tab.Items.Select(i => i.Id).Distinct().Count());
        Assert.Empty(Db.GetCategories(editor.ModId).Base);         // nothing written until Save

        tab.AddMissingCopiedCommand.Execute(null);                 // again: nothing left to add
        Assert.Equal(expected, tab.Items.Select(i => i.Id));
        Assert.Contains("no categories missing", tab.Message);

        tab.SaveCommand.Execute(null);
        Assert.Equal(expected, Db.GetCategories(editor.ModId).Base);
    }

    [Fact]
    public void Switching_the_source_clears_the_picked_card_and_copy_needs_the_cards()
    {
        var (_, tab) = NewModWithCards();
        tab.CopyCardId = OfficialCard(_services.Game!);
        Assert.True(tab.HasCopyCategories);
        tab.CopyFromMine = true;
        Assert.Null(tab.CopyCardId);
        Assert.False(tab.HasCopyCategories);
        Assert.False(tab.ReplaceWithCopiedCommand.CanExecute(null));
        Assert.False(tab.AddMissingCopiedCommand.CanExecute(null));
    }
}

/// <summary>2.0.2 – the drag handle between form and table, remembered in settings.json.</summary>
[Collection(GameDbCollection.Name)]
public sealed class TableSplitTests(GameDbFixture game) : IDisposable
{
    private readonly TempFolder _tmp = new();
    private string? _copy;

    private AppServices Services() =>
        new(new StartupOptions(PatchDb: _copy ??= TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);

    public void Dispose()
    {
        TableSplit.Store = null;
        _tmp.Dispose();
    }

    [Fact]
    public void Each_tab_s_table_height_is_saved_in_settings_json_for_the_next_start()
    {
        var services = Services();
        Assert.Null(services.TableHeight("passive"));
        services.SaveTableHeight("passive", 333.4);
        services.SaveTableHeight("leader", 410);
        services.SaveTableHeight("superAttacks", double.NaN);       // nonsense isn't saved
        services.SaveTableHeight("activeSkill", 0);

        var again = Services();
        Assert.Equal(333, again.TableHeight("passive"));
        Assert.Equal(410, again.TableHeight("leader"));
        Assert.Null(again.TableHeight("superAttacks"));
        Assert.Null(again.TableHeight("activeSkill"));
        Assert.Contains("\"tableHeights\"", File.ReadAllText(_tmp.Combine("sandbox", "settings.json")));
    }

    [Fact]
    public void Older_settings_files_without_table_heights_still_load()
    {
        var store = new SettingsStore(new AppPaths(_tmp.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """{ "patchDbPath": "mine 2.sqlite", "backupCount": 5 }""");
        Assert.Null(store.LoadOrCreate().TableHeights);
    }

    private sealed class FakeStore : ITableHeightStore
    {
        public Dictionary<string, double> Heights { get; } = [];
        public double? TableHeight(string key) => Heights.TryGetValue(key, out var h) ? h : null;
        public void SaveTableHeight(string key, double height) => Heights[key] = height;
    }

    /// <summary>A tab-like layout: form (scrolls) / handle / table, in an off-screen window.</summary>
    private static void InWindow(Action<Window, GridSplitter, RowDefinition, FrameworkElement> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var grid = new Grid { Height = 700 };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 150 });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var tableRow = new RowDefinition { Height = new GridLength(260), MinHeight = 120 };
            grid.RowDefinitions.Add(tableRow);
            var form = new ScrollViewer { Content = new Border { Height = 300 } };
            var splitter = new GridSplitter { Height = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
            var table = new Border();
            Grid.SetRow(splitter, 1);
            Grid.SetRow(table, 2);
            grid.Children.Add(form);
            grid.Children.Add(splitter);
            grid.Children.Add(table);
            TableSplit.SetKey(splitter, "passive");
            var window = new Window
            {
                Content = grid, Width = 600, Height = 760, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow,
            };
            try
            {
                window.Show();
                Settle(window);
                test(window, splitter, tableRow, table);
            }
            catch (Exception e) { failure = e; }
            finally { window.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    [Fact]
    public void The_handle_restores_the_saved_height_and_saves_it_when_a_drag_ends()
    {
        var store = new FakeStore();
        store.Heights["passive"] = 333;
        TableSplit.Store = store;

        InWindow((window, splitter, tableRow, _) =>
        {
            Assert.Equal(new GridLength(333), tableRow.Height);
            Assert.Equal(GridResizeDirection.Rows, splitter.ResizeDirection);

            tableRow.Height = new GridLength(420);                   // what the drag did
            Settle(window);
            splitter.RaiseEvent(new DragCompletedEventArgs(0, -87, false));
            Assert.Equal(420, store.Heights["passive"]);
        });

        InWindow((_, _, tableRow, _) => Assert.Equal(new GridLength(420), tableRow.Height));   // next run / tab shown again
    }

    [Fact]
    public void Without_a_saved_height_the_form_keeps_its_size_and_the_table_gets_the_rest()
    {
        TableSplit.Store = new FakeStore();
        InWindow((_, splitter, tableRow, _) =>
        {
            Assert.True(tableRow.Height.IsAbsolute);
            // 700 high: form 300 + handle 10 → the table gets the remaining 390
            Assert.Equal(390, tableRow.Height.Value, 1);
            Assert.Equal(Visibility.Visible, splitter.Visibility);
        });
    }

    [Fact]
    public void A_hidden_table_shrinks_its_row_and_hides_the_handle()
    {
        var store = new FakeStore();
        store.Heights["passive"] = 300;
        TableSplit.Store = store;
        InWindow((window, splitter, tableRow, table) =>
        {
            table.Visibility = Visibility.Collapsed;
            Settle(window);
            Assert.Equal(GridLength.Auto, tableRow.Height);
            Assert.Equal(Visibility.Collapsed, splitter.Visibility);

            table.Visibility = Visibility.Visible;
            Settle(window);
            Assert.Equal(new GridLength(300), tableRow.Height);
            Assert.Equal(Visibility.Visible, splitter.Visibility);
        });
    }
}

/// <summary>2.0.2 – the full-screen editor (⤢) for long texts.</summary>
[Collection(GameDbCollection.Name)]
public sealed class FullScreenEditorTests(GameDbFixture game) : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
    }

    private const string Multiline = "\"Super Heroes\" Category Ki +3\r\nHP +250%\r\n\r\n  ATK & DEF +220%\r\nlast line";

    private static string? RoundTrip(string text, Action<TextEditorWindow> user)
    {
        var window = new TextEditorWindow("In-game description", text);
        Assert.Equal(WindowState.Maximized, window.WindowState);     // opens maximised in the app
        // In tests it's shown normal, off-screen and not activated (WPF can't show a maximised window without activating it).
        window.WindowState = WindowState.Normal;
        window.Left = window.Top = -10000;
        window.ShowActivated = false;
        window.Show();
        Assert.Equal(TextWrapping.Wrap, window.Editor.TextWrapping);
        Assert.True(window.Editor.AcceptsReturn);
        user(window);
        Assert.False(window.IsVisible);
        return window.Result;
    }

    [Fact]
    public void OK_gives_the_text_back_with_line_breaks_unchanged()
    {
        OnUiThread(() =>
        {
            Assert.Equal(Multiline, RoundTrip(Multiline, w => w.Accept()));
            Assert.Equal("a\nb\n\nc", RoundTrip("a\nb\n\nc", w => w.Accept()));   // \n-only text stays \n-only
            Assert.Equal(Multiline + "\r\nmore", RoundTrip(Multiline, w =>
            {
                w.Text += "\r\nmore";
                w.Accept();
            }));
        });
    }

    [Fact]
    public void Cancel_or_closing_discards_the_text()
    {
        OnUiThread(() =>
        {
            Assert.Null(RoundTrip(Multiline, w =>
            {
                w.Text = "changed";
                w.Cancel();
            }));
            Assert.Null(RoundTrip(Multiline, w => w.Close()));
            Assert.True(new TextEditorWindow("t", "x").CancelButton.IsCancel);   // Esc = Cancel
        });
    }

    private sealed class Holder : INotifyPropertyChanged
    {
        private string _text = "";
        public string Text { get => _text; set { _text = value; OnChanged(); } }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    [Fact]
    public void The_edited_text_goes_back_into_the_field_and_its_view_model()
    {
        OnUiThread(() =>
        {
            var holder = new Holder { Text = Multiline };
            var box = new TextBox { DataContext = holder, AcceptsReturn = true };
            box.SetBinding(TextBox.TextProperty, new Binding(nameof(Holder.Text)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            var button = new ExpandTextButton { Target = box, EditorTitle = "Leader skill – description" };
            Assert.Equal("⤢", button.Content);

            var edited = RoundTrip(box.Text, w => w.Accept());
            ExpandTextButton.Apply(box, edited!);
            Assert.Equal(Multiline, holder.Text);                       // unchanged round trip: same text, same line breaks

            ExpandTextButton.Apply(box, "one\r\ntwo");
            Assert.Equal("one\r\ntwo", box.Text);
            Assert.Equal("one\r\ntwo", holder.Text);                    // pushed to the view model straight away
        });
    }

    [Fact]
    public void The_passive_description_is_only_written_by_the_usual_save()
    {
        var services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);
        var dialogs = new FakeDialogs();
        long? opened = null;
        var list = new ModsListViewModel(services, dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Editor Test";
        list.NewMod.Description = "first";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(services, dialogs, opened!.Value, () => { });

        OnUiThread(() =>
        {
            var box = new TextBox { DataContext = editor, AcceptsReturn = true };
            box.SetBinding(TextBox.TextProperty, new Binding(nameof(ModEditorViewModel.Description)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            var edited = RoundTrip(box.Text, w =>
            {
                w.Text = "Line 1\r\nLine 2\r\n\r\nLine 4";
                w.Accept();
            });
            ExpandTextButton.Apply(box, edited!);
        });

        Assert.Equal("Line 1\r\nLine 2\r\n\r\nLine 4", editor.Description);
        Assert.True(editor.ModDetailsDirty);
        Assert.Equal("first", services.Db!.GetSet(editor.ModId)!.ItemizedDescription);   // not saved yet
        editor.SaveModDetailsCommand.Execute(null);
        Assert.Equal("Line 1\r\nLine 2\r\n\r\nLine 4", services.Db.GetSet(editor.ModId)!.ItemizedDescription);
    }
}
