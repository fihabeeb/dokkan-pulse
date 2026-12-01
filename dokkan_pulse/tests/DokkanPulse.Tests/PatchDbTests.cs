using DokkanPulse.Core;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

/// <summary>New mod IDs: checked against BOTH databases' four V1 tables.</summary>
[Collection(GameDbCollection.Name)]
public class ModIdCheckTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    [Fact]
    public void Mod_id_100000_is_refused_because_of_official_game_rows()
    {
        var check = Db.CheckNewModId("100000");

        Assert.False(check.IsOk);
        Assert.Contains(new IdClash(GameReference.Label, "passive_skill_set_relations", 2100000), check.Clashes);
        Assert.Contains(new IdClash(GameReference.Label, "passive_skill_set_relations", 3100000), check.Clashes);
        Assert.Contains("can't be used", check.Error);
        Assert.Throws<PatchDbException>(() => Db.CreateMod(100000, "x", "x", ""));
        AssertGoodSuggestion(check, after: 100000);
    }

    [Fact]
    public void Mod_id_420000_is_refused_because_of_rows_in_both_databases()
    {
        var check = Db.CheckNewModId("420000");

        Assert.False(check.IsOk);
        Assert.Contains(new IdClash(GameReference.Label, "passive_skill_set_relations", 420000), check.Clashes);
        Assert.Contains(check.Clashes, c => c.Database == PatchDb.Label);
        Assert.Throws<PatchDbException>(() => Db.CreateMod(420000, "x", "x", ""));
        AssertGoodSuggestion(check, after: 420000);
    }

    [Theory]
    [InlineData("137942", PatchDb.Label, 17137942)]   // existing mod in the patches DB
    [InlineData("793057", PatchDb.Label, 7793057)]    // row 7 would be an old 7-digit mod
    public void Ids_whose_future_rows_exist_are_refused(string text, string database, long clashId)
    {
        var check = Db.CheckNewModId(text);
        Assert.False(check.IsOk);
        Assert.Contains(check.Clashes, c => c.Database == database && c.Id == clashId);
        AssertGoodSuggestion(check, after: long.Parse(text));
    }

    [Fact]
    public void A_free_id_is_accepted()
    {
        var free = Db.SuggestFreeModId(123456);
        var check = Db.CheckNewModId(free.ToString());
        Assert.True(check.IsOk, check.Error);
        Assert.Empty(check.Clashes);
        Assert.Null(check.SuggestedId);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("7793057")]
    [InlineData("abc")]
    public void Badly_formed_ids_are_refused_with_a_suggestion(string text)
    {
        var check = Db.CheckNewModId(text);
        Assert.False(check.IsOk);
        Assert.True(Db.CheckNewModId(check.SuggestedId!.Value.ToString()).IsOk);
    }

    [Fact]
    public void Suggestion_is_the_first_free_id_and_everything_before_it_is_blocked()
    {
        var blocked = Db.BlockedModIds();
        var first = Db.SuggestFreeModId();

        Assert.True(Db.CheckNewModId(first.ToString()).IsOk);
        for (var id = IdAllocator.MinModId; id < first; id++) Assert.Contains(id, blocked);
        // V1 tables alone blocked 3,000–5,000 (Concept.md: ~2,600 from the game DB). Since V2.1 the card,
        // SA, category, leader and active skill tables count too (official cards alone block ~9,000).
        Assert.InRange(blocked.Count, 15_000, 20_000);
    }

    [Fact]
    public void Blocked_set_agrees_with_the_full_clash_check()
    {
        var blocked = Db.BlockedModIds();
        var rng = new Random(42);
        var sample = blocked.OrderBy(_ => rng.Next()).Take(40)
            .Concat(Enumerable.Range(0, 40).Select(_ => (long)rng.Next(100000, 1000000)));

        foreach (var id in sample)
            Assert.Equal(blocked.Contains(id), Db.ClashesFor(id).Count > 0);
    }

    [Fact]
    public void One_of_your_own_mods_is_refused()
    {
        var free = Db.SuggestFreeModId(123456);
        Db.CreateMod(free, "Test", "Test Passive", "");
        var check = Db.CheckNewModId(free.ToString());
        Assert.False(check.IsOk);
        Assert.Contains("already one of your mods", check.Error);
        Assert.NotEqual(free, check.SuggestedId);
    }

    private void AssertGoodSuggestion(ModIdCheck check, long after)
    {
        Assert.NotNull(check.SuggestedId);
        Assert.True(check.SuggestedId > after);
        Assert.True(Db.CheckNewModId(check.SuggestedId!.Value.ToString()).IsOk);
    }
}

