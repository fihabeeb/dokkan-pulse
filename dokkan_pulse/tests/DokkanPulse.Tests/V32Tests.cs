using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>
/// V3.2 – Add form starting points, own card identities for every new mod and form, Give own identity, delete
/// taking the identity, and the SA / active effect defaults. Always on a copy of the patches DB.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class Version32Tests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public Version32Tests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    /// <summary>The official identity 1020310 / 1020311 and my mod 154976's cards use (3 set relations in the game DB).</summary>
    private const long Identity594 = 594;

    // ------------------------------------------------------------------ helpers

    /// <summary>A free 6-digit mod ID whose first form suggestion is free too.</summary>
    private long FreeMod(long start = 123_457)
    {
        var blocked = Db.BlockedModIds();
        for (var m = start; m < 400_000; m += 37)
        {
            var f1 = IdAllocator.FirstFormSuggestion(m, null);
            if (IdAllocator.IsValidFormId(f1) && !blocked.Contains(m) && !blocked.Contains(f1)) return m;
        }
        throw new InvalidOperationException("No free test mod ID.");
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string, object)[] args)
    {
        using var conn = new SqliteConnection($"Data Source={Db.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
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

    private string GameIdentityName(long id)
    {
        using var conn = new SqliteConnection($"Data Source={_services.Game!.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT name FROM card_unique_infos WHERE id = {id}";
        return (string)cmd.ExecuteScalar()!;
    }

    private List<long> GameIdentitySets(long id)
    {
        using var conn = new SqliteConnection($"Data Source={_services.Game!.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT card_unique_info_set_id FROM card_unique_info_set_relations WHERE card_unique_info_id = {id} ORDER BY id";
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>The identity relations of <paramref name="identity"/> in the patches DB: (id, set id), by id.</summary>
    private List<(long Id, long Set)> Relations(long identity) =>
        Query("SELECT id, card_unique_info_set_id FROM card_unique_info_set_relations WHERE card_unique_info_id = $u ORDER BY id",
            r => (r.GetInt64(0), r.GetInt64(1)), ("$u", identity));

    /// <summary>Every row of every table with an id column, as "table|id|values".</summary>
    private HashSet<string> Snapshot()
    {
        var tables = Query("SELECT name FROM sqlite_master WHERE type = 'table'", r => r.GetString(0))
            .Where(t => Query($"SELECT name FROM pragma_table_info('{t}')", r => r.GetString(0)).Contains("id")).ToList();
        var all = new HashSet<string>();
        foreach (var t in tables)
            foreach (var row in Query($"SELECT * FROM \"{t}\"", r =>
                     {
                         var values = Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture));
                         return $"{t}|{r.GetValue(r.GetOrdinal("id"))}|{string.Join("|", values)}";
                     }))
                all.Add(row);
        return all;
    }

    private static string Table(string row) => row[..row.IndexOf('|')];
    private static long RowId(string row) => long.Parse(row.Split('|')[1], CultureInfo.InvariantCulture);

    /// <summary>The row's ID is in <paramref name="id"/>'s schemes (ID, 1ID, 2ID … or the card IDs).</summary>
    private static bool BelongsTo(string row, long id)
    {
        var rowId = RowId(row);
        return rowId == id || IdAllocator.BelongsTo(rowId, id) || rowId == IdAllocator.BaseCardId(id) || rowId == IdAllocator.AwakenedCardId(id);
    }

    /// <summary>A base mod from scratch (own identity "Base Goku") opened through the main window, so Add form works.</summary>
    private (MainViewModel Main, long ModId) NewBaseMod()
    {
        var id = FreeMod();
        var main = new MainViewModel(_services, _dialogs);
        var list = (ModsListViewModel)main.CurrentPage!;
        list.StartNewModCommand.Execute(null);
        var form = list.NewMod!;
        form.ModIdText = id.ToString(CultureInfo.InvariantCulture);
        form.PassiveName = "Base passive";
        form.IsFromScratch = true;
        form.NewElementId = 21;
        form.NewCharacterId = 823;
        form.NewName = "Goku (Ultra Instinct)";
        form.NewIdentityName = "Base Goku";
        form.CreateCommand.Execute(null);
        Assert.True(main.CurrentPage is ModEditorViewModel, form.Error);
        return (main, id);
    }

    private static ModEditorViewModel Editor(MainViewModel main) => Assert.IsType<ModEditorViewModel>(main.CurrentPage);

    private AddFormViewModel OpenAddForm(MainViewModel main)
    {
        var editor = Editor(main);
        editor.StartAddFormCommand.Execute(null);
        return editor.NewForm!;
    }

    // ------------------------------------------------------------------ Add form: starting points

    [Fact]
    public void Add_form_by_copying_an_official_card_writes_only_the_forms_ids_and_keeps_the_base_leader()
    {
        var (main, mod) = NewBaseMod();
        var panel = OpenAddForm(main);
        Assert.True(panel.IsFromTransforming);                                   // the default start
        panel.IsCopyOfficial = true;
        Assert.NotNull(panel.CopyList);
        panel.SourceCardId = 1020311;                                            // either card copies the pair
        var source = Db.SourcePassiveSet(CopySource.Game, 1020310)!;
        Assert.Equal(source.Name, panel.PassiveName);                            // from the source, editable
        var formId = long.Parse(panel.FormIdText, CultureInfo.InvariantCulture);
        var before = Snapshot();
        var backups = Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length;

        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);
        var formEditor = Editor(main);
        Assert.Equal(formId, formEditor.ModId);
        Assert.Equal(ModEditorViewModel.CardTab, formEditor.SelectedTab);
        Assert.Contains("leader skill: the base mod's", formEditor.Card.Message);
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);   // one save

        var after = Snapshot();
        Assert.Empty(before.Except(after));                                      // the base and the rest: unchanged
        var added = after.Except(before).ToList();
        Assert.All(added, r => Assert.True(BelongsTo(r, formId), r));            // only the form's IDs
        Assert.DoesNotContain(added, r => Table(r) is "leader_skill_sets" or "leader_skills");   // no leader copied
        Assert.Contains(added, r => Table(r) == "special_sets");
        Assert.Contains(added, r => Table(r) == "card_card_categories");

        var (c0, c1) = Db.GetCards(formId);
        foreach (var c in new[] { c0!, c1! })
        {
            Assert.Equal(mod, c.Long("leader_skill_set_id"));                   // the base mod's leader skill
            Assert.Equal(formId, c.Long("passive_skill_set_id"));
            Assert.Equal(formId, c.Long("card_unique_info_id"));                // its own identity
        }
        var identity = Db.GetOwnIdentity(formId)!;
        Assert.Equal(GameIdentityName(Identity594), identity.Name);
        Assert.Equal(GameIdentitySets(Identity594), Relations(formId).Select(r => r.Set).ToList());
        Assert.Equal([formId, 1_000_000 + formId, 2_000_000 + formId], Relations(formId).Select(r => r.Id).ToList());
        Assert.True(formEditor.Card.HasOwnIdentity);
        Assert.Contains("official identity 594", formEditor.Card.IdentityNote);
        Assert.Equal(1, Db.Mods.Single(m => m.ModId == mod).FormList.Count);
    }

    [Fact]
    public void Add_form_by_copying_one_of_my_cards_uses_its_passive_and_not_its_leader()
    {
        var (main, mod) = NewBaseMod();
        var panel = OpenAddForm(main);
        panel.IsCopyMine = true;
        panel.SourceCardId = 1549760;
        Assert.Equal(Db.GetSet(154976)!.Name, panel.PassiveName);
        panel.PassiveName = "Form passive";                                       // editable
        var formId = long.Parse(panel.FormIdText, CultureInfo.InvariantCulture);
        var before = Snapshot();

        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);
        var added = Snapshot().Except(before).ToList();
        Assert.All(added, r => Assert.True(BelongsTo(r, formId), r));
        Assert.DoesNotContain(added, r => Table(r) is "leader_skill_sets" or "leader_skills");
        Assert.Equal(51, added.Count(r => Table(r) == "passive_skills"));
        Assert.Equal("Form passive", Db.GetSet(formId)!.Name);
        Assert.Equal(mod, Db.GetCards(formId).Base!.Long("leader_skill_set_id"));
        Assert.NotNull(Db.GetActiveSkill(formId));
        Assert.Equal(3, Relations(formId).Count);                                // 594's relations, from the game DB
        Assert.False(Db.HasLeaderSkillSet(formId));                                 // the form has no leader skill of its own
    }

    [Fact]
    public void Add_form_from_scratch_makes_the_cards_and_an_identity_with_the_typed_name()
    {
        var (main, mod) = NewBaseMod();
        var panel = OpenAddForm(main);
        panel.IsFromScratch = true;
        panel.CreateCommand.Execute(null);
        Assert.Contains("element", panel.Error);                                  // the pickers are needed
        panel.NewIsLr = true;
        panel.NewElementId = 13;
        panel.NewCharacterId = 823;
        panel.NewName = "Goku (SSJ)";
        Assert.Equal("Goku (SSJ)", panel.NewIdentityName);                        // default: the card name
        panel.NewIdentityName = "Goku SSJ form";
        var formId = long.Parse(panel.FormIdText, CultureInfo.InvariantCulture);
        var before = Snapshot();

        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);
        var added = Snapshot().Except(before).ToList();
        Assert.Equal(["card_unique_infos", "cards", "cards", "passive_skill_sets"], added.Select(Table).Order().ToList());
        Assert.All(added, r => Assert.True(BelongsTo(r, formId), r));
        var (c0, c1) = Db.GetCards(formId);
        Assert.Equal((5L, 13L, "Goku (SSJ)"), (c1!.Long("rarity")!.Value, c1.Element, c1.Name));
        Assert.Equal((mod, formId), (c0!.Long("leader_skill_set_id")!.Value, c0.Long("card_unique_info_id")!.Value));
        Assert.Equal(("Goku SSJ form", (string?)null), (Db.GetOwnIdentity(formId)!.Name, Db.GetOwnIdentity(formId)!.Kana));
        Assert.True(Editor(main).SuperAttacks.IsDraft);                           // the default 12-Ki SA started
    }

    [Fact]
    public void Add_form_from_the_transforming_form_copies_its_identity_and_relations()
    {
        var mod = FreeMod();
        Db.CreateModFromCopy(mod, "", "Base", "", CopySource.Game, 1020310);     // the base: own identity from 594
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(mod);
        var panel = OpenAddForm(main);
        var formId = long.Parse(panel.FormIdText, CultureInfo.InvariantCulture);
        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);

        Assert.Equal(GameIdentityName(Identity594), Db.GetOwnIdentity(formId)!.Name);
        Assert.Equal(Relations(mod).Select(r => r.Set), Relations(formId).Select(r => r.Set));
        Assert.All(Relations(formId), r => Assert.True(IdAllocator.BelongsTo(r.Id, formId)));
        Assert.Equal(mod, Db.GetCards(formId).Base!.Long("leader_skill_set_id"));
        Assert.Contains("identity", Db.Mods.Single(m => m.ModId == mod).FindForm(formId)!.IdentityFrom);
    }

    [Fact]
    public void A_copied_transformation_keeps_working_as_before_and_says_forms_come_in_v33()
    {
        var mod = FreeMod();
        var source = Db.CreateModFromCopy(mod, "", "Base", "", CopySource.Mine, 1549760);
        Execute($"UPDATE active_skills SET efficacy_type = {PatchDb.Transformation} WHERE active_skill_set_id = {mod}");
        var copy = FreeMod(mod + 37);
        var summary = Db.CreateModFromCopy(copy, "", "Copy", "", CopySource.Mine, IdAllocator.BaseCardId(mod));
        Assert.False(source.Transforms);
        Assert.True(summary.Transforms);
        Assert.Contains(PatchDb.TransformNote, summary.Text);
        Assert.Equal(PatchDb.Transformation, Db.GetActiveSkill(copy)!.Effects.Single().EfficacyType);
    }

    // ------------------------------------------------------------------ own identities for new mods

    [Fact]
    public void Every_new_mod_start_but_passive_only_gets_its_own_identity()
    {
        // Copy official
        var a = FreeMod();
        var copied = Db.CreateModFromCopy(a, "", "A", "", CopySource.Game, 1020310);
        Assert.Equal((a, GameIdentityName(Identity594), (string?)null), (Db.GetOwnIdentity(a)!.Id, Db.GetOwnIdentity(a)!.Name, Db.GetOwnIdentity(a)!.Kana));
        Assert.Equal(GameIdentitySets(Identity594), Relations(a).Select(r => r.Set).ToList());
        Assert.True(Db.UsesOwnIdentity(a));
        Assert.Contains("official identity 594", copied.IdentityNote);
        Assert.Contains("own card identity", copied.Text);
        Assert.Equal(copied.IdentityNote, Db.Mods.Single(m => m.ModId == a).IdentityFrom);
        Assert.Empty(Relations(Identity594));                                    // nothing written for 594 itself

        // Copy mine (a's identity now lives in the patches DB, with its name)
        Execute($"UPDATE card_unique_infos SET name = 'Renamed', kana = 'かな' WHERE id = {a}");
        var b = FreeMod(a + 37);
        Db.CreateModFromCopy(b, "", "B", "", CopySource.Mine, IdAllocator.AwakenedCardId(a));
        Assert.Equal(("Renamed", "かな"), (Db.GetOwnIdentity(b)!.Name, Db.GetOwnIdentity(b)!.Kana));
        Assert.Equal(Relations(a).Select(r => r.Set), Relations(b).Select(r => r.Set));

        // From scratch
        var c = FreeMod(b + 37);
        Db.CreateMod(c, "", "C", "");
        Db.CreateCards(c, CardRarity.Tur, 13, 823, "My identity", "Card name");
        Assert.Equal(("My identity", (string?)null), (Db.GetOwnIdentity(c)!.Name, Db.GetOwnIdentity(c)!.Kana));
        Assert.Empty(Relations(c));
        Assert.Equal(c, Db.GetCards(c).Awakened!.Long("card_unique_info_id"));

        // Passive only: no identity
        var d = FreeMod(c + 37);
        Db.CreateMod(d, "", "D", "");
        Assert.Null(Db.GetOwnIdentity(d));
    }

    [Fact]
    public void A_source_identity_in_neither_db_uses_the_card_name_and_says_so()
    {
        var a = FreeMod();
        Db.CreateMod(a, "", "A", "");
        Db.CreateCards(a, CardRarity.Lr, 13, 823, "A identity", "Lonely Goku");
        Execute($"UPDATE cards SET card_unique_info_id = 987654 WHERE id IN ({a * 10}, {a * 10 + 1})");

        var b = FreeMod(a + 37);
        var summary = Db.CreateModFromCopy(b, "", "B", "", CopySource.Mine, a * 10);
        Assert.Equal(("Lonely Goku", (string?)null), (Db.GetOwnIdentity(b)!.Name, Db.GetOwnIdentity(b)!.Kana));
        Assert.Empty(Relations(b));
        Assert.Contains(summary.Notes, n => n.Contains("987654") && n.Contains("neither DB"));
        Assert.Contains("neither DB", summary.Text);
    }

    [Fact]
    public void Re_checking_ids_counts_a_mods_identity_rows_as_its_own()
    {
        var blockedBefore = Db.BlockedModIds();
        var a = FreeMod();
        Db.CreateModFromCopy(a, "", "A", "", CopySource.Game, 1020310);          // identity a, relations a, 1a, 2a
        Assert.Equal([a], Db.BlockedModIds().Except(blockedBefore).ToList());    // they block nothing but a itself
        Assert.Equal(IdAllocator.FirstFormSuggestion(a, null), Db.SuggestFormId(a));
        Assert.True(Db.CheckNewFormId(a, Db.SuggestFormId(a).ToString(CultureInfo.InvariantCulture)).IsOk);
    }

    // ------------------------------------------------------------------ Card tab: identity, Give own identity

    [Fact]
    public void The_card_tab_edits_the_own_identitys_name_and_kana_with_save_card_changes()
    {
        var a = FreeMod();
        Db.CreateModFromCopy(a, "", "A", "", CopySource.Game, 1020310);
        var editor = new ModEditorViewModel(_services, _dialogs, a, () => { });
        var card = editor.Card;
        Assert.True(card.HasOwnIdentity);
        Assert.Equal(GameIdentityName(Identity594), card.IdentityName);
        Assert.Contains("official identity 594", card.IdentityNote);
        Assert.False(card.GiveOwnIdentityCommand.CanExecute(null));

        card.IdentityName = "My Goku";
        card.IdentityKana = "ごくう";
        Assert.True(card.HasUnsavedChanges);
        card.SaveCommand.Execute(null);
        Assert.False(card.MessageIsError, card.Message);
        Assert.Equal(("My Goku", "ごくう"), (Db.GetOwnIdentity(a)!.Name, Db.GetOwnIdentity(a)!.Kana));
        Assert.False(card.HasUnsavedChanges);

        card.IdentityName = " ";
        card.SaveCommand.Execute(null);
        Assert.True(card.MessageIsError);                                         // can't be empty
        card.IdentityName = "My Goku";
        card.IdentityKana = "";
        card.SaveCommand.Execute(null);
        Assert.Null(Db.GetOwnIdentity(a)!.Kana);                                  // empty = NULL
    }

    [Fact]
    public void Give_own_identity_duplicates_the_shared_identity_and_repoints_both_cards()
    {
        // A mod made before V3.2: its cards use official identity 594, no row of its own.
        var a = FreeMod();
        Db.CreateMod(a, "", "Old", "");
        Db.CreateCards(a, CardRarity.Tur, 13, 823, "x", "Goku (Ultra Instinct)");
        Execute($"DELETE FROM card_unique_infos WHERE id = {a}");
        Execute($"UPDATE cards SET card_unique_info_id = {Identity594} WHERE id IN ({a * 10}, {a * 10 + 1})");

        var editor = new ModEditorViewModel(_services, _dialogs, a, () => { });
        var card = editor.Card;
        Assert.False(card.HasOwnIdentity);
        Assert.Equal(Identity594, card.CardUniqueInfoId);                         // the V2 picker, as before
        Assert.True(card.GiveOwnIdentityCommand.CanExecute(null));

        _dialogs.ConfirmAnswer = false;
        card.GiveOwnIdentityCommand.Execute(null);
        Assert.Null(Db.GetOwnIdentity(a));                                        // said no: nothing written

        _dialogs.ConfirmAnswer = true;
        var before = Snapshot();
        var backups = Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length;
        card.GiveOwnIdentityCommand.Execute(null);
        Assert.False(card.MessageIsError, card.Message);
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);
        Assert.True(card.HasOwnIdentity);
        Assert.Equal(GameIdentityName(Identity594), card.IdentityName);
        Assert.Equal((a, a), (Db.GetCards(a).Base!.Long("card_unique_info_id")!.Value, Db.GetCards(a).Awakened!.Long("card_unique_info_id")!.Value));
        Assert.Equal(GameIdentitySets(Identity594), Relations(a).Select(r => r.Set).ToList());
        var changed = Snapshot().Except(before).ToList();
        Assert.All(changed, r => Assert.True(BelongsTo(r, a), r));               // only its own rows
        Assert.Contains("official identity 594", Db.Mods.Single(m => m.ModId == a).IdentityFrom);
        Assert.Throws<PatchDbException>(() => Db.GiveOwnIdentity(a));            // once is enough
    }

    // ------------------------------------------------------------------ delete

    [Fact]
    public void Delete_mod_removes_its_own_identity_and_relations_and_nobody_elses()
    {
        var a = FreeMod();
        Db.CreateModFromCopy(a, "", "A", "", CopySource.Game, 1020310);
        var b = FreeMod(a + 37);
        Db.CreateModFromCopy(b, "", "B", "", CopySource.Mine, a * 10);           // b's identity copied from a's
        var before = Snapshot();

        var owned = Db.GetOwnedRows(a);
        Assert.Equal(1, owned.Count(PatchDb.IdentityTable));
        Assert.Equal(3, owned.Count(PatchDb.IdentitySetTable));
        Assert.Contains("its own card identity (3 set relations)", owned.Text);

        Db.DeleteMod(a);
        var removed = before.Except(Snapshot()).ToList();
        Assert.All(removed, r => Assert.True(BelongsTo(r, a), r));
        Assert.Null(Db.GetOwnIdentity(a));
        Assert.Empty(Relations(a));
        Assert.NotNull(Db.GetOwnIdentity(b));                                     // the other mod's identity stays
        Assert.Equal(3, Relations(b).Count);
    }

    // ------------------------------------------------------------------ SA / active effect defaults

    private ModEditorViewModel CopyOf154976()
    {
        var a = FreeMod();
        Db.CreateModFromCopy(a, "", "A", "", CopySource.Mine, 1549760);
        return new ModEditorViewModel(_services, _dialogs, a, () => { });
    }

    [Fact]
    public void Sa_effects_start_with_the_passive_defaults_and_a_new_efficacy_resets_the_values()
    {
        var sa = CopyOf154976().SuperAttacks;
        Assert.Equal((1L, 2L), (sa.TargetId, sa.CalcOptionId));
        sa.SelectedItem = sa.SuperAttacks[0];
        Assert.NotEmpty(sa.Effects);

        // Loading an effect keeps its values.
        var row = sa.Effects.First(e => e.Row.EffValue1 != 0).Row;
        sa.SelectedEffect = sa.Effects.First(e => e.Row == row);
        Assert.Equal((row.EfficacyType, row.EffValue1.ToString(CultureInfo.InvariantCulture)), (sa.EfficacyId!.Value, sa.EffValue1Text));

        sa.ClearEffectCommand.Execute(null);
        Assert.Equal((null, 1L, 2L, "0", "0", "0"), (sa.EfficacyId, sa.TargetId, sa.CalcOptionId, sa.EffValue1Text, sa.EffValue2Text, sa.EffValue3Text));

        sa.TargetId = 3;
        sa.EfficacyId = 2;
        sa.EffValue1Text = "30";
        sa.EfficacyId = 4;                                                         // changed by hand: values start afresh
        Assert.Equal(("0", 3L), (sa.EffValue1Text, sa.TargetId!.Value));
        sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        Assert.Equal((null, 1L, 2L, "0"), (sa.EfficacyId, sa.TargetId, sa.CalcOptionId, sa.EffValue1Text));   // ready for the next
    }

    [Fact]
    public void Active_effects_start_with_the_passive_defaults_and_a_new_efficacy_resets_the_values()
    {
        var active = CopyOf154976().Active;
        Assert.Equal((1L, 0L, 2L, "{}"), (active.TargetId, active.SubTargetId, active.CalcOptionId, active.EfficacyValuesText));

        var row = active.Effects.Single().Row;
        active.SelectedEffect = active.Effects.Single();
        Assert.Equal(row.EfficacyValues ?? "", active.EfficacyValuesText);       // loaded as stored

        active.ClearEffectCommand.Execute(null);
        Assert.Equal((null, 1L, 0L, 2L, "0", "{}"),
            (active.EfficacyId, active.TargetId, active.SubTargetId, active.CalcOptionId, active.EffVal1Text, active.EfficacyValuesText));

        active.EfficacyId = 3;
        active.EffVal1Text = "20";
        active.EfficacyValuesText = "{\"a\":1}";
        active.EfficacyId = 4;
        Assert.Equal(("0", "{}"), (active.EffVal1Text, active.EfficacyValuesText));
        active.EffVal1Text = "20";
        active.AddEffectCommand.Execute(null);
        Assert.False(active.MessageIsError, active.Message);
        Assert.Equal((null, 1L, 2L, "0", "{}"), (active.EfficacyId, active.TargetId, active.CalcOptionId, active.EffVal1Text, active.EfficacyValuesText));
        Assert.Equal("{}", Db.GetActiveSkill(active.ModId)!.Effects.Last().EfficacyValues);
    }
}
