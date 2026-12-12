using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>
/// V3.3 – transformations (the 103 row + nine battle_params rows) and copying a character with its forms.
/// Always on a copy of the patches DB; the game DB is only read.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class Version33Tests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public Version33Tests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private PatchDb Db => _services.Db!;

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

    /// <summary>A base mod with cards and an active skill, and <paramref name="forms"/> forms (each with an active skill).</summary>
    private (long Mod, List<long> Forms) ModWithForms(int forms = 2)
    {
        var m = FreeMod();
        Db.CreateMod(m, "Gogeta", "Base", "");
        Db.CreateCards(m, CardRarity.Lr, 13, 823, "Gogeta", "Gogeta");
        Db.CreateActiveSkill(m, new ActiveSkillSetInput { Name = "Fusion" });
        var list = new List<long>();
        for (var i = 0; i < forms; i++)
        {
            var f = Db.SuggestFormId(m);
            Db.AddForm(m, f, $"Form {i + 1}", m, $"Form {i + 1} passive", "");
            Db.CreateActiveSkill(f, new ActiveSkillSetInput { Name = $"Form {i + 1} active" });
            list.Add(f);
        }
        return (m, list);
    }

    private static List<T> Query<T>(string path, string sql, Func<SqliteDataReader, T> read)
    {
        using var conn = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    private List<T> Mine<T>(string sql, Func<SqliteDataReader, T> read) => Query(Db.Path, sql, read);
    private List<T> Game<T>(string sql, Func<SqliteDataReader, T> read) => Query(_services.Game!.Path, sql, read);

    private void Execute(string sql)
    {
        using var conn = new SqliteConnection($"Data Source={Db.Path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>battle_params of a param_no in the patches DB: (id, idx, value) by id.</summary>
    private List<(long Id, long Idx, long Value)> Params(long paramNo) =>
        Mine($"SELECT id, idx, value FROM battle_params WHERE param_no = {paramNo} ORDER BY id", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));

    private List<ActiveSkillRow> Transformations(long set) =>
        Db.GetActiveSkill(set)?.Effects.Where(e => e.EfficacyType == PatchDb.Transformation).ToList() ?? [];

    private HashSet<string> Snapshot()
    {
        var tables = Mine("SELECT name FROM sqlite_master WHERE type = 'table'", r => r.GetString(0))
            .Where(t => Mine($"SELECT name FROM pragma_table_info('{t}')", r => r.GetString(0)).Contains("id")).ToList();
        var all = new HashSet<string>();
        foreach (var t in tables)
            foreach (var row in Mine($"SELECT * FROM \"{t}\"", r =>
                         $"{t}|{r.GetValue(r.GetOrdinal("id"))}|" +
                         string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)))))
                all.Add(row);
        return all;
    }

    private static bool BelongsToAny(string row, IEnumerable<long> ids)
    {
        var id = long.Parse(row.Split('|')[1], CultureInfo.InvariantCulture);
        return ids.Any(m => id == m || IdAllocator.BelongsTo(id, m) || id == m * 10 || id == m * 10 + 1);
    }

    // ------------------------------------------------------------------ §1 the rows

    [Fact]
    public void A_transformation_matches_the_official_layout_with_defaults()
    {
        var (m, forms) = ModWithForms(1);
        var f = forms[0];
        Db.AddActiveEffect(m, new ActiveSkillInput { EfficacyType = 2, TargetType = 1, CalcOption = 2, EffVal1 = 100, EfficacyValues = "{}", ThumbEffectId = 5011, EffectSeId = 44 });
        var backups = Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length;

        var t = Db.SaveTransformation(m, f, 1, TransformationParams.Defaults);
        Assert.Equal(backups + 1, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);    // one save

        // The 103 row: same columns as the game's, and target 1 / calc 0 / sub-target 0 like set 386's.
        var gameColumns = Game("SELECT name FROM pragma_table_info('active_skills') ORDER BY cid", r => r.GetString(0));
        Assert.Equal(gameColumns, Mine("SELECT name FROM pragma_table_info('active_skills') ORDER BY cid", r => r.GetString(0)));
        var official = Game("SELECT target_type, calc_option, sub_target_type_set_id, efficacy_values FROM active_skills WHERE active_skill_set_id = 386 AND efficacy_type = 103",
            r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3))).Single();
        var row = Transformations(m).Single();
        Assert.Equal(official, (row.TargetType, row.CalcOption, row.SubTargetTypeSetId!.Value, row.EfficacyValues!));
        Assert.Equal((f * 10 + 1, 1L, m), (row.EffVal1, row.EffVal2, row.EffVal3));
        Assert.Equal((5011L, 44L), (row.ThumbEffectId!.Value, row.EffectSeId!.Value));          // as the set's other rows
        Assert.True(IdAllocator.BelongsTo(row.Id, m));

        // Nine battle_params rows like official param 1637: idx 0–8 in id order, ids m, 1m … 8m.
        Assert.Equal(Game("SELECT name FROM pragma_table_info('battle_params') ORDER BY cid", r => r.GetString(0)),
            Mine("SELECT name FROM pragma_table_info('battle_params') ORDER BY cid", r => r.GetString(0)));
        Assert.Equal(Game("SELECT idx FROM battle_params WHERE param_no = 1637 ORDER BY id", r => r.GetInt64(0)), Params(m).Select(p => p.Idx));
        Assert.Equal(Enumerable.Range(0, 9).Select(i => IdAllocator.IdFor(m, i)), Params(m).Select(p => p.Id));
        Assert.Equal([0L, 0, 0, 0, 0, 0, m * 10 + 1, 1, 0], Params(m).Select(p => p.Value));

        Assert.Equal((f, 1L, m, true), (t.TargetId!.Value, t.Turn, t.ParamNo, t.OwnParams));
        Assert.Equal(m, Db.FindOwner(f)!.Form!.TransformsFrom);
    }

    [Fact]
    public void Saving_again_updates_the_one_row_and_its_params_and_sets_transforms_from()
    {
        var (m, forms) = ModWithForms(2);
        var (f1, f2) = (forms[0], forms[1]);
        Assert.Equal(m, Db.FindOwner(f2)!.Form!.TransformsFrom);                  // Add form's default …
        Db.SaveTransformation(f1, f2, 1, TransformationParams.Defaults);
        var p = new TransformationParams { MaxTurns = 3, BeginMovie = 1, EndMovie = 2, EndHpAbove = 70, EndHpBelow = 20, EndProbability = 50, LabelType = 3, BeginBgm = 537 };

        Db.SaveTransformation(f1, f2, 0, p);
        var row = Transformations(f1).Single();
        Assert.Equal((f2 * 10 + 1, 0L), (row.EffVal1, row.EffVal2));
        Assert.Equal([3L, 1, 2, 70, 20, 50, f1 * 10 + 1, 3, 537], Params(f1).Select(x => x.Value));
        Assert.Equal(9, Params(f1).Count);
        Assert.Equal(f1, Db.FindOwner(f2)!.Form!.TransformsFrom);                 // … now the form that transforms into it
        Assert.Equal(p, Db.GetTransformation(f1)!.Params);

        // Back into the base from a form: allowed, with a warning.
        Assert.NotNull(Db.TransformationWarning(f2, m));
        Assert.Null(Db.TransformationWarning(m, f1));
        Db.SaveTransformation(f2, m, 1, TransformationParams.Defaults);
        Assert.Equal(m * 10 + 1, Transformations(f2).Single().EffVal1);
    }

    [Fact]
    public void Remove_deletes_the_103_row_and_its_nine_params_only()
    {
        var (m, forms) = ModWithForms(1);
        Db.AddActiveEffect(m, new ActiveSkillInput { EfficacyType = 2, TargetType = 1, CalcOption = 2, EffVal1 = 100 });
        var before = Snapshot();
        Db.SaveTransformation(m, forms[0], 1, TransformationParams.Defaults);
        Db.RemoveTransformation(m);
        var after = Snapshot();
        Assert.Empty(Transformations(m));
        Assert.Empty(Params(m));
        Assert.Equal(before.Where(r => !r.StartsWith("cards|", StringComparison.Ordinal)), after.Where(r => !r.StartsWith("cards|", StringComparison.Ordinal)));
        Assert.Throws<PatchDbException>(() => Db.RemoveTransformation(m));
    }

    [Fact]
    public void Bad_targets_and_values_are_refused()
    {
        var (m, forms) = ModWithForms(1);
        var f = forms[0];
        var d = TransformationParams.Defaults;
        void Refused(Action a) => Assert.Throws<PatchDbException>(a);
        Refused(() => Db.SaveTransformation(f, f, 1, d));                                 // itself
        Refused(() => Db.SaveTransformation(m, m, 1, d));                                 // the base from the base
        Refused(() => Db.SaveTransformation(m, 154976, 1, d));                            // not this mod's form
        Refused(() => Db.SaveTransformation(m, f, -1, d));
        Refused(() => Db.SaveTransformation(m, f, 1, d with { EndHpAbove = 101 }));
        Refused(() => Db.SaveTransformation(m, f, 1, d with { EndHpBelow = -1 }));
        Refused(() => Db.SaveTransformation(m, f, 1, d with { EndProbability = 150 }));
        Refused(() => Db.SaveTransformation(m, f, 1, d with { LabelType = 999 }));
        Refused(() => Db.SaveTransformation(m, f, 1, d with { BeginMovie = 987_654_321 }));
        Assert.Empty(Params(m));
        Db.SaveTransformation(m, f, 1, d with { BeginMovie = 1, LabelType = 34 });       // existing ones are fine

        // Needs the active skill.
        var g = Db.SuggestFormId(m);
        Db.AddForm(m, g, "No active", m, "P", "");
        Refused(() => Db.SaveTransformation(g, f, 1, d));
    }

    [Fact]
    public void Only_one_103_row_per_set_and_effects_cant_touch_it()
    {
        var (m, forms) = ModWithForms(1);
        var t = new ActiveSkillInput { EfficacyType = PatchDb.Transformation, TargetType = 1, EffVal1 = forms[0] * 10 + 1 };
        Assert.Throws<PatchDbException>(() => Db.AddActiveEffect(m, t));
        var row = Db.SaveTransformation(m, forms[0], 1, TransformationParams.Defaults).Row;
        Assert.Throws<PatchDbException>(() => Db.UpdateActiveEffect(row.Id, t with { EffVal2 = 5 }));
        Assert.Throws<PatchDbException>(() => Db.DeleteActiveEffect(row.Id));
        var other = Db.AddActiveEffect(m, new ActiveSkillInput { EfficacyType = 2, TargetType = 1, CalcOption = 2 });
        Assert.Throws<PatchDbException>(() => Db.UpdateActiveEffect(other.Id, t));      // nor turned into one

        // A second 103 row (made outside the app) is refused on save.
        Execute($"INSERT INTO active_skills (id, active_skill_set_id, target_type, sub_target_type_set_id, calc_option, efficacy_type, eff_val1, eff_val2, eff_val3, created_at, updated_at) " +
                $"VALUES ({IdAllocator.IdFor(m, 50)}, {m}, 1, 0, 0, 103, {forms[0] * 10 + 1}, 1, 1637, '2026-01-01', '2026-01-01')");
        Assert.Contains("only one", Assert.Throws<PatchDbException>(() => Db.SaveTransformation(m, forms[0], 1, TransformationParams.Defaults)).Message);
    }

    // ------------------------------------------------------------------ §2 the section

    [Fact]
    public void The_active_skill_tab_section_saves_shows_and_protects_the_transformation()
    {
        var (m, forms) = ModWithForms(1);
        var f = forms[0];
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(m);
        var editor = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        var a = editor.Active;
        Assert.Equal([f], a.TransformTargets!.SearchItems("").Select(i => i.Id));     // this mod's forms, not itself
        Assert.Equal(("1", "0", 1L), (a.TransformTurnText, a.MaxTurnsText, a.LabelTypeId!.Value));
        Assert.Contains($"{m * 10 + 1}", a.ReturningCardText);

        a.SaveTransformationCommand.Execute(null);
        Assert.True(a.MessageIsError);                                                    // no target yet
        a.TransformTargetId = f;
        a.EndProbabilityText = "30";
        Assert.True(a.HasUnsavedChanges);
        a.SaveAll();                                                                       // Ctrl+S saves the section
        Assert.False(a.MessageIsError, a.Message);
        Assert.True(a.HasTransformation);
        Assert.False(a.HasUnsavedChanges);
        Assert.Equal(30, Db.GetTransformation(m)!.Params.EndProbability);

        // The 103 row in the effects table: labelled, never loaded into the effects form.
        var item = a.Effects.Single(e => e.Row.EfficacyType == PatchDb.Transformation);
        Assert.Equal($"Transformation → Form 1 ({f})", item.Effect);
        a.SelectedEffect = item;
        Assert.Null(a.EditingEffectId);
        Assert.Contains("Transformation section", a.Message);

        // The switcher shows what each form transforms from.
        Assert.EndsWith("← Base", editor.FormChoices.Single(c => c.Id == f).Label);

        _dialogs.ConfirmAnswer = true;
        a.RemoveTransformationCommand.Execute(null);
        Assert.False(a.HasTransformation);
        Assert.Empty(Params(m));
    }

    [Fact]
    public void The_section_needs_the_saved_active_skill()
    {
        var m = FreeMod();
        Db.CreateMod(m, "", "Base", "");
        Db.CreateCards(m, CardRarity.Tur, 13, 823, "x", "x");
        var a = new ModEditorViewModel(_services, _dialogs, m, () => { }).Active;
        Assert.False(a.SaveTransformationCommand.CanExecute(null));
        Assert.False(a.HasActive);
    }

    // ------------------------------------------------------------------ §3 copying with forms

    [Fact]
    public void Copy_only_this_card_drops_the_103_row_and_keeps_the_other_effects()
    {
        var m = FreeMod();
        var summary = Db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031);
        Assert.True(summary.Transforms);
        Assert.Empty(Transformations(m));
        Assert.Equal(3, Db.GetActiveSkill(m)!.Effects.Count);                             // set 386's other three rows
        Assert.Contains("left out", summary.Text);
        Assert.Empty(Params(m));
        Assert.False(Db.FindOwner(m)!.Mod.HasForms);
    }

    [Fact]
    public void Copy_an_official_card_with_its_forms_follows_the_chain_and_copies_the_battle_params()
    {
        var chain = Db.TransformChain(CopySource.Game, 1034031);
        Assert.Equal([4034040L], chain.Select(c => c.CardId));
        var m = FreeMod();
        var ids = Db.SuggestChainFormIds(m, rootIsForm: false, chain.Count);
        Assert.Equal(IdAllocator.FirstFormSuggestion(m, null), ids[0]);
        var f = ids[0];
        var before = Snapshot();
        int Backups() => Directory.Exists(_services.BackupsFolder) ? Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length : 0;
        var backups = Backups();

        var summary = Db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031, ids);
        Assert.Equal(backups + 1, Backups());                                               // one save
        var added = Snapshot().Except(before).ToList();
        Assert.All(added, r => Assert.True(BelongsToAny(r, [m, f]), r));                  // only the copy's IDs

        var form = Assert.Single(Db.FindOwner(m)!.Mod.FormList);
        Assert.Equal((f, m), (form.FormId, form.TransformsFrom));
        var row = Transformations(m).Single();
        Assert.Equal((f * 10 + 1, 0L, m), (row.EffVal1, row.EffVal2, row.EffVal3));       // turn as the source (0)
        var source = Game("SELECT value FROM battle_params WHERE param_no = 2047 ORDER BY idx", r => r.GetInt64(0));
        var copied = Params(m).Select(p => p.Value).ToList();
        Assert.Equal(source.Select((v, i) => i == 6 ? m * 10 + 1 : v), copied);            // idx 6 = the new returning card
        Assert.Equal(m, Db.GetCards(f).Awakened!.Long("leader_skill_set_id"));             // the form uses the base's leader
        Assert.Equal(f, Db.GetOwnIdentity(f)!.Id);
        Assert.Empty(Transformations(f));                                                  // 4034041 doesn't transform
        Assert.Equal(2, summary.FormLines.Count);
        Assert.Contains("copied from param 2047", summary.Text);
    }

    [Fact]
    public void Copy_my_mod_with_a_missing_param_and_a_cycle_back_to_the_base()
    {
        // 449966 transforms back into 149966 (made here on the test copy): the chain lists 449966 once.
        Execute("INSERT INTO active_skills (id, active_skill_set_id, target_type, sub_target_type_set_id, calc_option, efficacy_type, eff_val1, eff_val2, eff_val3, efficacy_values, created_at, updated_at) " +
                "VALUES (500449966, 449966, 1, 0, 0, 103, 1499661, 1, 449966, '{}', '2026-01-01', '2026-01-01')");
        var chain = Db.TransformChain(CopySource.Mine, 1499660);
        Assert.Equal([4499660L], chain.Select(c => c.CardId));
        var m = FreeMod();
        var ids = Db.SuggestChainFormIds(m, false, 1);
        var f = ids[0];

        var summary = Db.CreateModFromCopy(m, "", "Gogeta", "", CopySource.Mine, 1499660, ids);
        Assert.Equal(f * 10 + 1, Transformations(m).Single().EffVal1);
        Assert.Equal(m * 10 + 1, Transformations(f).Single().EffVal1);                     // back to the copy, not 149966
        Assert.Equal([0L, 0, 0, 0, 0, 0, m * 10 + 1, 1, 0], Params(m).Select(p => p.Value)); // param 149966: in neither DB
        Assert.Equal([0L, 0, 0, 0, 0, 0, f * 10 + 1, 1, 0], Params(f).Select(p => p.Value));
        Assert.Contains("defaults (param 149966 exists in neither DB)", summary.Text);
        Assert.Contains("back to the start", summary.Text);
        Assert.Equal(m, Db.FindOwner(f)!.Form!.TransformsFrom);
        Assert.Equal(4499661, Db.GetActiveEffect(149966)!.EffVal1);                         // the source is unchanged
        Assert.Equal(1499661, Db.GetActiveEffect(500449966)!.EffVal1);
    }

    [Fact]
    public void Add_form_by_copying_with_forms_adds_every_form_to_the_mod()
    {
        var m = FreeMod();
        Db.CreateMod(m, "", "Base", "");
        Db.CreateCards(m, CardRarity.Tur, 13, 823, "x", "x");
        var f1 = Db.SuggestFormId(m);
        var ids = Db.SuggestChainFormIds(f1, rootIsForm: true, 1);
        Assert.Equal(f1 + IdAllocator.FormStep, ids[0]);

        var (form, summary) = Db.AddFormFromCopy(m, f1, "Copied", m, "UI", "", CopySource.Game, 1034031, ids);
        var mod = Db.FindOwner(m)!.Mod;
        Assert.Equal([f1, ids[0]], mod.FormList.Select(x => x.FormId));
        Assert.Equal((m, f1), (mod.FindForm(f1)!.TransformsFrom, mod.FindForm(ids[0])!.TransformsFrom));
        Assert.Equal(ids[0] * 10 + 1, Transformations(f1).Single().EffVal1);
        Assert.All(new[] { f1, ids[0] }, id => Assert.Equal(m, Db.GetCards(id).Base!.Long("leader_skill_set_id")));
        Assert.False(Db.HasLeaderSkillSet(f1));
        Assert.Equal(2, summary.FormLines.Count);
    }

    [Fact]
    public void Bad_chain_form_ids_write_nothing()
    {
        var m = FreeMod();
        var before = Snapshot();
        Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031, [m]));          // not a form ID
        Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031, []));           // one is needed
        Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031, [449966]));     // taken
        Assert.Equal(before, Snapshot());
        Assert.Null(Db.FindOwner(m));
    }

    [Fact]
    public void New_mod_asks_each_time_and_shows_the_form_ids_before_writing()
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id, r => opened = r.ModId);
        list.StartNewModCommand.Execute(null);
        var form = list.NewMod!;
        var m = FreeMod();
        form.ModIdText = m.ToString(CultureInfo.InvariantCulture);
        form.PassiveName = "UI";
        form.IsCopyOfficial = true;
        form.SourceCardId = 1034031;
        Assert.True(form.CopyForms.SourceTransforms);
        Assert.Single(form.CopyForms.Forms);

        form.CreateCommand.Execute(null);
        Assert.Contains("choose", form.Error);                                              // the question must be answered
        Assert.Null(Db.FindOwner(m));

        form.CopyForms.IsWithForms = true;
        var row = form.CopyForms.Forms[0];
        Assert.Equal(IdAllocator.FirstFormSuggestion(m, null).ToString(CultureInfo.InvariantCulture), row.FormIdText);
        row.FormIdText = "449966";
        Assert.NotEqual("", row.Problem);                                                   // checked live
        row.FormIdText = (IdAllocator.FirstFormSuggestion(m, null) + IdAllocator.FormStep).ToString(CultureInfo.InvariantCulture);
        Assert.Equal("", row.Problem);

        form.CreateCommand.Execute(null);
        Assert.Equal("", form.Error);
        Assert.Equal(m, opened);
        Assert.Equal(IdAllocator.FirstFormSuggestion(m, null) + IdAllocator.FormStep, Db.FindOwner(m)!.Mod.FormList.Single().FormId);

        // A card that doesn't transform: no question.
        list.StartNewModCommand.Execute(null);
        list.NewMod!.IsCopyMine = true;
        list.NewMod.SourceCardId = 1549760;
        Assert.False(list.NewMod.CopyForms.SourceTransforms);
    }
}
