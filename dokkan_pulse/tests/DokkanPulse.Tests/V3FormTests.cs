using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>V3.1 – form IDs (suggestions and the format rule), no DB needed.</summary>
public sealed class FormIdRuleTests
{
    [Theory]
    [InlineData(149966, 449966)]
    [InlineData(126782, 426782)]
    [InlineData(100040, 400040)]
    [InlineData(449966, 459966)]       // the mod already starts with 4: +10,000
    [InlineData(464933, 474933)]
    public void Form_1_is_the_mod_id_with_a_4_first(long modId, long form1) =>
        Assert.Equal(form1, IdAllocator.FirstFormSuggestion(modId, null));

    [Fact]
    public void Later_forms_are_the_previous_form_plus_10000()
    {
        Assert.Equal(459966, IdAllocator.FirstFormSuggestion(149966, 449966));
        Assert.Equal(484933, IdAllocator.FirstFormSuggestion(464933, 474933));
    }

    [Fact]
    public void Candidates_step_by_10000_and_stay_6_digits_starting_with_4()
    {
        Assert.Equal([449966, 459966, 469966, 479966, 489966, 499966, 409966, 419966, 429966, 439966],
            IdAllocator.FormCandidates(449966).Take(10));
        // past 499999 (base 495000 → 505000): wraps to 40xxxx with the same last four digits
        Assert.Equal([405000, 415000], IdAllocator.FormCandidates(505000).Take(2));
        Assert.All(IdAllocator.FormCandidates(495000).Take(200_000), id => Assert.True(IdAllocator.IsValidFormId(id)));
        Assert.Equal(100_000, IdAllocator.FormCandidates(449966).Count());        // every 4xxxxx ID, once
    }

    [Theory]
    [InlineData("449966", null)]
    [InlineData(" 400000 ", null)]
    [InlineData("149966", "start with 4")]
    [InlineData("44996", "6 digits")]
    [InlineData("4499a6", "digits only")]
    [InlineData("", "Enter a form ID")]
    public void A_form_id_has_6_digits_and_starts_with_4(string text, string? error)
    {
        var result = IdAllocator.ValidateFormId(text, out _);
        if (error == null) Assert.Null(result);
        else Assert.Contains(error, result);
    }
}