/// <summary>Milestone 4: create mod → add 3 passives → edit → delete, on a copy of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public class PatchDbWorkflowTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    private static PassiveInput Guard => new()
    {
        ExecTimingType = 1, EfficacyType = 78, TargetType = 1, CalcOption = 0, Turn = 1, Probability = 100,
    };

    [Fact]
    public void Saving_an_unchanged_row_writes_nothing()
    {
        var modId = Db.SuggestFreeModId(123456);
        Db.CreateMod(modId, "", "Unchanged Test", "");
        _env.Tick();
        var input = Guard with { Conditions = ConditionExpression.ParseSource("2122|(1742&1743)") };
        var row = Db.AddPassive(modId, input);
        var backups = _env.Backups.BackupsOf(_env.PatchPath).Count;
        _env.Tick();

        Assert.True(Db.IsUnchanged(row.Id, input));
        var again = Db.UpdatePassive(row.Id, input with { EfficacyValues = "  " });   // blank = "{}", same as stored

        Assert.Equal(row.UpdatedAt, again.UpdatedAt);
        Assert.Equal(row.UpdatedAt, Db.GetPassive(row.Id)!.UpdatedAt);
        Assert.Equal(backups, _env.Backups.BackupsOf(_env.PatchPath).Count);

        // a real change still saves (with a backup and a new updated_at)
        Assert.False(Db.IsUnchanged(row.Id, input with { EffValue1 = 1 }));
        var changed = Db.UpdatePassive(row.Id, input with { EffValue1 = 1 });
        Assert.NotEqual(row.UpdatedAt, changed.UpdatedAt);
        Assert.Equal(backups + 1, _env.Backups.BackupsOf(_env.PatchPath).Count);
    }

    [Fact]
    public void Conditions_that_mean_the_same_count_as_unchanged()
    {
        var row = new PassiveRow
        {
            ExecTimingType = 1, EfficacyType = 78, TargetType = 1, Turn = 1, Probability = 100, EfficacyValues = "{}",
            CausalityConditions = "{\"source\":\"2122|(1742&1743)\",\"compiled\":[\"|\",2122,[\"&\",1742,1743]]}",
        };
        var input = Guard with { Conditions = ConditionExpression.ParseSource("2122 | (1742 & 1743)") };
        Assert.True(PatchDb.Matches(row, input));
        Assert.False(PatchDb.Matches(row, input with { Conditions = ConditionExpression.ParseSource("2122|1742") }));
        Assert.False(PatchDb.Matches(row with { CausalityConditions = "{broken" }, input));
        Assert.False(PatchDb.Matches(row with { ExecGameType = 3 }, input));   // saving would reset it to 0
    }

    [Fact]
    public void Full_workflow_writes_rows_by_the_concept_rules()
    {
        var modId = Db.SuggestFreeModId(123456);
        long Id(int n) => IdAllocator.IdFor(modId, n);
        var otherRowsBefore = OtherRowCounts(modId);
        var oldPassive = Db.GetPassive(5137942);

        // ---- create mod ----
        var mod = Db.CreateMod(modId, "", "Strongest Test", "Line one\nLine two");
        Assert.Equal($"Strongest Test – {modId}", mod.DisplayName);
        Assert.Equal("2026-11-30 17:09:00", mod.CreatedAt);
        Assert.Contains(_env.Mods.Load(), m => m.ModId == modId);

        var set = Db.GetSet(modId)!;
        Assert.Equal("Strongest Test", set.Name);
        Assert.Equal("Line one\r\nLine two", set.ItemizedDescription);
        Assert.Equal(("2026-11-30 17:09:00", "2026-11-30 17:09:00"), (set.CreatedAt, set.UpdatedAt));
        Assert.Null(_env.Scalar($"SELECT sougou_only_itemized_description FROM passive_skill_sets WHERE id = {modId}"));
        Assert.Null(_env.Scalar($"SELECT kobetu_only_itemized_description FROM passive_skill_sets WHERE id = {modId}"));
        Assert.Single(_env.Backups.BackupsOf(_env.PatchPath));

        // ---- add 3 passives ----
        _env.Tick();
        var p1 = Db.AddPassive(modId, Guard);
        var backupBeforeP2Time = _env.Clock.Now;

        _env.Tick();
        var p2 = Db.AddPassive(modId,
            Guard with { EfficacyType = 90, EffValue1 = 50, EffValue2 = 20, Conditions = And(Ref(-1), Ref(2122)) },
            [new CausalityInput(1, 50)]);                       // new condition: HP above 50%

        _env.Tick();
        var p3 = Db.AddPassive(modId,
            Guard with { EfficacyType = 13, EffValue1 = 30, Conditions = Or(Ref(modId), Ref(-1)) },
            [new CausalityInput(5, 3)]);                        // reuse own condition + new one

        Assert.Equal([Id(0), Id(1), Id(2)], new[] { p1.Id, p2.Id, p3.Id });
        foreach (var p in new[] { p1, p2, p3 })
        {
            Assert.Equal("Strongest Test", p.Name);
            Assert.Equal(0, p.ExecGameType);
            Assert.Equal(p.CreatedAt, p.UpdatedAt);
            Assert.Equal("{}", p.EfficacyValues);
            Assert.Equal(new PassiveRelation(p.Id, modId, p.Id, p.CreatedAt, p.CreatedAt), Db.GetRelation(p.Id));
        }
        Assert.Equal("2026-11-30 17:09:01", p1.CreatedAt);
        Assert.Equal("2026-11-30 17:09:03", p3.CreatedAt);
        Assert.Null(p1.CausalityConditions);
        Assert.Equal($"{{\"source\": \"{modId}&2122\", \"compiled\": [\"&\", {modId}, 2122]}}", p2.CausalityConditions);
        Assert.Equal($"{{\"source\": \"{modId}|{Id(1)}\", \"compiled\": [\"|\", {modId}, {Id(1)}]}}", p3.CausalityConditions);

        var conds = Db.GetModConditions(modId);
        Assert.Equal([Id(0), Id(1)], conds.Select(c => c.Id));
        Assert.Equal((1L, 50L, "2026-11-30 17:09:02"), (conds[0].CausalityType, conds[0].CauVal1, conds[0].CreatedAt));
        Assert.Equal((5L, 3L), (conds[1].CausalityType, conds[1].CauVal1));
        Assert.Equal([Id(0), Id(1), Id(2)], Db.GetPassives(modId).Select(p => p.Id));

        // a backup before every save: create + 3 adds
        var backups = _env.Backups.BackupsOf(_env.PatchPath);
        Assert.Equal(4, backups.Count);
        var beforeP2 = backups.Single(b => b.EndsWith(backupBeforeP2Time.AddSeconds(1).ToString("yyyy-MM-dd_HHmmss") + ".sqlite"));
        Assert.Equal(1, _env.Count($"SELECT count(*) FROM passive_skills WHERE id = {p1.Id}", beforeP2));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM passive_skills WHERE id = {p2.Id}", beforeP2));

        // ---- edit ----
        _env.Tick(60);
        var edited = Db.UpdatePassive(p2.Id, Guard with { EfficacyType = 90, EffValue1 = 70, Turn = 2 });
        Assert.Equal(p2.Id, edited.Id);
        Assert.Equal((70L, 2L), (edited.EffValue1, edited.Turn));
        Assert.Null(edited.CausalityConditions);
        Assert.Equal(p2.CreatedAt, edited.CreatedAt);
        Assert.Equal("2026-11-30 17:10:03", edited.UpdatedAt);
        Assert.Equal([Id(0), Id(1)], Db.GetModConditions(modId).Select(c => c.Id)); // modId still used by p3

        _env.Tick();
        Db.UpdatePassive(p3.Id, Guard with { EfficacyType = 13, EffValue1 = 30 });
        Assert.Empty(Db.GetModConditions(modId));                                  // both now unused → removed
        Assert.True(Db.FindCondition(2122) != null);                                // built-in untouched

        _env.Tick();
        Db.UpdateMod(modId, "SSJ Test – renamed", "Renamed Passive", "New text");
        Assert.All(Db.GetPassives(modId), p => Assert.Equal(("Renamed Passive", "2026-11-30 17:10:05"), (p.Name, p.UpdatedAt)));
        Assert.Equal(("Renamed Passive", "New text"), (Db.GetSet(modId)!.Name, Db.GetSet(modId)!.ItemizedDescription));
        Assert.Equal("SSJ Test – renamed", _env.Mods.Find(modId)!.DisplayName);

        // ---- delete ----
        _env.Tick();
        Db.DeletePassive(p2.Id);
        Assert.Null(Db.GetPassive(p2.Id));
        Assert.Null(Db.GetRelation(p2.Id));
        Assert.Equal([Id(0), Id(2)], Db.GetPassives(modId).Select(p => p.Id));

        _env.Tick();
        Assert.Equal(Id(3), Db.AddPassive(modId, Guard).Id);                        // gap at row 1 not reused

        // everything outside the mod is exactly as before
        Assert.Equal(otherRowsBefore, OtherRowCounts(modId));
        Assert.Equal(oldPassive, Db.GetPassive(5137942));
        // one per save: create, 3 adds, 2 edits, rename, delete, add
        Assert.Equal(9, _env.Backups.BackupsOf(_env.PatchPath).Count);
    }

    [Fact]
    public void A_failed_save_writes_nothing()
    {
        var modId = Db.SuggestFreeModId(123456);
        Db.CreateMod(modId, "", "Rollback Test", "");
        _env.Execute("CREATE TRIGGER fail_rel BEFORE INSERT ON passive_skill_set_relations BEGIN SELECT RAISE(ABORT, 'boom'); END;");
        var passives = _env.Count("SELECT count(*) FROM passive_skills");
        var conds = _env.Count("SELECT count(*) FROM skill_causalities");

        Assert.ThrowsAny<Exception>(() =>
            Db.AddPassive(modId, Guard with { Conditions = Ref(-1) }, [new CausalityInput(1, 50)]));

        Assert.Equal(passives, _env.Count("SELECT count(*) FROM passive_skills"));
        Assert.Equal(conds, _env.Count("SELECT count(*) FROM skill_causalities"));
    }

    [Fact]
    public void Rows_not_created_in_the_app_are_never_changed()
    {
        Assert.Throws<PatchDbException>(() => Db.UpdatePassive(5137942, Guard));
        Assert.Throws<PatchDbException>(() => Db.DeletePassive(5137942));
        Assert.Throws<PatchDbException>(() => Db.AddPassive(137942, Guard));
        Assert.Throws<PatchDbException>(() => Db.UpdateMod(137942, "x", "x", "x"));
        Assert.Empty(_env.Backups.BackupsOf(_env.PatchPath));   // refused before any backup/write
    }

    [Fact]
    public void Invalid_input_is_refused_before_writing()
    {
        var modId = Db.SuggestFreeModId(123456);
        Db.CreateMod(modId, "", "Validation Test", "");
        var backups = _env.Backups.BackupsOf(_env.PatchPath).Count;

        Assert.Contains("doesn't exist", Assert.Throws<PatchDbException>(() =>
            Db.AddPassive(modId, Guard with { Conditions = Ref(999999999) })).Message);
        Assert.Throws<PatchDbException>(() => Db.AddPassive(modId, Guard with { EfficacyValues = "{broken" }));
        Assert.Throws<PatchDbException>(() => Db.AddPassive(modId, Guard with { Conditions = Ref(-2) }, [new CausalityInput(1)]));
        Assert.Throws<PatchDbException>(() => Db.AddPassive(modId, Guard, [new CausalityInput(1)]));
        Assert.Throws<PatchDbException>(() => Db.CreateMod(Db.SuggestFreeModId(200000), "", " ", ""));

        Assert.Empty(Db.GetPassives(modId));
        Assert.Equal(backups, _env.Backups.BackupsOf(_env.PatchPath).Count);
    }

    [Fact]
    public void Patches_db_without_the_v1_tables_is_rejected()
    {
        _env.Execute("DROP TABLE skill_causalities");
        var ex = Assert.Throws<PatchDbException>(() =>
            new PatchDb(_env.PatchPath, game.Game, _env.Mods, _env.Backups, _env.Clock));
        Assert.Contains("skill_causalities", ex.Message);
    }

    private Dictionary<string, long> OtherRowCounts(long modId) => new()
    {
        ["passive_skills"] = _env.Count("SELECT count(*) FROM passive_skills") - Db.GetPassives(modId).Count,
        ["relations"] = _env.Count($"SELECT count(*) FROM passive_skill_set_relations WHERE passive_skill_set_id <> {modId}"),
        ["sets"] = _env.Count($"SELECT count(*) FROM passive_skill_sets WHERE id <> {modId}"),
        ["causalities"] = _env.Count("SELECT count(*) FROM skill_causalities") - Db.GetModConditions(modId).Count,
    };
}

