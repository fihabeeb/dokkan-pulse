using System.Globalization;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>
/// V3.4 – deleting a form (and the transformations pointing to it) and a mod with its forms; release 3.0.0.
/// Always on a copy of the patches DB; the game DB is only read.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class Version34Tests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;

    public Version34Tests(GameDbFixture game) =>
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

    private static (string Table, long Id) Key(string row) { var p = row.Split('|'); return (p[0], long.Parse(p[1], CultureInfo.InvariantCulture)); }

    private int Backups() => Directory.Exists(_services.BackupsFolder) ? Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length : 0;

    /// <summary>Copies a row of <paramref name="table"/> (any) to a new id: a generic own row for tests.</summary>
    private void CloneRow(string table, long newId)
    {
        Execute($"CREATE TEMP TABLE t AS SELECT * FROM \"{table}\" LIMIT 1; UPDATE t SET id = {newId}; INSERT OR IGNORE INTO \"{table}\" SELECT * FROM t; DROP TABLE t;");
    }

    /// <summary>Base m; form f1 copied from official 1034031 (SAs, passive, active …); form f2 from scratch-ish.
    /// Transformations m → f1, f1 → f2, f2 → f1.</summary>
    private (long M, long F1, long F2) Chain()
    {
        var (m, forms) = ModWithForms(0);
        var f1 = Db.SuggestFormId(m);
        Db.AddFormFromCopy(m, f1, "Copied", m, "UI", "", CopySource.Game, 1034031);
        var f2 = Db.SuggestFormId(m);
        Db.AddForm(m, f2, "Second", f1, "P2", "");
        Db.CreateActiveSkill(f2, new ActiveSkillSetInput { Name = "F2 active" });
        Db.SaveTransformation(m, f1, 1, TransformationParams.Defaults);
        Db.SaveTransformation(f1, f2, 1, TransformationParams.Defaults with { MaxTurns = 3 });
        Db.SaveTransformation(f2, f1, 0, TransformationParams.Defaults);
        return (m, f1, f2);
    }

    // ------------------------------------------------------------------ Delete form

    [Fact]
    public void Delete_form_removes_exactly_its_rows_and_the_transformations_pointing_to_it()
    {
        var (m, f1, f2) = Chain();
        var m103 = Transformations(m).Single().Id;
        var f2103 = Transformations(f2).Single().Id;
        var plan = Db.PlanFormDeletion(f1);
        Assert.Equal(2, plan.PointingTransformations.Count);
        Assert.Equal([f2], plan.KeptForms.Select(f => f.FormId));
        Assert.Empty(plan.OutsideReferences);
        var pointing = new HashSet<(string, long)> { ("active_skills", m103), ("active_skills", f2103) };
        foreach (var o in new[] { m, f2 })
            foreach (var p in Params(o)) pointing.Add(("battle_params", p.Id));
        Assert.Equal(20, pointing.Count);
        var before = Snapshot();
        var backups = Backups();

        Db.DeleteForm(f1);
        var after = Snapshot();
        Assert.Equal(backups + 1, Backups());
        Assert.Empty(after.Except(before));                                                   // nothing added or changed
        var removed = before.Except(after).Select(Key).ToHashSet();
        Assert.Equal(plan.All.Rows.ToHashSet(), removed);

        // Every removed row is f1's own, or the 103 rows (and own params) of m and f2 that pointed to it.
        Assert.Empty(Params(m));
        Assert.Empty(Params(f2));
        Assert.All(removed, r => Assert.True(pointing.Contains(r) || IdAllocator.BelongsTo(r.Id, f1) || r.Id == f1 * 10 || r.Id == f1 * 10 + 1, $"{r}"));
        Assert.Contains(("cards", f1 * 10 + 1), removed);
        Assert.Contains(("active_skills", m103), removed);
        Assert.Contains(("battle_params", f1), removed);                                       // its own transformation's params
        Assert.Contains(("card_unique_infos", f1), removed);

        // The base and f2 keep everything else; f2 stays, unreachable.
        Assert.NotNull(Db.GetActiveSkill(m));
        Assert.NotNull(Db.GetActiveSkill(f2));
        var mod = Db.FindOwner(m)!.Mod;
        Assert.Equal([f2], mod.FormList.Select(f => f.FormId));
        Assert.Equal(ModStore.NoTransformsFrom, mod.FindForm(f2)!.TransformsFrom);
        Assert.Null(Db.FindOwner(f1));
        Assert.Throws<PatchDbException>(() => Db.DeleteForm(m));                              // the base: use Delete mod
    }

    [Fact]
    public void Delete_form_keeps_a_shared_condition_and_ultimate_special_and_leaves_outside_references_alone()
    {
        var (m, f1, f2) = Chain();
        var used = IdAllocator.IdFor(f1, 77);
        var unused = IdAllocator.IdFor(f1, 78);
        CloneRow("skill_causalities", used);
        CloneRow("skill_causalities", unused);
        CloneRow("ultimate_specials", f1);
        Execute($"UPDATE active_skill_sets SET causality_conditions = '{used}', ultimate_special_id = {f1} WHERE id = {m}");
        Execute($"UPDATE active_skill_sets SET ultimate_special_id = {f1} WHERE id = {f1}");
        // An active skill outside this mod (set 149966) that transforms into f1's card.
        Execute("INSERT INTO active_skills (id, active_skill_set_id, target_type, sub_target_type_set_id, calc_option, efficacy_type, eff_val1, eff_val2, eff_val3, efficacy_values, created_at, updated_at) " +
                $"VALUES (600149966, 149966, 1, 0, 0, 103, {f1 * 10 + 1}, 1, 149966, '{{}}', '2026-01-01', '2026-01-01')");
        var outsideBefore = Mine("SELECT * FROM active_skills WHERE id = 600149966", r => r.GetValue(6)).Single();

        var plan = Db.PlanFormDeletion(f1);
        Assert.Contains(used, plan.All.KeptConditions);
        Assert.DoesNotContain(unused, plan.All.KeptConditions);
        Assert.True(plan.All.KeptUltimateSpecial);
        Assert.Contains("149966", Assert.Single(plan.OutsideReferences));

        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(f1);
        var editor = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        Assert.True(editor.DeleteFormCommand.CanExecute(null));
        _dialogs.ConfirmAnswer = true;
        editor.DeleteFormCommand.Execute(null);
        var question = _dialogs.Confirms.Last(c => c.StartsWith("Delete form", StringComparison.Ordinal));
        Assert.Contains($"({f1})", question);
        Assert.Contains("the transformation of the base mod", question);
        Assert.Contains($"form {f2} \"Second\"", question);
        Assert.Contains("can't be reached", question);
        Assert.Contains($"Kept: condition {used}, still used by the base {m} (active skill {m}).", question);   // 3.0.2: says by whom
        Assert.Contains($"ultimate special {f1}", question);
        Assert.Contains("⚠ Active skill 149966", question);

        // Afterwards the switcher shows the base.
        var back = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        Assert.Equal(m, back.ModId);
        Assert.False(back.DeleteFormCommand.CanExecute(null));

        Assert.Single(Mine($"SELECT id FROM skill_causalities WHERE id = {used}", r => r.GetInt64(0)));
        Assert.Empty(Mine($"SELECT id FROM skill_causalities WHERE id = {unused}", r => r.GetInt64(0)));
        Assert.Single(Mine($"SELECT id FROM ultimate_specials WHERE id = {f1}", r => r.GetInt64(0)));
        Assert.Equal(outsideBefore, Mine("SELECT * FROM active_skills WHERE id = 600149966", r => r.GetValue(6)).Single());
        Assert.Empty(Transformations(m));
    }

    [Fact]
    public void Delete_form_asked_no_changes_nothing()
    {
        var (_, f1, _) = Chain();
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(f1);
        var before = Snapshot();
        _dialogs.ConfirmAnswer = false;
        Assert.IsType<ModEditorViewModel>(main.CurrentPage).DeleteFormCommand.Execute(null);
        Assert.Equal(before, Snapshot());
        Assert.NotNull(Db.FindOwner(f1));
    }

    // ------------------------------------------------------------------ Delete mod with forms

    [Fact]
    public void Delete_mod_with_a_chain_of_forms_leaves_nothing_of_the_mod()
    {
        var before = Snapshot();
        var (m, f1, f2) = Chain();
        var main = new MainViewModel(_services, _dialogs);
        main.OpenMod(f2);
        var editor = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        Assert.True(editor.DeleteModCommand.CanExecute(null));
        Assert.Equal("Deletes the base and all its forms.", editor.DeleteModNote);
        var backups = Backups();

        _dialogs.ConfirmAnswer = true;
        editor.DeleteModCommand.Execute(null);
        var question = _dialogs.Confirms.Last(c => c.StartsWith("Delete mod", StringComparison.Ordinal));
        Assert.Contains("and all its forms", question);
        Assert.Contains($"({f1})", question);
        Assert.Contains($"({f2})", question);
        Assert.Contains($"{m} → {f1}", question);
        Assert.Contains($"{f2} → {f1}", question);

        Assert.Equal(backups + 1, Backups());
        Assert.Equal(before, Snapshot());                                                      // as if it never existed
        Assert.All(new[] { m, f1, f2 }, id => Assert.Null(Db.FindOwner(id)));
        Assert.IsType<ModsListViewModel>(main.CurrentPage);
        Assert.Throws<PatchDbException>(() => Db.DeleteMod(f1));                               // not a mod any more
    }

    [Fact]
    public void Delete_mod_from_a_form_id_is_refused_in_core()
    {
        var (m, f1, _) = Chain();
        Assert.Throws<PatchDbException>(() => Db.DeleteMod(f1));
        Assert.NotNull(Db.FindOwner(m));
    }

    [Fact]
    public void The_version_is_3_0_2() => Assert.Equal("Dokkan Pulse 3.0.2", SettingsViewModel.VersionText);
}
