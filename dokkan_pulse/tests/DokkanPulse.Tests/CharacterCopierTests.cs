using System.Globalization;
using System.Text.RegularExpressions;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>V2.7: copying an official card or one of my mods into a new mod, on a COPY of mine 2.sqlite.</summary>
[Collection(GameDbCollection.Name)]
public sealed class CharacterCopierTests(GameDbFixture game) : IDisposable
{
    private const long Source = 154976;
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;

    public void Dispose() => _env.Dispose();

    // ------------------------------------------------------------------ helpers

    /// <summary>Rows of a table as stored, keyed by id.</summary>
    private Dictionary<long, Dictionary<string, object?>> Rows(string table, string where)
    {
        using var conn = _env.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM {table} WHERE {where}";
        using var r = cmd.ExecuteReader();
        var rows = new Dictionary<long, Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows[Convert.ToInt64(row["id"], CultureInfo.InvariantCulture)] = row;
        }
        return rows;
    }

    private static string In(IEnumerable<long> ids) => $"id IN ({string.Join(",", ids.DefaultIfEmpty(-1))})";

    /// <summary>The source's own rows in a table: those following 154976's ID scheme, by index.</summary>
    private static IEnumerable<(long Old, long New)> Scheme(Dictionary<long, Dictionary<string, object?>> source, long mod) =>
        source.Keys.Where(id => IdAllocator.BelongsTo(id, Source))
            .Select(id => { IdAllocator.TryGetIndex(id, Source, out var i); return (id, IdAllocator.IdFor(mod, i)); });

    /// <summary>
    /// Every column of the copy equals the source's, apart from <paramref name="except"/>, id and the timestamps;
    /// '' in the source may be NULL (or the column default 0) in the copy.
    /// </summary>
    private static void AssertSame(string table, Dictionary<string, object?> source, Dictionary<string, object?> copy, params string[] except)
    {
        var skip = except.Concat(["id", "created_at", "updated_at"]).ToHashSet();
        foreach (var (column, value) in source.Where(kv => !skip.Contains(kv.Key)))
        {
            var actual = copy[column];
            var ok = Equals(value, actual) || (value is string { Length: 0 } && (actual == null || Equals(actual, 0L)));
            Assert.True(ok, $"{table} {copy["id"]}: {column} = {actual ?? "NULL"}, source {source["id"]} has {value ?? "NULL"}");
        }
    }

    private static long L(object? v) => Convert.ToInt64(v, CultureInfo.InvariantCulture);

    /// <summary>A dump of every row a mod's character uses, to check the source isn't changed.</summary>
    private string Dump(long mod)
    {
        var c0 = mod * 10;
        var parts = new List<string>();
        foreach (var (table, where) in new[]
                 {
                     ("cards", $"id IN ({c0},{c0 + 1})"), ("card_card_categories", $"card_id IN ({c0},{c0 + 1})"),
                     ("card_specials", $"card_id IN ({c0},{c0 + 1})"), ("special_sets", $"id IN (SELECT special_set_id FROM card_specials WHERE card_id IN ({c0},{c0 + 1}))"),
                     ("specials", $"special_set_id IN (SELECT special_set_id FROM card_specials WHERE card_id IN ({c0},{c0 + 1}))"),
                     ("leader_skill_sets", $"id = {mod}"), ("leader_skills", $"leader_skill_set_id = {mod}"),
                     ("active_skill_sets", $"id = {mod}"), ("active_skills", $"active_skill_set_id = {mod}"), ("card_active_skills", $"active_skill_set_id = {mod}"),
                     ("passive_skill_sets", $"id = {mod}"), ("passive_skill_set_relations", $"passive_skill_set_id = {mod}"),
                     ("passive_skills", $"id IN (SELECT passive_skill_id FROM passive_skill_set_relations WHERE passive_skill_set_id = {mod})"),
                     ("skill_causalities", $"CAST(id AS TEXT) LIKE '%{mod}'"),
                 })
            foreach (var row in Rows(table, where).OrderBy(kv => kv.Key))
                parts.Add(table + ":" + string.Join("|", row.Value.Select(kv => $"{kv.Key}={kv.Value}")));
        return string.Join("\n", parts);
    }

    private long FreeMod() => Db.SuggestFreeModId(123456);

    private (string Name, string Description) SourcePassive(CopySource source, long card)
    {
        var set = Db.SourcePassiveSet(source, card)!;
        return (set.Name!, set.ItemizedDescription!);
    }

    // ------------------------------------------------------------------ copying my mod 154976

    [Fact]
    public void Copying_mod_154976_matches_it_column_for_column()
    {
        var before = Dump(Source);
        var mod = FreeMod();
        var (name, description) = SourcePassive(CopySource.Mine, 1549761);
        Assert.Equal("True Ultra Instinct", name);

        var summary = Db.CreateModFromCopy(mod, "UI copy", name, description, CopySource.Mine, 1549761);
        var now = Clock.Format(_env.Clock.Now);

        // The source is untouched, and the mod is in the app's list.
        Assert.Equal(before, Dump(Source));
        Assert.NotNull(Db.Mods.SingleOrDefault(m => m.ModId == mod));
        Assert.NotNull(Db.LastBackupPath);

        // Cards
        long b0 = IdAllocator.BaseCardId(mod), b1 = IdAllocator.AwakenedCardId(mod);
        var srcCards = Rows("cards", "id IN (1549760, 1549761)");
        var cards = Rows("cards", $"id IN ({b0}, {b1})");
        foreach (var (old, @new) in new[] { (1549760L, b0), (1549761L, b1) })
        {
            AssertSame("cards", srcCards[old], cards[@new], "passive_skill_set_id", "leader_skill_set_id", "open_at", "card_unique_info_id");
            Assert.Equal(mod, L(cards[@new]["card_unique_info_id"]));                 // V3.2: its own identity
            Assert.Equal((mod, mod), (L(cards[@new]["passive_skill_set_id"]), L(cards[@new]["leader_skill_set_id"])));
            Assert.Null(cards[@new]["optimal_awakening_grow_type"]);
            Assert.Equal((now, now, now), (cards[@new]["open_at"], cards[@new]["created_at"], cards[@new]["updated_at"]));
        }

        // Conditions: the 5 own ones re-created with the same definitions; the rest kept.
        var srcConditions = Rows("skill_causalities", "1 = 1");
        var ownConditions = Scheme(srcConditions, mod).ToList();
        Assert.Equal(5, ownConditions.Count);
        var conditions = Rows("skill_causalities", In(ownConditions.Select(x => x.New)));
        foreach (var (old, @new) in ownConditions) AssertSame("skill_causalities", srcConditions[old], conditions[@new]);
        string Mapped(object? text) => text is string { Length: > 0 } s
            ? Regex.Replace(s, @"\d+", m => ownConditions.Where(x => x.Old.ToString() == m.Value).Select(x => x.New.ToString()).FirstOrDefault() ?? m.Value)
            : "";

        // Every table: same rows by ID-scheme index, references re-pointed to the new mod.
        void Check(string table, string sourceWhere, Func<Dictionary<string, object?>, Dictionary<string, object?>, bool>? refs, params string[] except)
        {
            var src = Rows(table, sourceWhere);
            var map = Scheme(src, mod).ToList();
            Assert.Equal(src.Count, map.Count);
            var copy = Rows(table, In(map.Select(x => x.New)));
            Assert.Equal(src.Count, copy.Count);
            foreach (var (old, @new) in map)
            {
                var hasConditions = src[old].ContainsKey("causality_conditions");
                AssertSame(table, src[old], copy[@new], [.. except, .. hasConditions ? ["causality_conditions"] : Array.Empty<string>()]);
                if (hasConditions)
                    Assert.Equal(Mapped(src[old]["causality_conditions"]), copy[@new]["causality_conditions"] as string ?? "");
                if (refs != null) Assert.True(refs(src[old], copy[@new]), $"{table} {@new}: references not re-pointed");
                Assert.Equal((now, now), (copy[@new]["created_at"], copy[@new]["updated_at"]));
            }
        }

        long Card(object? old) => L(old) == 1549760 ? b0 : b1;
        long Own(object? old) { IdAllocator.TryGetIndex(L(old), Source, out var i); return IdAllocator.IdFor(mod, i); }

        Check("card_card_categories", "card_id IN (1549760, 1549761)", (s, c) => L(c["card_id"]) == Card(s["card_id"]), "card_id");
        Check("special_sets", "id IN (SELECT special_set_id FROM card_specials WHERE card_id IN (1549760, 1549761))", null);
        Check("specials", "special_set_id IN (SELECT special_set_id FROM card_specials WHERE card_id IN (1549760, 1549761))",
            (s, c) => L(c["special_set_id"]) == Own(s["special_set_id"]), "special_set_id");
        Check("card_specials", "card_id IN (1549760, 1549761)",
            (s, c) => L(c["card_id"]) == Card(s["card_id"]) && L(c["special_set_id"]) == Own(s["special_set_id"]), "card_id", "special_set_id");
        Check("leader_skill_sets", $"id = {Source}", null);
        Check("leader_skills", $"leader_skill_set_id = {Source}", (_, c) => L(c["leader_skill_set_id"]) == mod, "leader_skill_set_id");
        Check("active_skill_sets", $"id = {Source}", null);
        Check("active_skills", $"active_skill_set_id = {Source}", (_, c) => L(c["active_skill_set_id"]) == mod, "active_skill_set_id");
        Check("card_active_skills", $"active_skill_set_id = {Source}",
            (_, c) => L(c["card_id"]) == b1 && L(c["active_skill_set_id"]) == mod, "card_id", "active_skill_set_id");
        Check("passive_skill_sets", $"id = {Source}", null);
        Check("passive_skill_set_relations", $"passive_skill_set_id = {Source}",
            (_, c) => L(c["passive_skill_set_id"]) == mod && L(c["passive_skill_id"]) == L(c["id"]), "passive_skill_set_id", "passive_skill_id");
        // Row 20154976 "cancels" passive 19154976 (efficacy 110, value 1 = 2): the copy cancels its own row 19.
        Check("passive_skills", $"id IN (SELECT passive_skill_id FROM passive_skill_set_relations WHERE passive_skill_set_id = {Source})",
            (s, c) => L(c["eff_value2"]) == (L(s["efficacy_type"]) == 110 && L(s["eff_value1"]) == 2 ? Own(s["eff_value2"]) : L(s["eff_value2"])),
            "eff_value2");
        Assert.Equal(IdAllocator.IdFor(mod, 19), L(Rows("passive_skills", $"id = {IdAllocator.IdFor(mod, 20)}")[IdAllocator.IdFor(mod, 20)]["eff_value2"]));

        // The active skill still uses the same ultimate special (not copied).
        Assert.Equal(449966L, L(Rows("active_skill_sets", $"id = {mod}")[mod]["ultimate_special_id"]));

        // Nothing in the copy points at 154976's own IDs (its cards, or any ID in its scheme).
        foreach (var line in Dump(mod).Split('\n'))
        foreach (Match m in Regex.Matches(line, @"\d+"))
        {
            var n = long.Parse(m.Value, CultureInfo.InvariantCulture);
            Assert.False(IdAllocator.BelongsTo(n, Source) || n is 1549760 or 1549761, $"The copy still points at {n}: {line}");
        }

        Assert.Equal("2 cards, 18 categories, 2 SAs / 9 effects, leader 2 rows, passive 51 rows, active 1 effect, 5 conditions re-created, 9 built-in kept, own card identity. " +
                     "3 \"cancel ability\" effect(s) now cancel the copy's own passive / active skill.", summary.Text);
    }

    // ------------------------------------------------------------------ copying the official LR 1020310 / 1020311

    [Fact]
    public void Copying_the_official_LR_Goku_UI_gives_a_complete_mod()
    {
        var mod = FreeMod();
        var (name, description) = SourcePassive(CopySource.Game, 1020310);
        var causalitiesBefore = _env.Count("SELECT count(*) FROM skill_causalities");

        var summary = Db.CreateModFromCopy(mod, "", name, description, CopySource.Game, 1020310);

        long b0 = IdAllocator.BaseCardId(mod), b1 = IdAllocator.AwakenedCardId(mod);
        var (c0, c1) = Db.GetCards(mod);
        Assert.NotNull(c0);
        Assert.NotNull(c1);
        Assert.Equal(("Goku (Ultra Instinct)", 5L, 10L), (c1!.Name, c1.Long("rarity")!.Value, c1.Element));
        Assert.Equal((mod, mod), (c0!.Long("passive_skill_set_id")!.Value, c0.Long("leader_skill_set_id")!.Value));
        Assert.Null(c0.Long("potential_board_id"));
        Assert.Equal(20L, c1.Long("potential_board_id"));

        var categories = Db.GetCategories(mod);
        Assert.Equal(18, categories.Base.Count);
        Assert.True(categories.Same);

        var sas = Db.GetSuperAttacks(mod);
        Assert.Equal(["Perfect Instinct", "Supreme Kamehameha", "Perfect Instinct (Extreme)", "Supreme Kamehameha (Extreme)"], sas.Select(s => s.Set.Name));
        Assert.All(sas, s => { Assert.NotNull(s.Base); Assert.NotNull(s.Awakened); });
        Assert.Equal([7635L, 7637, 13690, 13692], sas.Select(s => s.Base!.ViewId));
        Assert.Equal([7636L, 7638, 13691, 13693], sas.Select(s => s.Awakened!.ViewId));
        Assert.Equal(8, sas.Sum(s => s.Effects.Count));
        Assert.Equal(IdAllocator.IdFor(mod, 1), sas[1].Set.Id);

        Assert.Equal(5, Db.GetLeaderSkills(mod).Count);
        Assert.Equal(6, Db.GetPassives(mod).Count);
        Assert.Equal(name, Db.GetSet(mod)!.Name);

        var active = Db.GetActiveSkill(mod)!;
        Assert.Equal("Strike of Fury", active.Set.Name);
        Assert.Equal(11L, active.Set.UltimateSpecialId);
        Assert.Equal(b1, active.CardRow!.CardId);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM card_active_skills WHERE card_id = {b0}"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM active_skills WHERE active_skill_set_id = {mod}")); // official 82 has no effect rows

        // Every condition is a built-in one: kept as it was, nothing re-created.
        Assert.Equal("{\"source\":\"713&685\",\"compiled\":[\"&\",713,685]}", active.Set.CausalityConditions);
        Assert.Equal(causalitiesBefore, _env.Count("SELECT count(*) FROM skill_causalities"));
        Assert.Equal(0, summary.ConditionsRecreated);
        Assert.True(summary.BuiltInKept > 0);
        Assert.Contains("4 SAs / 8 effects", summary.Text);
    }

    [Fact]
    public void Either_card_of_a_pair_copies_the_pair()
    {
        var a = FreeMod();
        Db.CreateModFromCopy(a, "", "UI", "", CopySource.Game, 1020310);
        var b = Db.SuggestFreeModId(a + 1);
        Db.CreateModFromCopy(b, "", "UI", "", CopySource.Game, 1020311);

        var (a0, a1) = Db.GetCards(a);
        var (b0, b1) = Db.GetCards(b);
        string[] own = ["id", "passive_skill_set_id", "leader_skill_set_id", "card_unique_info_id"];
        Assert.True(a0!.SameAs(b0!, own));
        Assert.True(a1!.SameAs(b1!, own));
        Assert.NotEqual(a0.Long("hp_init"), a1.Long("hp_init")); // the base and awakened cards really are the two different cards
        Assert.Equal(4, Db.GetSuperAttacks(b).Count);
    }

    [Fact]
    public void The_pickers_list_cards_with_a_passive_set_one_entry_per_pair()
    {
        var official = Db.CopyableCards(CopySource.Game);
        var goku = official.Find(1020310)!;
        Assert.Equal("Goku (Ultra Instinct)", goku.Name);
        Assert.Equal("LR · Super AGL · cards 1020310 + 1020311", goku.Detail);
        Assert.Null(official.Find(1020311));
        Assert.Contains(official.Search("Ultra Instinct"), i => i.Id == 1020310);

        var mine = Db.CopyableCards(CopySource.Mine);
        Assert.Equal("Goku (Ultra Instinct)", mine.Find(1549760)!.Name);
        Assert.Equal(1549760, PatchDb.PairBase(1549761));
    }

    // ------------------------------------------------------------------ refusing

    [Fact]
    public void A_clash_in_the_patches_DB_writes_nothing_and_names_the_ID()
    {
        var mod = FreeMod();
        var clash = IdAllocator.IdFor(mod, 3);
        _env.Execute($"INSERT INTO card_specials (id, card_id, special_set_id, style, view_id, card_costume_condition_id, created_at, updated_at) " +
                     $"VALUES ({clash}, 1, 1, 'Normal', 1, 0, 'x', 'x')");
        var cardsBefore = _env.Count("SELECT count(*) FROM cards");

        var ex = Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(mod, "", "UI", "", CopySource.Mine, 1549760));
        Assert.Contains($"card_specials {clash}", ex.Message);
        Assert.Contains("patches DB", ex.Message);
        Assert.Equal(cardsBefore, _env.Count("SELECT count(*) FROM cards"));
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM passive_skill_sets WHERE id = {mod}"));
        Assert.Null(Db.Mods.SingleOrDefault(m => m.ModId == mod));
        Assert.False(Directory.Exists(_env.BackupsFolder) && Directory.EnumerateFiles(_env.BackupsFolder).Any());
    }

    [Fact]
    public void A_clash_with_the_game_DB_writes_nothing_and_names_the_ID()
    {
        // 100000 is an official relation (row 0 of mod 100000).
        var ex = Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(100000, "", "UI", "", CopySource.Mine, 1549760));
        Assert.Equal("Can't copy into this mod ID: passive_skill_set_relations 100000 already exists in the game DB. Nothing was written.", ex.Message);
        Assert.Equal(0, _env.Count("SELECT count(*) FROM cards WHERE id IN (1000000, 1000001)"));
        Assert.Empty(Db.Mods);
    }

    [Fact]
    public void A_condition_in_neither_DB_stops_the_copy()
    {
        _env.Execute("UPDATE passive_skills SET causality_conditions = '{\"source\": \"987654321\", \"compiled\": 987654321}' WHERE id = 20154976");
        var mod = FreeMod();
        var ex = Assert.Throws<PatchDbException>(() => Db.CreateModFromCopy(mod, "", "UI", "", CopySource.Mine, 1549760));
        Assert.Contains("987654321", ex.Message);
        Assert.Equal(0, _env.Count($"SELECT count(*) FROM cards WHERE id = {IdAllocator.BaseCardId(mod)}"));
        Assert.Empty(Db.Mods);
    }

    // ------------------------------------------------------------------ conditions, single cards

    [Fact]
    public void Identical_own_conditions_are_shared_in_the_copy()
    {
        var a = FreeMod();
        Db.CreateMod(a, "", "Source", "");
        Db.CreateCards(a, CardRarity.Tur, 13, 823, "Goku", "Goku");
        var input = new PassiveInput { EfficacyType = 1, Conditions = Core.Conditions.ConditionExpression.ParseEditable("new1") };
        Db.AddPassive(a, input, [new CausalityInput(5, 9)]);
        Db.AddPassive(a, input, [new CausalityInput(5, 9)]);
        Assert.Equal(2, Db.GetModConditions(a).Count);

        var b = Db.SuggestFreeModId(a + 1);
        var summary = Db.CreateModFromCopy(b, "", "Copy", "", CopySource.Mine, IdAllocator.BaseCardId(a));
        Assert.Equal(1, summary.ConditionsRecreated);
        var conditions = Db.GetModConditions(b);
        Assert.Equal((b, 5L, 9L), (conditions.Single().Id, conditions.Single().CausalityType, conditions.Single().CauVal1));
        Assert.All(Db.GetPassives(b), p => Assert.Equal($"{{\"source\": \"{b}\", \"compiled\": {b}}}", p.CausalityConditions));
        Assert.All(Db.GetPassives(b), p => Assert.Equal("Copy", p.Name));
    }

    [Fact]
    public void A_source_with_one_card_gets_the_other_made_with_the_per_card_defaults()
    {
        var a = FreeMod();
        Db.CreateMod(a, "", "Source", "");
        Db.CreateCards(a, CardRarity.Tur, 22, 823, "Goku", "Goku");
        _env.Execute($"DELETE FROM cards WHERE id = {IdAllocator.BaseCardId(a)}");

        var b = Db.SuggestFreeModId(a + 1);
        var summary = Db.CreateModFromCopy(b, "", "Copy", "", CopySource.Mine, IdAllocator.AwakenedCardId(a));
        var (c0, c1) = Db.GetCards(b);
        Assert.Equal((100L, 40L, 10L), (c0!.Long("lv_max")!.Value, c0.Long("grow_type")!.Value, c0.Long("skill_lv_max")!.Value));
        Assert.Equal((120L, 41L), (c1!.Long("lv_max")!.Value, c1.Long("grow_type")!.Value));
        Assert.Null(c0.Long("potential_board_id"));
        Assert.Equal(22L, c1.Long("potential_board_id"));
        Assert.Contains("only card", summary.Text);
        Assert.Null(c0.Long("leader_skill_set_id"));
    }
}