public class BackupServiceTests
{
    [Fact]
    public void Keeps_only_the_newest_backups_and_handles_same_second_saves()
    {
        using var tmp = new TempFolder();
        var db = TestFiles.CopyOfPatchDb(tmp);
        var clock = new FixedClock(new DateTime(2026, 11, 30, 17, 9, 0));
        var service = new BackupService(tmp.Combine("backups"), keepCount: 3, clock);
        File.WriteAllText(tmp.Combine("backups_unrelated.txt"), "x");

        var first = service.Backup(db);
        var sameSecond = service.Backup(db);
        clock.Now = clock.Now.AddMinutes(1);
        service.Backup(db);
        clock.Now = clock.Now.AddMinutes(1);
        var newest = service.Backup(db);

        Assert.EndsWith("patches_copy_2026-11-30_170900.sqlite", first);
        Assert.EndsWith("patches_copy_2026-11-30_170900_2.sqlite", sameSecond);
        var kept = service.BackupsOf(db);
        Assert.Equal(3, kept.Count);
        Assert.Equal(newest, kept[0]);
        Assert.DoesNotContain(first, kept);
        Assert.Equal(new FileInfo(db).Length, new FileInfo(newest).Length);
    }
}

[Collection(GameDbCollection.Name)]
public class GameReferenceTests(GameDbFixture fixture)
{
    private GameReference Game => fixture.Game;

