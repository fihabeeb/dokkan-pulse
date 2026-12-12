using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>
/// V2.1: reference lookups from the game DB (read-only), the element list, V2 IDs and the
/// extended mod-ID check. The patches DB is always a COPY of mine 2.sqlite.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class V2ReferenceTests(GameDbFixture game) : IDisposable
{
    private readonly PatchDbEnv _env = new(game.Game);
    private PatchDb Db => _env.Db;
    private GameReference Game => game.Game;

    public void Dispose() => _env.Dispose();

    // ------------------------------------------------------------------ lookups

    [Fact]
    public void Lookups_return_names()
    {
        Assert.Equal("Goku (Ultra Instinct)", Game.CardUniqueInfos.NameOf(594));
        Assert.Equal("594 – Goku (Ultra Instinct)", Game.CardUniqueInfos.Find(594)!.Label);
        Assert.Equal("High Compatibility", Game.LinkSkills.NameOf(1));
        Assert.NotEqual("", Game.LinkSkills.Find(1)!.Detail);          // its description
        Assert.Equal("", Game.CardUniqueInfos.NameOf(-1));
    }

    [Theory]
    [InlineData(LookupKind.Character, "characters", 1242)]
    [InlineData(LookupKind.CardUniqueInfo, "card_unique_infos", 1069)]
    [InlineData(LookupKind.LinkSkill, "link_skills", 133)]
    [InlineData(LookupKind.CardCategory, "card_categories", 99)]
    [InlineData(LookupKind.UltimateSpecial, "ultimate_specials", 129)]
    [InlineData(LookupKind.SpecialView, "special_views", 13163)]
    [InlineData(LookupKind.SpecialBonus, "special_bonuses", 19)]
    [InlineData(LookupKind.PotentialBoard, "potential_boards", 45)]
    public void Every_lookup_loads_all_rows_with_names(LookupKind kind, string table, int count)
    {
        var list = Game.Lookup(kind);
        Assert.Equal(table, list.Table);
        Assert.Equal(count, list.Items.Count);
        Assert.Same(list, Game.Lookup(kind));                           // loaded once
        Assert.True(list.Items.Count(i => i.Name.Length > 0) > count / 2, "most rows have a name");
    }

    [Fact]
    public void Lookups_search_by_words_or_id()
    {
        var hits = Game.CardUniqueInfos.Search("ultra instinct goku");
        Assert.Contains(hits, i => i.Id == 594);
        Assert.Equal(594, Game.CardUniqueInfos.Search("594")[0].Id);   // exact ID first
        Assert.Contains(Game.LinkSkills.Search("compatibility"), i => i.Id == 1);
        Assert.Empty(Game.CardCategories.Search("zzz no such category"));
        Assert.True(Game.SpecialViews.Search("", limit: 50).Count == 50);
    }

    [Fact]
    public void V2_table_ids_are_available()
    {
        Assert.Equal(17848, Game.IdsIn("cards").Count);
        Assert.Contains(1000400L, Game.IdsIn("cards"));
        foreach (var table in IdAllocator.V2Tables) Assert.NotEmpty(Game.IdsIn(table));
        Assert.Throws<ArgumentException>(() => Game.IdsIn("not_a_table"));
    }

    // ------------------------------------------------------------------ leader skill efficacy codes

    [Fact]
    public void Leader_efficacy_codes_in_use_come_with_counts_and_an_official_example()
    {
        var codes = Db.LeaderEfficacies();

        var e104 = Assert.Single(codes, c => c.EfficacyType == 104);
        Assert.Equal(1041, e104.GameUses);
        Assert.True(e104.MyUses > 0);
        Assert.Equal(e104.GameUses + e104.MyUses, e104.TotalUses);
        Assert.NotNull(e104.Example);
        Assert.Equal(6536, e104.Example.LeaderSkillId);
        Assert.Equal(101596, e104.Example.SetId);
        Assert.Equal("Warrior Born from Light", e104.Example.SetName);
        Assert.Contains("ATK +140%", e104.Example.Description);
        Assert.Equal("[120,140,120]", e104.Example.EfficacyValues);

        var e5 = Assert.Single(codes, c => c.EfficacyType == 5);
        Assert.Equal(2434, e5.GameUses);
        Assert.True(e5.MyUses > 0);
        Assert.NotNull(e5.Example);
        Assert.NotEqual("", e5.Example.SetName);

        Assert.Equal(23, Game.LeaderEfficacies.Count);                 // codes used by official leader skills
        Assert.True(codes.Count >= 23);
        Assert.Equal(codes.OrderBy(c => c.EfficacyType).Select(c => c.EfficacyType), codes.Select(c => c.EfficacyType));
    }

    // ------------------------------------------------------------------ element list

    [Fact]
    public void Element_list_loads_from_the_codes_folder()
    {
        var elements = game.Codes.Elements;
        Assert.Equal([10L, 11, 12, 13, 14, 20, 21, 22, 23, 24], elements.Entries.Select(e => e.Id));
        Assert.Equal("Super AGL", elements.Find(10)!.Name);
        Assert.Equal("Super PHY", elements.Find(14)!.Name);
        Assert.Equal("Extreme AGL", elements.Find(20)!.Name);
        Assert.Equal("Extreme PHY", elements.Find(24)!.Name);
        Assert.Empty(game.Codes.Problems);
    }

    // ------------------------------------------------------------------ IDs

    [Fact]
    public void Card_ids_and_prefix_ids()
    {
        Assert.Equal(1549760, IdAllocator.BaseCardId(154976));
        Assert.Equal(1549761, IdAllocator.AwakenedCardId(154976));
        Assert.Equal(1549761, IdAllocator.CardId(154976, awakened: true));

        Assert.Equal(154976, IdAllocator.IdFor(154976, 0));
        Assert.Equal(1154976, IdAllocator.IdFor(154976, 1));
        Assert.Equal(35154976, IdAllocator.IdFor(154976, 35));

        // each table its own counter
        Assert.Equal(2154976, IdAllocator.NextId([154976, 1154976], 154976));
        Assert.Equal(154976, IdAllocator.NextId([], 154976));
    }

    [Theory]
    [InlineData(IdScheme.Card, 1003911L, 100391L)]
    [InlineData(IdScheme.Card, 1003910L, 100391L)]
    [InlineData(IdScheme.Card, 1003912L, null)]          // a card ending in 2 is never a mod's card
    [InlineData(IdScheme.Card, 99991L, null)]
    [InlineData(IdScheme.Prefix, 2100000L, 100000L)]
    [InlineData(IdScheme.Prefix, 154976L, 154976L)]
    [InlineData(IdScheme.Prefix, 35154976L, 154976L)]
    [InlineData(IdScheme.Prefix, 1000000L, null)]
    [InlineData(IdScheme.Prefix, 99999L, null)]
    [InlineData(IdScheme.ModId, 154976L, 154976L)]
    [InlineData(IdScheme.ModId, 1154976L, null)]          // sets are numbered with the mod ID only
    public void Each_scheme_blocks_the_right_mod_id(IdScheme scheme, long id, long? modId)
    {
        Assert.Equal(modId, IdAllocator.BlockedModId(scheme, id));
        if (modId is { } m) Assert.True(IdAllocator.Clashes(scheme, id, m));
    }

    [Fact]
    public void Every_v1_v2_and_v3_table_has_a_scheme()
    {
        Assert.Equal(IdScheme.Card, IdAllocator.Schemes["cards"]);
        Assert.Equal(IdScheme.ModId, IdAllocator.Schemes["leader_skill_sets"]);
        Assert.Equal(IdScheme.ModId, IdAllocator.Schemes["active_skill_sets"]);
        foreach (var t in new[] { "card_card_categories", "card_specials", "special_sets", "specials", "leader_skills", "active_skills", "card_active_skills" })
            Assert.Equal(IdScheme.Prefix, IdAllocator.Schemes[t]);
        // V3: also checked for new mod and form IDs
        Assert.Equal(IdScheme.Prefix, IdAllocator.Schemes["battle_params"]);
        Assert.Equal(IdScheme.ModId, IdAllocator.Schemes["card_unique_infos"]);
        Assert.Equal(IdScheme.Prefix, IdAllocator.Schemes["card_unique_info_set_relations"]);
        Assert.Equal([("battle_params", "param_no", IdScheme.ModId)], IdAllocator.OtherIdColumns);
        Assert.Equal(17, IdAllocator.Schemes.Count);
    }

    // ------------------------------------------------------------------ mod ID check

    [Fact]
    public void A_mod_id_whose_card_ids_are_official_cards_is_refused()
    {
        // 100040 is free in the four V1 tables, but 1000400 / 1000401 are official game cards.
        var check = Db.CheckNewModId("100040");

        Assert.False(check.IsOk);
        Assert.Contains(new IdClash(GameReference.Label, "cards", 1000400), check.Clashes);
        Assert.Contains(new IdClash(GameReference.Label, "cards", 1000401), check.Clashes);
        Assert.DoesNotContain(check.Clashes, c => Sql_V1Tables.Contains(c.Table));
        Assert.Throws<PatchDbException>(() => Db.CreateMod(100040, "x", "x", ""));

        Assert.NotNull(check.SuggestedId);
        Assert.True(check.SuggestedId > 100040);
        Assert.True(Db.CheckNewModId(check.SuggestedId!.Value.ToString()).IsOk);
        Assert.Contains(100040L, Db.BlockedModIds());
    }

    private static readonly string[] Sql_V1Tables =
        ["passive_skills", "passive_skill_set_relations", "passive_skill_sets", "skill_causalities"];

    [Fact]
    public void The_suggested_free_id_is_free_in_every_table_of_both_databases()
    {
        var free = Db.SuggestFreeModId();
        Assert.True(Db.CheckNewModId(free.ToString()).IsOk);
        Assert.Empty(Db.ClashesFor(free));
        Assert.Empty(Game.RowsClashingWith(free));
        Assert.DoesNotContain(IdAllocator.BaseCardId(free), Game.IdsIn("cards"));
        Assert.DoesNotContain(IdAllocator.AwakenedCardId(free), Game.IdsIn("cards"));

        var mod = Db.CreateMod(free, "Free", "Free", "");               // still creatable as in V1
        Assert.Equal(free, mod.ModId);
    }

    [Fact]
    public void Mod_154976s_v2_rows_follow_the_id_rules()
    {
        const long m = 154976;
        var mine = Db.ClashesFor(m).Where(c => c.Database == PatchDb.Label).ToList();
        long[] Ids(string table) => mine.Where(c => c.Table == table).Select(c => c.Id).Order().ToArray();
        long[] Prefix(int count) => Enumerable.Range(0, count).Select(i => IdAllocator.IdFor(m, i)).ToArray();

        Assert.Equal([IdAllocator.BaseCardId(m), IdAllocator.AwakenedCardId(m)], Ids("cards"));
        Assert.Equal([1549760L, 1549761L], Ids("cards"));
        Assert.Equal(Prefix(36), Ids("card_card_categories"));          // 154976 … 35154976
        Assert.Equal(Prefix(4), Ids("card_specials"));
        Assert.Equal(Prefix(2), Ids("special_sets"));
        Assert.Equal(Prefix(9), Ids("specials"));
        Assert.Equal([m], Ids("leader_skill_sets"));
        Assert.Equal(Prefix(2), Ids("leader_skills"));
        Assert.Equal([m], Ids("active_skill_sets"));
        Assert.Equal([m], Ids("active_skills"));
        Assert.Equal([m], Ids("card_active_skills"));

        // the next row in each table continues its own counter
        Assert.Equal(IdAllocator.IdFor(m, 36), IdAllocator.NextId(Ids("card_card_categories"), m));
        Assert.Equal(IdAllocator.IdFor(m, 9), IdAllocator.NextId(Ids("specials"), m));
        Assert.Equal(IdAllocator.IdFor(m, 2), IdAllocator.NextId(Ids("leader_skills"), m));

        Assert.False(Db.CheckNewModId("154976").IsOk);
    }
}