/// <summary>V2.7: the New mod form's four ways to start.</summary>
[Collection(GameDbCollection.Name)]
public sealed class NewModStartTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();

    public NewModStartTests(GameDbFixture game) =>
        _services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);

    public void Dispose() => _tmp.Dispose();

    private (ModsListViewModel List, List<NewModResult> Opened) NewList()
    {
        var opened = new List<NewModResult>();
        var list = new ModsListViewModel(_services, _dialogs, _ => throw new InvalidOperationException("should open as a new mod"), opened.Add);
        list.StartNewModCommand.Execute(null);
        return (list, opened);
    }

    [Fact]
    public void Passive_only_is_the_V1_behaviour_and_the_default()
    {
        var (list, opened) = NewList();
        Assert.True(list.NewMod!.IsPassiveOnly);
        list.NewMod.PassiveName = "Passive Only";
        list.NewMod.CreateCommand.Execute(null);

        var result = Assert.Single(opened);
        Assert.Equal(ModEditorViewModel.PassiveTab, result.Tab);
        var (c0, c1) = _services.Db!.GetCards(result.ModId);
        Assert.Null(c0);
        Assert.Null(c1);
        Assert.Equal("Passive Only", _services.Db.GetSet(result.ModId)!.Name);
    }

    [Fact]
    public void From_scratch_makes_both_cards_and_starts_the_default_SA()
    {
        var (list, opened) = NewList();
        var form = list.NewMod!;
        form.IsFromScratch = true;
        form.PassiveName = "Scratch";
        form.NewIsLr = true;
        form.NewElementId = 13;
        form.NewCharacterId = 823;
        form.NewName = "Goku (Ultra Instinct)";
        Assert.NotEqual("", form.NewName);
        form.CreateCommand.Execute(null);

        var result = Assert.Single(opened);
        Assert.Equal((ModEditorViewModel.CardTab, true), (result.Tab, result.StartDefaultSa));
        var (c0, c1) = _services.Db!.GetCards(result.ModId);
        Assert.Equal((150L, 150L), (c0!.Long("lv_max")!.Value, c1!.Long("lv_max")!.Value));

        var editor = new ModEditorViewModel(_services, _dialogs, result.ModId, () => { });
        editor.ShowNewMod(result);
        Assert.Equal(ModEditorViewModel.CardTab, editor.SelectedTab);
        Assert.True(editor.SuperAttacks.IsDraft);
        Assert.Equal("12", editor.SuperAttacks.EballText);
        Assert.Contains("Created LR cards", editor.Card.Message);
    }

    [Fact]
    public void From_scratch_needs_the_card_fields()
    {
        var (list, opened) = NewList();
        list.NewMod!.IsFromScratch = true;
        list.NewMod.PassiveName = "Scratch";
        list.NewMod.CreateCommand.Execute(null);
        Assert.Empty(opened);
        Assert.Contains("element", list.NewMod.Error);
    }

    [Fact]
    public void Copying_an_official_card_fills_the_passive_and_opens_on_the_Card_tab_with_the_summary()
    {
        var (list, opened) = NewList();
        var form = list.NewMod!;
        form.IsCopyOfficial = true;
        Assert.NotNull(form.CopyList);
        form.CreateCommand.Execute(null);
        Assert.Empty(opened); // no passive name yet: can't create

        form.SourceCardId = 1020311;
        Assert.Equal("LR · Super AGL · cards 1020310 + 1020311", form.SourceDetail);
        Assert.NotEqual("", form.PassiveName);
        form.CreateCommand.Execute(null);

        var result = Assert.Single(opened);
        Assert.Equal(ModEditorViewModel.CardTab, result.Tab);
        Assert.StartsWith("Copied official card 1020310: 2 cards, 18 categories, 4 SAs / 8 effects", result.Message);

        var editor = new ModEditorViewModel(_services, _dialogs, result.ModId, () => { });
        editor.ShowNewMod(result);
        Assert.True(editor.Card.HasCards);
        Assert.Equal(result.Message, editor.Card.Message);
        Assert.False(editor.SuperAttacks.IsDraft);
        Assert.Equal(4, editor.SuperAttacks.SuperAttacks.Count);
    }

    [Fact]
    public void Copying_needs_a_card_and_switching_lists_clears_the_pick()
    {
        var (list, opened) = NewList();
        var form = list.NewMod!;
        form.IsCopyMine = true;
        form.PassiveName = "Mine";
        form.CreateCommand.Execute(null);
        Assert.Empty(opened);
        Assert.Equal("Choose the card to copy.", form.Error);

        form.SourceCardId = 1549760;
        Assert.Equal("Mine", form.PassiveName); // typed by hand: kept
        form.IsCopyOfficial = true;
        Assert.Null(form.SourceCardId);
    }
}