    [Fact]
    public void Loads_built_in_conditions()
    {
        Assert.Equal(3749, Game.Causalities.Count);
        Assert.True(Game.HasCausality(2122));
        Assert.True(Game.HasCausality(4));
        Assert.False(Game.HasCausality(154976));
        Assert.All(Game.Causalities, c => Assert.InRange(c.Id, 1, 3999));
    }

    [Fact]
    public void Describes_conditions_in_plain_words()
    {
        var c = Game.GetCausality(2122)!;
        var text = Game.Describe(c);
        Assert.StartsWith("2122 – ", text);
        Assert.Contains(fixture.Codes.Causalities.Find(c.CausalityType)!.Name, text);

        var unknown = GameReference.DescribeCausality(new SkillCausality(1, 777, 1, 2, 3, "", ""), fixture.Codes);
        Assert.Equal("1 – unknown causality type 777 (values 1, 2, 3)", unknown);

        var hp = GameReference.DescribeCausality(new SkillCausality(9, 1, 50, 0, 0, "", ""), fixture.Codes);
        Assert.Equal("9 – HP is above % (HP Percent = 50)", hp);

        var dragon = GameReference.DescribeCausality(new SkillCausality(9, 64, 5, 3, 0, "", ""), fixture.Codes);
        Assert.Equal("9 – Amount of Dragon Balls Required to Activate (Greater Than, Amount of Dragon Balls = 3)", dragon);
    }

