using System.Windows;
using System.Windows.Controls;
using DokkanPulse.App.Controls;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>
/// V2.2: both cards of a mod, from scratch (TUR / LR), on a COPY of mine 2.sqlite.
/// Expected values are spelled out from Concept.md's defaults table, not taken from CardDefaults.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class CardDbTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;
    private const string Now = "2026-11-30 17:09:00";            // the env's fixed clock

    public void Dispose() => _env.Dispose();

    private long NewMod(long startAt = 123456)
    {
        var id = Db.SuggestFreeModId(startAt);
        Db.CreateMod(id, $"Card test {id}", $"Card test {id}", "");
        return id;
    }

    /// <summary>Every column of a from-scratch card, straight from Concept.md.</summary>
    private static Dictionary<string, object?> Expected(long modId, bool lr, long element, bool awakened,
        long character, long unique, string name)
    {
        var type = element % 10;
        return new()
        {
            ["id"] = modId * 10 + (awakened ? 1 : 0),
            ["name"] = name,
            ["character_id"] = character,
            ["card_unique_info_id"] = unique,
            ["cost"] = lr ? 77L : 58L,
            ["rarity"] = lr ? 5L : 4L,
            ["hp_init"] = 0L, ["hp_max"] = 0L, ["atk_init"] = 0L, ["atk_max"] = 0L, ["def_init"] = 0L, ["def_max"] = 0L,
            ["element"] = element,
            ["lv_max"] = lr ? 150L : awakened ? 120L : 100L,
            ["skill_lv_max"] = lr ? 20L : 10L,
            ["grow_type"] = lr ? 50L : awakened ? 41L : 40L,
            ["optimal_awakening_grow_type"] = null,
            ["price"] = lr ? 50176L : 29466L,
            ["exp_type"] = lr ? 25L : 15L,
            ["training_exp"] = lr ? 7980L : 6045L,
            ["special_motion"] = 1L,
            ["passive_skill_set_id"] = modId,
            ["leader_skill_set_id"] = modId,
            ["link_skill1_id"] = null, ["link_skill2_id"] = null, ["link_skill3_id"] = null, ["link_skill4_id"] = null,
            ["link_skill5_id"] = null, ["link_skill6_id"] = null, ["link_skill7_id"] = null,
            ["eball_mod_min"] = 40L,
            ["eball_mod_num100"] = lr ? 3L : 4L,
            ["eball_mod_mid"] = lr ? 150L : 0L,
            ["eball_mod_mid_num"] = lr ? 12L : 0L,
            ["eball_mod_max"] = lr ? 200L : 140L,
            ["eball_mod_max_num"] = lr ? 24L : 12L,
            ["max_level_reward_id"] = 1L,
            ["max_level_reward_type"] = "1",
            ["collectable_type"] = 1L,
            ["face_x"] = 0L, ["face_y"] = 0L,
            ["aura_id"] = null, ["aura_scale"] = null, ["aura_offset_x"] = null, ["aura_offset_y"] = null,
            ["is_aura_front"] = 0L,
            ["is_selling_only"] = 0L,
            ["awakening_number"] = null,
            ["resource_id"] = null,
            ["bg_effect_id"] = null,
            ["selling_exchange_point"] = 15000L,
            ["awakening_element_type"] = element / 10,          // 1 Super, 2 Extreme
            ["potential_board_id"] = awakened ? 20 + type : null,
            ["open_at"] = Now,
            ["created_at"] = Now,
            ["updated_at"] = Now,
        };
    }

    /// <summary>The row exactly as stored (DBNull → null), read with plain SQL.</summary>
    private Dictionary<string, object?> Stored(long id)
    {
        using var conn = _env.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM cards WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read(), $"card {id} not found");
        var row = new Dictionary<string, object?>();
        for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
        return row;
    }

    private void AssertCard(Dictionary<string, object?> expected, long id)
    {
        var stored = Stored(id);
        Assert.Equal(56, stored.Count);
        Assert.Equal(expected.Keys.Order(), stored.Keys.Order());
        foreach (var (column, value) in expected)
            Assert.True(Equals(value, stored[column]), $"card {id}: {column} = {stored[column] ?? "NULL"}, expected {value ?? "NULL"}");
    }

    [Theory]
    [InlineData(false, 13L)]      // TUR, Super STR
    [InlineData(true, 21L)]       // LR, Extreme TEQ
    public void Cards_from_scratch_match_the_defaults_table_column_by_column(bool lr, long element)
    {
        var modA = NewMod();
        var modB = NewMod(modA + 1);
        foreach (var (mod, el) in new[] { (modA, element), (modB, element == 13 ? 24L : 10L) })
        {
            var backupsBefore = Directory.Exists(_env.BackupsFolder) ? Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length : 0;
            Db.CreateCards(mod, lr ? CardRarity.Lr : CardRarity.Tur, el, 823, "Goku (Ultra Instinct)", "Goku (Ultra Instinct)");

            // V3.2: both cards use the mod's own identity row.
            AssertCard(Expected(mod, lr, el, awakened: false, 823, mod, "Goku (Ultra Instinct)"), mod * 10);
            AssertCard(Expected(mod, lr, el, awakened: true, 823, mod, "Goku (Ultra Instinct)"), mod * 10 + 1);
            Assert.Equal(("Goku (Ultra Instinct)", (string?)null), (Db.GetOwnIdentity(mod)!.Name, Db.GetOwnIdentity(mod)!.Kana));
            Assert.Equal(backupsBefore + 1, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);   // one save, one backup
        }
    }

    [Fact]
    public void Element_rules()
    {
        Assert.Equal(1, CardDefaults.AwakeningElementType(10));
        Assert.Equal(1, CardDefaults.AwakeningElementType(14));
        Assert.Equal(2, CardDefaults.AwakeningElementType(20));
        Assert.Equal(2, CardDefaults.AwakeningElementType(24));
        Assert.Equal(20, CardDefaults.PotentialBoardId(10, awakened: true));     // AGL
        Assert.Equal(23, CardDefaults.PotentialBoardId(13, awakened: true));     // STR
        Assert.Equal(24, CardDefaults.PotentialBoardId(24, awakened: true));     // PHY
        Assert.Null(CardDefaults.PotentialBoardId(13, awakened: false));
        Assert.False(CardDefaults.IsValidElement(15));
        Assert.False(CardDefaults.IsValidElement(0));
        Assert.Throws<PatchDbException>(() => Db.CreateCards(NewMod(), CardRarity.Tur, 15, 823, "x", "x"));
    }

    [Fact]
    public void A_mod_whose_card_id_is_an_official_card_is_refused()
    {
        // 100040 can't be made as a new mod any more (V2.1), but a mod made before then could have it.
        _env.Mods.Add(new ModInfo(100040, "Old mod", Now));
        Assert.Contains(1000400L, game.Game.IdsIn("cards"));
        var cardsBefore = _env.Count("SELECT count(*) FROM cards");

        var ex = Assert.Throws<PatchDbException>(() => Db.CreateCards(100040, CardRarity.Tur, 13, 823, "x", "x"));
        Assert.Contains("card 1000400 already exists in the game DB", ex.Message);
        Assert.Contains("card 1000401 already exists in the game DB", ex.Message);
        Assert.Equal(cardsBefore, _env.Count("SELECT count(*) FROM cards"));
        Assert.False(Directory.Exists(_env.BackupsFolder) && Directory.GetFiles(_env.BackupsFolder).Length > 0);
    }

    [Fact]
    public void A_card_id_already_in_the_patches_db_is_refused_and_never_overwritten()
    {
        var mod = NewMod();
        using (var conn = _env.Open())
        using (var cmd = conn.CreateCommand())
        {
            // someone made the awakened card by hand
            cmd.CommandText = $"""
                CREATE TEMP TABLE hand_made AS SELECT * FROM cards WHERE id = 1549761;
                UPDATE hand_made SET id = {mod * 10 + 1};
                INSERT INTO cards SELECT * FROM hand_made;
                """;
            cmd.ExecuteNonQuery();
        }
        var before = Stored(mod * 10 + 1);

        var ex = Assert.Throws<PatchDbException>(() => Db.CreateCards(mod, CardRarity.Lr, 13, 823, "x", "x"));
        Assert.Contains($"card {mod * 10 + 1} already exists in the patches DB", ex.Message);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM cards WHERE id = {mod * 10}"));
        Assert.Equal(before, Stored(mod * 10 + 1));
    }

    [Fact]
    public void Saving_unchanged_cards_writes_nothing_and_a_change_writes_both_in_one_save()
    {
        var mod = NewMod();
        Db.CreateCards(mod, CardRarity.Lr, 13, 823, "Goku", "Goku");
        var backups = Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length;
        var (c0, c1) = Db.GetCards(mod);

        Assert.False(Db.UpdateCards(mod, c0!, c1!));
        Assert.Equal(backups, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);

        _env.Tick(60);
        Assert.True(Db.UpdateCards(mod,
            c0!.With(("hp_init", 4365L), ("link_skill1_id", 1L), ("aura_scale", 2.0)),
            c1!.With(("hp_init", 5325L), ("link_skill1_id", 1L), ("aura_scale", 2.0))));
        Assert.Equal(backups + 1, Directory.GetFiles(_env.BackupsFolder, "*.sqlite").Length);

        var s0 = Stored(mod * 10);
        var s1 = Stored(mod * 10 + 1);
        Assert.Equal(4365L, s0["hp_init"]);
        Assert.Equal(5325L, s1["hp_init"]);
        Assert.Equal(1L, s1["link_skill1_id"]);
        Assert.Equal(2.0, s0["aura_scale"]);
        Assert.Equal(Now, s0["created_at"]);
        Assert.Equal("2026-11-30 17:10:00", s0["updated_at"]);
        Assert.Equal(mod, s1["passive_skill_set_id"]);

        // the app's own columns can't be changed through the form
        Db.UpdateCards(mod, c0.With(("passive_skill_set_id", 5L), ("optimal_awakening_grow_type", 9L)), c1);
        Assert.Equal(mod, Stored(mod * 10)["passive_skill_set_id"]);
        Assert.Null(Stored(mod * 10)["optimal_awakening_grow_type"]);

        Assert.Throws<PatchDbException>(() => Db.UpdateCards(mod,
            c0.With(("link_skill1_id", 1L), ("link_skill2_id", 1L)), c1));
        Assert.Throws<PatchDbException>(() => Db.UpdateCards(mod, c0.With(("cost", null)), c1));
    }

    [Fact]
    public void Remove_cards_deletes_only_the_two_card_rows()
    {
        var mod = NewMod();
        Db.CreateCards(mod, CardRarity.Tur, 10, 823, "x", "x");
        var others = _env.Count("SELECT count(*) FROM cards") - 2;
        var passiveSets = _env.Count("SELECT count(*) FROM passive_skill_sets");

        Db.DeleteCards(mod);

        Assert.Equal((null, null), Db.GetCards(mod));
        Assert.Equal(others, _env.Count("SELECT count(*) FROM cards"));
        Assert.Equal(passiveSets, _env.Count("SELECT count(*) FROM passive_skill_sets"));
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM passive_skill_sets WHERE id = {mod}"));
    }

    [Fact]
    public void Existing_cards_with_blank_integer_columns_read_as_null()
    {
        // mod 154976 (made before the app) stores '' in aura_offset_x, resource_id …
        var (c0, c1) = Db.GetCards(154976);
        Assert.NotNull(c0);
        Assert.Null(c0.Long("aura_offset_x"));
        Assert.Null(c0.Long("resource_id"));
        Assert.Null(c0.Long("potential_board_id"));
        Assert.Equal(23, c1!.Long("potential_board_id"));
        Assert.Equal(2.0, c0.Double("aura_scale"));
        Assert.Equal("Goku (Ultra Instinct)", c0.Name);
    }

    [Fact]
    public void Leader_skill_note_follows_leader_skill_sets()
    {
        Assert.True(Db.HasLeaderSkillSet(154976));
        Assert.False(Db.HasLeaderSkillSet(NewMod()));
    }
}