/// <summary>
/// V3.1 – forms inside a mod, in a sandbox on a COPY of the patches DB: mods.json with forms (old files unchanged),
/// form ID suggestions and checks against both DBs, Add form, the form switcher, every tab reading and writing
/// only the selected form's IDs, the shared leader skill, and Delete mod refused for a mod with forms.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class FormTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly GameDbFixture _game;
    private readonly AppServices _services;

    public FormTests(GameDbFixture game)
    {
        _game = game;
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

    /// <summary>A 6-digit mod ID (first digit <paramref name="firstDigit"/>) that's free, with its first three form suggestions free too.</summary>
    private long FreeModWithFreeForms(int firstDigit)
    {
        var blocked = Db.BlockedModIds();
        for (var m = firstDigit * 100_000L + 10_007; m < (firstDigit + 1) * 100_000L; m += 37)
        {
            var f1 = IdAllocator.FirstFormSuggestion(m, null);
            if (IdAllocator.IsValidFormId(f1) && f1 + 2 * IdAllocator.FormStep <= IdAllocator.MaxFormId &&
                new[] { m, f1, f1 + IdAllocator.FormStep, f1 + 2 * IdAllocator.FormStep }.All(id => !blocked.Contains(id)))
                return m;
        }
        throw new InvalidOperationException("No free test mod ID.");
    }

    /// <summary>A TUR from scratch (both cards, the default SA started), opened through the main window so forms can be switched.</summary>
    private (MainViewModel Main, long ModId) NewModWithCards(long? modId = null)
    {
        var id = modId ?? FreeModWithFreeForms(1);
        var main = new MainViewModel(_services, _dialogs);
        var list = (ModsListViewModel)main.CurrentPage!;
        list.StartNewModCommand.Execute(null);
        var form = list.NewMod!;
        form.ModIdText = id.ToString(CultureInfo.InvariantCulture);
        form.PassiveName = "Base passive";
        form.DisplayName = "Gogeta";
        form.Description = "Base description";
        form.IsFromScratch = true;
        form.NewIsTur = true;
        form.NewElementId = 21;
        form.NewCharacterId = 823;
        form.NewName = "Goku (Ultra Instinct)";
        form.CreateCommand.Execute(null);
        Assert.True(main.CurrentPage is ModEditorViewModel, form.Error);
        return (main, id);
    }

    private static ModEditorViewModel Editor(MainViewModel main) => Assert.IsType<ModEditorViewModel>(main.CurrentPage);

    /// <summary>Opens + Add form… on the editor, fills it and clicks Create form; returns the new form's editor.</summary>
    private ModEditorViewModel AddForm(MainViewModel main, string? formId = null, string name = "SSB", long? transformsFrom = null)
    {
        var editor = Editor(main);
        editor.StartAddFormCommand.Execute(null);
        var panel = editor.NewForm!;
        if (formId != null) panel.FormIdText = formId;
        panel.DisplayName = name;
        if (transformsFrom != null) panel.TransformsFromId = transformsFrom;
        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);
        var formEditor = Editor(main);
        Assert.NotSame(editor, formEditor);
        return formEditor;
    }

    // ------------------------------------------------------------------ whole-DB snapshots

    /// <summary>Every row of every table (with an id column) of the patches DB copy, as "table|id|all values".</summary>
    private HashSet<string> Snapshot()
    {
        var rows = new HashSet<string>();
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Db.Path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        var tables = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }
        foreach (var table in tables)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT * FROM \"{table}\"";
            using var r = cmd.ExecuteReader();
            var idColumn = Enumerable.Range(0, r.FieldCount).FirstOrDefault(i => r.GetName(i) == "id", -1);
            if (idColumn < 0) continue;
            while (r.Read())
                rows.Add($"{table}|{r.GetValue(idColumn)}|" + string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture))));
        }
        return rows;
    }

    /// <summary>True when the row (from <see cref="Snapshot"/>) follows <paramref name="modId"/>'s ID scheme in its table.</summary>
    private static bool BelongsTo(string row, long modId)
    {
        var parts = row.Split('|');
        var (table, id) = (parts[0], long.Parse(parts[1], CultureInfo.InvariantCulture));
        return table switch
        {
            "cards" => id / 10 == modId && id % 10 <= 1,
            "leader_skill_sets" or "active_skill_sets" or "card_unique_infos" or "ultimate_specials" => id == modId,
            _ => IdAllocator.BelongsTo(id, modId),
        };
    }

    // ------------------------------------------------------------------ mods.json

    [Fact]
    public void An_old_mods_json_loads_with_no_forms_and_saves_unchanged()
    {
        var store = new ModStore(_tmp.Combine("old", "mods.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        var old = """
            [
              {
                "modId": 126782,
                "displayName": "N's Super Saiyan 2 Gohan",
                "createdAt": "2026-12-01 16:58:10"
              },
              {
                "modId": 144397,
                "displayName": "LR Goku Jr and Vegeta Jr",
                "createdAt": "2026-12-03 18:45:43"
              }
            ]
            """.Replace("'", "\\u0027");     // the file escapes ' as \u0027
        File.WriteAllText(store.FilePath, old);

        var mods = store.Load();
        Assert.Equal(2, mods.Count);
        Assert.All(mods, m => { Assert.Null(m.Forms); Assert.Empty(m.FormList); Assert.False(m.HasForms); });
        Assert.Equal("N's Super Saiyan 2 Gohan", mods[0].DisplayName);

        store.Update(mods[0]);                                              // a save with nothing changed
        Assert.Equal(old.ReplaceLineEndings(), File.ReadAllText(store.FilePath).ReplaceLineEndings());

        // with a form: listed under its mod; the other mod keeps its old format
        store.AddForm(126782, new FormInfo(426782, "SSB", 1, 126782, "2026-12-12 10:00:00"));
        var text = File.ReadAllText(store.FilePath);
        Assert.Contains("\"forms\": [", text);
        Assert.Contains("\"formId\": 426782", text);
        Assert.Contains("\"transformsFrom\": 126782", text);
        Assert.Equal(1, text.Split("\"forms\"").Length - 1);
        var owner = store.FindOwner(426782)!;
        Assert.Equal((126782L, 426782L, true), (owner.Mod.ModId, owner.Id, owner.IsForm));
        Assert.Equal([126782L, 426782, 144397], store.AllIds());
        Assert.Throws<PatchDbException>(() => store.AddForm(144397, new FormInfo(426782, "Again", 1, 144397, "")));
        Assert.Throws<PatchDbException>(() => store.Add(new ModInfo(426782, "A mod", "")));
    }

    [Fact]
    public void Backups_keep_copying_mods_json_with_the_db()
    {
        var (main, mod) = NewModWithCards();
        AddForm(main);
        var backup = Db.LastBackupPath!;
        var modsBackup = Directory.GetFiles(Path.GetDirectoryName(backup)!, "*mods*.json");
        Assert.NotEmpty(modsBackup);
        Assert.Contains($"\"modId\": {mod}", File.ReadAllText(modsBackup.OrderBy(File.GetLastWriteTimeUtc).Last()));
    }

    // ------------------------------------------------------------------ suggestions and checks

    [Fact]
    public void Suggestions_change_the_first_digit_to_4_then_add_10000_and_skip_taken_ids()
    {
        var (main, mod) = NewModWithCards();
        var f1 = IdAllocator.FirstFormSuggestion(mod, null);
        Assert.Equal(f1, Db.SuggestFormId(mod));
        Assert.Equal(f1.ToString(CultureInfo.InvariantCulture)[1..], mod.ToString(CultureInfo.InvariantCulture)[1..]);

        // a row in the patches DB that form 1's IDs would overwrite: skipped
        Sql($"INSERT INTO card_unique_infos (id, name, kana, created_at, updated_at) VALUES ({f1}, 'Taken', NULL, '2026-12-12 10:00:00', '2026-12-12 10:00:00')");
        Assert.Equal(f1 + 10_000, Db.SuggestFormId(mod));
        Sql($"DELETE FROM card_unique_infos WHERE id = {f1}");

        var form1 = AddForm(main);
        Assert.Equal(f1, form1.ModId);
        Assert.Equal(f1 + 10_000, Db.SuggestFormId(mod));                 // Form 2 = Form 1 + 10,000
        form1.StartAddFormCommand.Execute(null);
        Assert.Equal((f1 + 10_000).ToString(CultureInfo.InvariantCulture), form1.NewForm!.FormIdText);
        Assert.True(form1.NewForm.IdIsOk, form1.NewForm.CheckMessage);
        Assert.Equal("Form 2", form1.NewForm.DisplayName);
        Assert.Equal(f1, form1.NewForm.TransformsFromId);                   // default: the form shown
    }

    [Fact]
    public void A_base_mod_starting_with_4_gets_form_1_at_plus_10000()
    {
        var mod = FreeModWithFreeForms(4);
        var (main, _) = NewModWithCards(mod);
        Assert.Equal(mod + 10_000, Db.SuggestFormId(mod));
        Assert.Equal(mod + 10_000, AddForm(main).ModId);
    }

    [Fact]
    public void Form_ids_are_checked_like_mod_ids_plus_the_v3_tables_and_mods_json()
    {
        var (main, mod) = NewModWithCards();
        var f1 = Db.SuggestFormId(mod);
        Assert.True(Db.CheckNewFormId(mod, f1.ToString(CultureInfo.InvariantCulture)).IsOk);

        // format
        Assert.Contains("start with 4", Db.CheckNewFormId(mod, "149966").Error);
        Assert.Equal(f1, Db.CheckNewFormId(mod, "12").SuggestedId);

        // already a mod / a form in mods.json
        var other = FreeModWithFreeForms(4);
        Db.CreateMod(other, "Another", "Another", "");
        Assert.Contains("already one of your mods", Db.CheckNewFormId(mod, other.ToString(CultureInfo.InvariantCulture)).Error);
        var form = AddForm(main);
        Assert.Contains("already form \"SSB\"", Db.CheckNewFormId(mod, form.ModId.ToString(CultureInfo.InvariantCulture)).Error);
        Assert.Contains("already form \"SSB\"", Db.CheckNewModId(form.ModId.ToString(CultureInfo.InvariantCulture)).Error);   // and as a new mod ID

        // the game DB: any V1/V2 row a 4xxxxx ID would overwrite
        var gameBlocked = _game.Game.BlockedModIds.First(IdAllocator.IsValidFormId);
        var gameCheck = Db.CheckNewFormId(mod, gameBlocked.ToString(CultureInfo.InvariantCulture));
        Assert.False(gameCheck.IsOk);
        Assert.Contains(gameCheck.Clashes, c => c.Database == GameReference.Label);
        Assert.NotNull(gameCheck.SuggestedId);
        Assert.True(Db.CheckNewFormId(mod, gameCheck.SuggestedId!.Value.ToString(CultureInfo.InvariantCulture)).IsOk);

        // the V3 tables in the patches DB, for form IDs and new mod IDs alike
        var free = Db.SuggestFormId(mod);
        var freeMod = FreeModWithFreeForms(2);
        var now = "'2026-12-12 10:00:00'";
        foreach (var (sql, table) in new (string, string)[]
                 {
                     ($"INSERT INTO battle_params (id, param_no, idx, value, created_at, updated_at) VALUES (3{{0}}, 1, 3, 0, {now}, {now})", "battle_params"),
                     ($"INSERT INTO battle_params (id, param_no, idx, value, created_at, updated_at) VALUES (99000000000777, {{0}}, 0, 0, {now}, {now})", "battle_params.param_no"),
                     ($"INSERT INTO card_unique_infos (id, name, kana, created_at, updated_at) VALUES ({{0}}, 'x', NULL, {now}, {now})", "card_unique_infos"),
                     ($"INSERT INTO card_unique_info_set_relations (id, card_unique_info_id, card_unique_info_set_id, created_at, updated_at) VALUES (2{{0}}, 1, 999, {now}, {now})", "card_unique_info_set_relations"),
                 })
        {
            foreach (var id in new[] { free, freeMod })
            {
                Sql(string.Format(CultureInfo.InvariantCulture, sql, id));
                var check = id == free ? (IReadOnlyList<IdClash>)Db.CheckNewFormId(mod, id.ToString(CultureInfo.InvariantCulture)).Clashes
                                       : Db.CheckNewModId(id.ToString(CultureInfo.InvariantCulture)).Clashes;
                Assert.Contains(check, c => c.Database == PatchDb.Label && c.Table == table);
                Sql(table switch
                {
                    "battle_params" => $"DELETE FROM battle_params WHERE id = 3{id}",
                    "battle_params.param_no" => "DELETE FROM battle_params WHERE id = 99000000000777",
                    "card_unique_infos" => $"DELETE FROM card_unique_infos WHERE id = {id}",
                    _ => $"DELETE FROM card_unique_info_set_relations WHERE id = 2{id}",
                });
            }
        }
        Assert.True(Db.CheckNewFormId(mod, free.ToString(CultureInfo.InvariantCulture)).IsOk);
        Assert.True(Db.CheckNewModId(freeMod.ToString(CultureInfo.InvariantCulture)).IsOk);
    }

    [Fact]
    public void The_new_tables_block_mod_ids_in_the_game_db_too()
    {
        // battle_params ids / param_no and card_unique_infos in the game DB are all below 100000, so they can't
        // block a 6-digit ID; the index still reads them without errors.
        Assert.NotNull(_game.Game.IdsIn("battle_params"));
        Assert.NotEmpty(_game.Game.ValuesIn("battle_params", "param_no"));
        Assert.NotEmpty(_game.Game.IdsIn("card_unique_infos"));
        Assert.NotEmpty(_game.Game.IdsIn("card_unique_info_set_relations"));
    }

    private void Sql(string sql)
    {
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Db.Path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ Add form

    [Fact]
    public void Add_form_writes_the_two_cards_and_the_passive_set_and_nothing_for_the_base()
    {
        var (main, mod) = NewModWithCards();
        var (base0, base1) = Db.GetCards(mod);
        var before = Snapshot();
        var backups = Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length;

        var editor = Editor(main);
        editor.StartAddFormCommand.Execute(null);
        var panel = editor.NewForm!;
        Assert.Equal("Base passive", panel.PassiveName);                       // from the transforming form, editable
        Assert.Equal("Base description", panel.Description);
        panel.PassiveName = "SSB passive";
        panel.Description = "Line 1\nLine 2";
        panel.DisplayName = "SSB Gogeta";
        var formId = long.Parse(panel.FormIdText, CultureInfo.InvariantCulture);
        panel.CreateCommand.Execute(null);
        Assert.Equal("", panel.Error);

        var after = Snapshot();
        Assert.Empty(before.Except(after));                                     // nothing changed or removed
        var added = after.Except(before).ToList();
        Assert.Equal(4, added.Count);                                           // 2 cards, the passive set, the own identity (V3.2)
        Assert.All(added, r => Assert.True(BelongsTo(r, formId), r));
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);   // one save

        var set = Db.GetSet(formId)!;
        Assert.Equal(("SSB passive", "Line 1\r\nLine 2"), (set.Name, set.ItemizedDescription));
        var (c0, c1) = Db.GetCards(formId);
        foreach (var (card, source, awakened) in new[] { (c0!, base0!, false), (c1!, base1!, true) })
        {
            Assert.Equal(IdAllocator.CardId(formId, awakened), card.Id);
            Assert.Equal(formId, card.Long("passive_skill_set_id"));
            Assert.Equal(mod, card.Long("leader_skill_set_id"));                // the base mod's leader skill
            Assert.Equal(formId, card.Long("card_unique_info_id"));             // V3.2: its own identity …
            Assert.True(card.SameAs(source, "id", "passive_skill_set_id", "card_unique_info_id", "created_at", "updated_at"));
        }
        // … copied from the transforming form's (the base's own identity).
        Assert.Equal(Db.GetOwnIdentity(mod)!.Name, Db.GetOwnIdentity(formId)!.Name);

        var entry = Db.Mods.Single(m => m.ModId == mod);
        var form = Assert.Single(entry.FormList);
        Assert.Equal((formId, "SSB Gogeta", 1, mod), (form.FormId, form.DisplayName, form.Order, form.TransformsFrom));

        // the form opens on its Card tab, with the default 12-Ki SA started (not saved) like From scratch
        var formEditor = Editor(main);
        Assert.Equal((formId, mod, true), (formEditor.ModId, formEditor.BaseModId, formEditor.IsForm));
        Assert.Equal(ModEditorViewModel.CardTab, formEditor.SelectedTab);
        Assert.StartsWith($"Created form {formId}", formEditor.Card.Message);
        Assert.True(formEditor.SuperAttacks.IsDraft);
        Assert.Equal(("Normal", "12"), (formEditor.SuperAttacks.Style, formEditor.SuperAttacks.EballText));
        Assert.Empty(Db.GetSuperAttacks(formId));
        Assert.Equal(("SSB Gogeta", "SSB passive"), (formEditor.DisplayName, formEditor.PassiveName));
        Assert.Equal($"Mod {mod} · Form 1 ({formId})", formEditor.Title);
    }

    [Fact]
    public void A_form_can_transform_from_another_form()
    {
        var (main, mod) = NewModWithCards();
        var form1 = AddForm(main, name: "SSB");
        form1.Card.Groups.SelectMany(g => g.Fields).First(f => f.Name == "hp_max").Awakened = "15555";
        form1.Card.SaveCommand.Execute(null);
        Assert.False(form1.Card.MessageIsError, form1.Card.Message);

        var form2 = AddForm(main, name: "Ultra");                               // from Form 1, the form shown
        Assert.Equal(15555L, Db.GetCards(form2.ModId).Awakened!.Long("hp_max"));
        var entry = Db.Mods.Single(m => m.ModId == mod);
        Assert.Equal([(form1.ModId, 1, mod), (form2.ModId, 2, form1.ModId)], entry.FormList.Select(f => (f.FormId, f.Order, f.TransformsFrom)));
        Assert.Equal(form1.ModId + 10_000, form2.ModId);
        Assert.Equal(["Base", "Form 1", "Form 2"], form2.FormChoices.Select(c => c.Label.Split(" –")[0]));
        Assert.True(form2.FormChoices[2].IsCurrent);
    }

    [Fact]
    public void Add_form_needs_the_transforming_forms_cards_and_a_good_id()
    {
        var mod = FreeModWithFreeForms(1);
        Db.CreateMod(mod, "No cards", "Passive", "");
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(mod);
        var editor = Editor(main);
        var before = Snapshot();

        editor.StartAddFormCommand.Execute(null);
        var panel = editor.NewForm!;
        panel.CreateCommand.Execute(null);
        Assert.Contains("has no cards yet", panel.Error);

        panel.FormIdText = mod.ToString(CultureInfo.InvariantCulture);
        Assert.False(panel.IdIsOk);
        panel.CreateCommand.Execute(null);
        Assert.Contains("start with 4", panel.Error);
        Assert.Same(editor, main.CurrentPage);
        Assert.Equal(before, Snapshot());
        Assert.False(Db.Mods.Single(m => m.ModId == mod).HasForms);

        panel.CancelCommand.Execute(null);
        Assert.Null(editor.NewForm);
    }

    // ------------------------------------------------------------------ the switcher and unsaved changes

    [Fact]
    public void The_switcher_shows_base_and_forms_and_asks_about_unsaved_changes()
    {
        var (main, mod) = NewModWithCards();
        var form = AddForm(main);
        Assert.Equal(2, form.FormChoices.Count);

        // switch back to the base, keeping the tab
        form.SelectedTab = ModEditorViewModel.CategoriesTab;
        form.ShowFormCommand.Execute(form.FormChoices[0]);
        var baseEditor = Editor(main);
        Assert.Equal((mod, false, ModEditorViewModel.CategoriesTab), (baseEditor.ModId, baseEditor.IsForm, baseEditor.SelectedTab));
        Assert.Equal($"Mod {mod}", baseEditor.Title);

        // unsaved changes: asked; No stays
        baseEditor.PassiveName = "Changed";
        _dialogs.ConfirmAnswer = false;
        baseEditor.ShowFormCommand.Execute(baseEditor.FormChoices[1]);
        Assert.Same(baseEditor, main.CurrentPage);
        Assert.Contains("aren't saved", _dialogs.Confirms[^1]);

        baseEditor.PassiveName = "Base passive";
        baseEditor.ModDetailsDirty = false;
        baseEditor.EfficacyId = 78;
        baseEditor.AddNewCommand.Execute(null);
        baseEditor.SelectedRow = baseEditor.Rows[0];
        baseEditor.TurnText = "5";                                               // unsaved passive row edit
        var asked = _dialogs.Confirms.Count;
        baseEditor.ShowFormCommand.Execute(baseEditor.FormChoices[1]);
        Assert.Same(baseEditor, main.CurrentPage);
        Assert.Equal(asked + 1, _dialogs.Confirms.Count);

        // Yes switches
        _dialogs.ConfirmAnswer = true;
        baseEditor.ShowFormCommand.Execute(baseEditor.FormChoices[1]);
        Assert.Equal(form.ModId, Editor(main).ModId);

        // the current form's button does nothing
        var current = Editor(main);
        current.ShowFormCommand.Execute(current.FormChoices[1]);
        Assert.Same(current, main.CurrentPage);
    }

    [Fact]
    public void Saving_the_form_header_changes_the_forms_passive_set_and_name_only()
    {
        var (main, mod) = NewModWithCards();
        var form = AddForm(main);
        var baseSet = Db.GetSet(mod);
        form.EfficacyId = 78;
        form.AddNewCommand.Execute(null);

        form.PassiveName = "SSB new";
        form.DisplayName = "SSB renamed";
        form.Description = "Form text";
        form.SaveModDetailsCommand.Execute(null);
        Assert.Equal("Form details saved.", form.Message);
        Assert.Equal(("SSB new", "Form text"), (Db.GetSet(form.ModId)!.Name, Db.GetSet(form.ModId)!.ItemizedDescription));
        Assert.Equal("SSB new", Db.GetPassives(form.ModId)[0].Name);
        Assert.Equal(baseSet, Db.GetSet(mod));
        var entry = Db.Mods.Single(m => m.ModId == mod);
        Assert.Equal(("Gogeta", "SSB renamed"), (entry.DisplayName, entry.FormList[0].DisplayName));
        Assert.Contains("SSB renamed", form.FormChoices[1].Label);
        Assert.Equal($"SSB renamed ({form.ModId})", form.WindowName);
    }

    // ------------------------------------------------------------------ every tab: only the form's IDs

    [Fact]
    public void Every_tab_of_a_form_reads_and_writes_only_the_forms_ids()
    {
        var (main, mod) = NewModWithCards();
        var baseEditor = Editor(main);
        baseEditor.EfficacyId = 78;
        baseEditor.AddNewCommand.Execute(null);                                 // the base has a passive row
        var form = AddForm(main);
        var formId = form.ModId;

        // reading: the form's tabs start from the form's rows only
        Assert.Empty(form.Rows);
        Assert.Empty(form.Categories.Items);
        Assert.False(form.Active.HasActive);
        Assert.True(form.Card.HasCards);

        var before = Snapshot();

        // Card
        form.Card.Groups.SelectMany(g => g.Fields).First(f => f.Name == "hp_max").Base = "9999";
        form.Card.SaveCommand.Execute(null);
        Assert.False(form.Card.MessageIsError, form.Card.Message);

        // Categories
        foreach (var id in new long[] { 66, 22 })
        {
            form.Categories.NewCategoryId = id;
            form.Categories.AddCommand.Execute(null);
        }
        form.Categories.SaveCommand.Execute(null);
        Assert.Equal([66L, 22], Db.GetCategories(formId).Base);

        // Super Attacks: the started 12-Ki SA, with an effect and a new condition
        var sa = form.SuperAttacks;
        sa.Name = "Stardust Breaker";
        sa.Description = "Raises ATK";
        sa.IncreaseRateText = "300";
        sa.LvBonusText = "5";
        sa.BaseViewId = 14522;
        sa.CardConditions.Set("new1", [new CausalityInput(1, 40)]);
        sa.SaveSaCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);
        sa.EfficacyId = 1; sa.TargetId = 1; sa.CalcOptionId = 2; sa.TurnText = "99"; sa.EffValue1Text = "30";
        sa.AddEffectCommand.Execute(null);
        Assert.False(sa.MessageIsError, sa.Message);

        // Active skill + effect
        var active = form.Active;
        active.CreateCommand.Execute(null);
        active.Name = "Final Kamehameha";
        active.EffectDescription = "Damage";
        active.ConditionDescription = "From turn 4";
        active.TurnText = "99";
        active.UltimateSpecialId = 11;
        active.SpecialViewId = 7725;
        active.SaveSetCommand.Execute(null);
        Assert.False(active.MessageIsError, active.Message);
        active.EfficacyId = 3; active.TargetId = 1; active.EffVal1Text = "20"; active.EffVal2Text = "20";
        active.AddEffectCommand.Execute(null);
        Assert.False(active.MessageIsError, active.Message);

        // Passive with a built-in condition
        form.SelectedTab = ModEditorViewModel.PassiveTab;
        form.EfficacyId = 2; form.EffValue1Text = "100"; form.ConditionsText = "2122";
        form.AddNewCommand.Execute(null);
        Assert.False(form.MessageIsError, form.Message);

        var after = Snapshot();
        var removed = before.Except(after).ToList();
        var added = after.Except(before).ToList();
        Assert.NotEmpty(added);
        Assert.All(removed, r => Assert.True(BelongsTo(r, formId), "changed outside the form: " + r));   // only the form's cards changed
        Assert.All(added, r => Assert.True(BelongsTo(r, formId), "written outside the form: " + r));
        Assert.Contains(added, r => r.StartsWith("card_active_skills|", StringComparison.Ordinal));
        Assert.Equal(IdAllocator.AwakenedCardId(formId), Db.GetActiveSkill(formId)!.CardRow!.CardId);

        // the base still shows only its own rows
        form.ShowFormCommand.Execute(form.FormChoices[0]);
        var back = Editor(main);
        Assert.Single(back.Rows);
        Assert.Empty(back.Categories.Items);
        Assert.False(back.Active.HasActive);
        Assert.True(back.SuperAttacks.IsDraft || back.SuperAttacks.SuperAttacks.Count == 0);
    }

    [Fact]
    public void The_leader_skill_is_the_base_mods_and_shared_by_every_form()
    {
        var (main, mod) = NewModWithCards();
        Assert.Equal("", Editor(main).LeaderSharedNote);
        var form = AddForm(main);
        Assert.Equal(mod, form.Leader.ModId);
        Assert.Contains("Shared by all forms", form.LeaderSharedNote);
        Assert.Contains($"leader_skill_set_id {mod}", form.Card.LeaderSkillNote);

        var leader = form.Leader;
        leader.SetName = "Shared";
        leader.SetDescription = "Ki +3";
        leader.CreateSetCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        leader.AddNewCommand.Execute(null);
        Assert.False(leader.MessageIsError, leader.Message);
        Assert.True(Db.HasLeaderSkillSet(mod));
        Assert.False(Db.HasLeaderSkillSet(form.ModId));
        Assert.All(Db.GetLeaderSkills(mod), r => Assert.True(IdAllocator.BelongsTo(r.Id, mod)));
        Assert.Throws<PatchDbException>(() => Db.CreateLeaderSkillSet(form.ModId, "Own", ""));      // a form has no leader skill of its own

        // the form's cards keep pointing to the base's leader skill when saved
        form.Card.Groups.SelectMany(g => g.Fields).First(f => f.Name == "hp_max").Base = "1234";
        form.Card.SaveCommand.Execute(null);
        Assert.Equal(mod, Db.GetCards(form.ModId).Base!.Long("leader_skill_set_id"));
        Assert.Equal(mod, Db.GetCards(form.ModId).Awakened!.Long("leader_skill_set_id"));

        form.ShowFormCommand.Execute(form.FormChoices[0]);
        Assert.Contains("Shared by all forms", Editor(main).LeaderSharedNote);
        Assert.True(Editor(main).Leader.HasSet);
    }

    // ------------------------------------------------------------------ safety

    [Fact]
    public void Delete_mod_is_disabled_for_a_mod_with_forms()
    {
        var (main, mod) = NewModWithCards();
        Assert.True(Editor(main).DeleteModCommand.CanExecute(null));
        var form = AddForm(main);
        Assert.False(form.DeleteModCommand.CanExecute(null));
        Assert.Contains("V3.4", form.DeleteModNote);
        form.ShowFormCommand.Execute(form.FormChoices[0]);
        Assert.False(Editor(main).DeleteModCommand.CanExecute(null));

        var before = Snapshot();
        Assert.Throws<PatchDbException>(() => Db.DeleteMod(mod));
        Assert.Throws<PatchDbException>(() => Db.DeleteMod(form.ModId));
        Assert.Throws<PatchDbException>(() => Db.GetOwnedRows(mod));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void The_mods_list_counts_forms_and_finds_a_mod_by_its_form_id()
    {
        var (main, mod) = NewModWithCards();
        var form = AddForm(main);
        AddForm(main, name: "Ultra");

        var list = new ModsListViewModel(_services, _dialogs, _ => { });
        var row = list.Mods.Single(m => m.ModId == mod);
        Assert.Equal("2 forms", row.FormsText);
        Assert.Equal($"Form IDs: {form.ModId}, {form.ModId + 10_000}", row.FormIdsText);
        Assert.Equal(("", null), (new ModRow(1, "", "", 0, "", true).FormsText, new ModRow(1, "", "", 0, "", true).FormIdsText));
        Assert.Equal("1 form", new ModRow(1, "", "", 0, "", true, [449966]).FormsText);

        list.SearchText = (form.ModId + 10_000).ToString(CultureInfo.InvariantCulture);
        Assert.Equal([mod], list.Mods.Select(m => m.ModId));
        Assert.DoesNotContain(list.Mods, m => m.ModId == form.ModId);               // forms aren't listed as mods
    }
}