    [Fact]
    public void Search_puts_the_exact_id_first_and_matches_words()
    {
        Assert.Equal(2122, Game.SearchCausalities("2122")[0].Id);
        var hp = Game.SearchCausalities("HP is above");
        Assert.NotEmpty(hp);
        Assert.All(hp, c => Assert.Equal(1, c.CausalityType));
    }

    [Fact]
    public void Knows_the_ids_in_all_four_tables()
    {
        Assert.Contains(420000L, Game.IdsIn("passive_skill_set_relations"));
        Assert.Equal(28229, Game.IdsIn("passive_skills").Count);
        Assert.Equal(4137, Game.IdsIn("passive_skill_sets").Count);
    }

    [Fact]
    public void Game_db_is_not_modified()
    {
        Assert.Equal(fixture.Before, (new FileInfo(fixture.GamePath).Length, File.GetLastWriteTimeUtc(fixture.GamePath)));
        Assert.False(File.Exists(fixture.GamePath + "-journal"));
        Assert.False(File.Exists(fixture.GamePath + "-wal"));
    }
}

/// <summary>Fixes after milestone 4: locked DB, mods.json backups, CreateMod undo.</summary>
[Collection(GameDbCollection.Name)]
public class PatchDbSafetyTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    private static PassiveInput Guard => new() { ExecTimingType = 1, EfficacyType = 78, TargetType = 1, Probability = 100 };

    /// <summary>Like DB Browser / SQLiteStudio with unsaved edits: an open write transaction.</summary>
    private Microsoft.Data.Sqlite.SqliteConnection HoldLock(string kind)
    {
        var other = _env.Open();
        using var cmd = other.CreateCommand();
        cmd.CommandText = $"BEGIN {kind}; UPDATE passive_skills SET turn = turn WHERE id = 5137942;";
        cmd.ExecuteNonQuery();
        return other;
    }

    [Theory]
    [InlineData("IMMEDIATE")]   // unsaved changes in another program
    [InlineData("EXCLUSIVE")]   // another program mid-commit: even reads are blocked
    public void Locked_db_fails_within_about_two_seconds_with_a_clear_message(string kind)
    {
        var modId = Db.SuggestFreeModId(123456);
        Db.CreateMod(modId, "", "Lock Test", "");
        var backups = _env.Backups.BackupsOf(_env.PatchPath).Count;

        using (HoldLock(kind))
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var ex = Assert.Throws<DatabaseLockedException>(() => Db.AddPassive(modId, Guard));
            watch.Stop();

            Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 4);
            Assert.Contains("locked by another program", ex.Message);
            Assert.Contains("SQLiteStudio or DB Browser", ex.Message);
            Assert.Contains("Nothing was changed", ex.Message);
        }

        Assert.Empty(Db.GetPassives(modId));
        Assert.Equal(backups, _env.Backups.BackupsOf(_env.PatchPath).Count);   // no pointless backup
        Assert.Single(new[] { Db.AddPassive(modId, Guard) });                  // works once released
    }

    [Fact]
    public void Creating_a_mod_on_a_locked_db_fails_cleanly()
    {
        var modId = Db.SuggestFreeModId(123456);
        using (HoldLock("IMMEDIATE"))
            Assert.Throws<DatabaseLockedException>(() => Db.CreateMod(modId, "", "Lock Test", ""));

        Assert.Null(Db.GetSet(modId));
        Assert.Empty(_env.Mods.Load());
    }

    [Fact]
    public void Mods_json_is_backed_up_next_to_each_db_backup()
    {
        var first = Db.SuggestFreeModId(123456);
        Db.CreateMod(first, "", "First", "");               // mods.json didn't exist yet → no companion
        var firstBackup = Db.LastBackupPath!;
        Assert.False(File.Exists(BackupService.CompanionPath(firstBackup, _env.Mods.FilePath)));

        _env.Tick();
        var second = Db.SuggestFreeModId(first + 1);
        Db.CreateMod(second, "", "Second", "");
        var companion = BackupService.CompanionPath(Db.LastBackupPath!, _env.Mods.FilePath);

        Assert.EndsWith("_2026-11-30_170901.mods.json", companion);
        var saved = new ModStore(companion).Load();
        Assert.Equal([first], saved.Select(m => m.ModId));    // the list as it was before this save
        Assert.Equal(2, _env.Mods.Load().Count);
    }

    [Fact]
    public void Pruning_removes_the_mods_json_backup_with_its_db_backup()
    {
        using var env = new PatchDbEnv(game.Game, keepBackups: 2);
        var modId = env.Db.SuggestFreeModId(123456);
        env.Db.CreateMod(modId, "", "Prune Test", "");
        for (var i = 0; i < 4; i++)
        {
            env.Tick();
            env.Db.AddPassive(modId, Guard);
        }

        var kept = env.Backups.BackupsOf(env.PatchPath);
        Assert.Equal(2, kept.Count);
        var files = Directory.GetFiles(env.BackupsFolder).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(4, files.Count);   // 2 × (.sqlite + .mods.json)
        Assert.All(kept, k => Assert.True(File.Exists(BackupService.CompanionPath(k, env.Mods.FilePath))));
    }

    [Fact]
    public void Create_mod_removes_its_set_row_if_mods_json_cant_be_written()
    {
        var modId = Db.SuggestFreeModId(123456);
        var sets = _env.Count("SELECT count(*) FROM passive_skill_sets");
        Directory.CreateDirectory(_env.Mods.FilePath + ".tmp");   // makes the mods.json write fail

        var ex = Assert.Throws<PatchDbException>(() => Db.CreateMod(modId, "", "Undo Test", ""));

        Assert.Contains("Couldn't save mods.json", ex.Message);
        Assert.Contains("nothing was left in the DB", ex.Message);
        Assert.Null(Db.GetSet(modId));
        Assert.Equal(sets, _env.Count("SELECT count(*) FROM passive_skill_sets"));
        Assert.Empty(_env.Mods.Load());

        Directory.Delete(_env.Mods.FilePath + ".tmp");
        Assert.True(Db.CheckNewModId(modId.ToString()).IsOk);      // the ID is free again
    }
}