/// <summary>The Card tab (view model) on a COPY of mine 2.sqlite in a sandbox.</summary>
[Collection(GameDbCollection.Name)]
public sealed class CardTabTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly GameDbFixture _game;

    public CardTabTests(GameDbFixture game)
    {
        _game = game;
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private ModEditorViewModel NewModEditor()
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Card Tab Test";
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    private static CardEditorViewModel Created(ModEditorViewModel editor, bool lr = false, long element = 13)
    {
        var card = editor.Card;
        card.NewIsLr = lr;
        card.NewElementId = element;
        card.NewCharacterId = 823;
        card.NewName = "Goku (Ultra Instinct)";
        card.CreateCardsCommand.Execute(null);
        Assert.False(card.MessageIsError, card.Message);
        Assert.True(card.HasCards);
        return card;
    }

    private static CardField Field(CardEditorViewModel card, string column) => card.Groups.SelectMany(g => g.Fields).Single(f => f.Name == column);

    [Fact]
    public void Editor_has_card_and_passive_tabs_and_opens_on_passive()
    {
        var editor = NewModEditor();
        Assert.Equal(ModEditorViewModel.PassiveTab, editor.SelectedTab);
        Assert.True(editor.Card.HasNoCards);
        Assert.Contains("Leader skill not made yet", editor.Card.LeaderSkillNote);
        Assert.Equal($"Cards {editor.ModId * 10} (base) and {editor.ModId * 10 + 1} (awakened)", editor.Card.CardIdsText);
    }

    [Fact]
    public void Create_cards_asks_for_the_identity_name_which_follows_the_card_name()
    {
        var editor = NewModEditor();
        var card = editor.Card;

        card.CreateCardsCommand.Execute(null);
        Assert.True(card.MessageIsError);                       // element not chosen
        Assert.True(card.HasNoCards);

        card.NewName = "Goku (Ultra Instinct)";
        Assert.Equal("Goku (Ultra Instinct)", card.NewIdentityName);   // the identity name follows the card name …
        card.NewIdentityName = "My Goku";
        card.NewName = "Goku";
        Assert.Equal("My Goku", card.NewIdentityName);                 // … unless typed by hand

        Created(editor, lr: true);
        Assert.Equal("Goku (Ultra Instinct)", card.Name);
        Assert.True(card.HasOwnIdentity);                              // V3.2: its own identity row
        Assert.Equal("My Goku", card.IdentityName);
        Assert.Equal(editor.ModId, card.CardUniqueInfoId);
        Assert.Equal("5", Field(card, "rarity").Base);
        Assert.Equal("150", Field(card, "lv_max").Base);
        Assert.Equal("150", Field(card, "lv_max").Awakened);
        Assert.Equal("1", Field(card, "awakening_element_type").Base);
        Assert.Equal("", Field(card, "potential_board_id").Base);
        Assert.Equal("23", Field(card, "potential_board_id").Awakened);
        Assert.False(card.HasUnsavedChanges);
    }

    [Fact]
    public void Element_change_updates_the_derived_fields_unless_overridden()
    {
        var card = Created(NewModEditor(), element: 13);           // Super STR
        var aet = Field(card, "awakening_element_type");
        var board = Field(card, "potential_board_id");

        card.ElementId = 21;                                        // Extreme TEQ
        Assert.Equal("2", aet.Base);
        Assert.Equal("21", board.Awakened);
        Assert.Equal("", board.Base);

        board.Awakened = "99";                                      // changed by hand
        card.ElementId = 12;                                        // Super INT
        Assert.Equal("1", aet.Base);
        Assert.Equal("99", board.Awakened);

        card.SaveCommand.Execute(null);
        Assert.False(card.MessageIsError, card.Message);
        var (c0, c1) = _services.Db!.GetCards(card.ModId);
        Assert.Equal(12, c0!.Element);
        Assert.Equal(12, c1!.Element);
        Assert.Equal(1, c1.Long("awakening_element_type"));
        Assert.Equal(99, c1.Long("potential_board_id"));
        Assert.Null(c0.Long("potential_board_id"));
    }

    [Fact]
    public void Pickers_store_ids_and_show_names()
    {
        var card = Created(NewModEditor());
        card.CharacterId = 1;
        card.LinkSlots[0].SelectedId = 1;                           // High Compatibility
        card.LinkSlots[3].SelectedId = 60;
        Field(card, "hp_init").Base = "4365";
        Field(card, "hp_init").Awakened = "5325";
        Field(card, "aura_scale").Base = "1.5";
        Assert.True(card.HasUnsavedChanges);

        card.FocusField("link_skill1_id");
        Assert.Equal("1 – High Compatibility", card.DetailsValue);
        card.FocusField(CardEditorViewModel.FieldIdentityName);                 // V3.2: its own identity's name
        Assert.Equal("Goku (Ultra Instinct)", card.DetailsValue);
        card.FocusField("hp_init");
        Assert.Equal("0 card: 4365   ·   1 card: 5325", card.DetailsValue);

        card.SaveCommand.Execute(null);
        Assert.Equal($"Saved cards {card.BaseCardId} and {card.AwakenedCardId}.", card.Message);
        var (c0, c1) = _services.Db!.GetCards(card.ModId);
        foreach (var c in new[] { c0!, c1! })
        {
            Assert.Equal(1, c.Long("character_id"));
            Assert.Equal(1, c.Long("link_skill1_id"));
            Assert.Null(c.Long("link_skill2_id"));
            Assert.Equal(60, c.Long("link_skill4_id"));
            Assert.Equal(1.5, c.Double("aura_scale"));
        }
        Assert.Equal(4365, c0!.Long("hp_init"));
        Assert.Equal(5325, c1!.Long("hp_init"));
        Assert.False(card.HasUnsavedChanges);

        card.SaveCommand.Execute(null);
        Assert.Equal("No changes to save.", card.Message);
    }

    [Fact]
    public void Bad_input_is_refused_with_a_message_and_nothing_is_written()
    {
        var card = Created(NewModEditor());
        card.LinkSlots[0].SelectedId = 1;
        card.LinkSlots[1].SelectedId = 1;
        card.SaveCommand.Execute(null);
        Assert.True(card.MessageIsError);
        Assert.Contains("chosen more than once", card.Message);

        card.LinkSlots[1].SelectedId = null;
        Field(card, "cost").Base = "";
        card.SaveCommand.Execute(null);
        Assert.Contains("can't be empty", card.Message);

        Field(card, "cost").Base = "abc";
        card.SaveCommand.Execute(null);
        Assert.Contains("whole number", card.Message);
        Assert.Equal(58, _services.Db!.GetCards(card.ModId).Base!.Long("cost"));
    }

    [Fact]
    public void Leaving_with_unsaved_card_changes_asks_and_remove_cards_asks_first()
    {
        var left = false;
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = "Leave Test";
        list.NewMod.CreateCommand.Execute(null);
        var editor = new ModEditorViewModel(_services, _dialogs, opened!.Value, () => left = true);
        var card = Created(editor);

        Field(card, "cost").Base = "60";
        _dialogs.ConfirmAnswer = false;
        editor.BackCommand.Execute(null);
        Assert.False(left);
        Assert.Contains("Card tab", _dialogs.Confirms[^1]);

        card.RevertCommand.Execute(null);
        Assert.Equal("58", Field(card, "cost").Base);

        card.RemoveCommand.Execute(null);                           // answered No
        Assert.True(card.HasCards);
        _dialogs.ConfirmAnswer = true;
        card.RemoveCommand.Execute(null);
        Assert.True(card.HasNoCards);
        Assert.Equal((null, null), _services.Db!.GetCards(card.ModId));

        editor.BackCommand.Execute(null);
        Assert.True(left);
    }

    [Fact]
    public void Card_picker_shows_game_db_names()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var picker = new CodePicker { List = _game.Game.LinkSkills, SelectedId = 1 };
                var window = new Window { Content = new StackPanel { Children = { picker } }, Left = -10000, Top = -10000, ShowActivated = false };
                window.Show();
                Assert.Equal("1 – High Compatibility", picker.Box.Text);
                picker.SelectedId = 999999;
                Assert.Equal("999999 – (not in the game DB)", picker.Box.Text);
                window.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
    }
}
