using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Conditions;

namespace DokkanPulse.Core.Data;

/// <summary>
/// The game's own data (database_decrypted.db), always opened READ-ONLY.
/// V1 uses its skill_causalities (built-in conditions) and the IDs of the four V1 tables; those load
/// at start-up. The V2 data (picker lists, IDs of the character tables, leader skill efficacy codes)
/// loads the first time it's asked for, so start-up isn't slower.
/// </summary>
public sealed class GameReference
{
    public const string Label = "game DB";

    private readonly Dictionary<long, SkillCausality> _causalities;
    private readonly Dictionary<string, IReadOnlyList<long>> _ids = [];
    private readonly Dictionary<string, IReadOnlyList<long>> _v2Ids = [];
    private readonly Dictionary<string, IReadOnlyList<long>> _columnValues = [];
    private readonly Dictionary<LookupKind, LookupList> _lookups = [];
    private readonly Lock _lock = new();
    private readonly Lazy<IReadOnlyDictionary<long, IReadOnlyList<(string Table, long Id)>>> _byBlockedModId;
    private readonly Lazy<IReadOnlyList<LeaderEfficacyUse>> _leaderEfficacies;

    public GameReference(string gameDbPath, CodeLibrary? codes = null)
    {
        Path = gameDbPath;
        Codes = codes;

        using var conn = Sql.Open(gameDbPath, readOnly: true);
        Sql.RequireTables(conn, Label, Sql.V1Tables);

        foreach (var table in Sql.V1Tables) _ids[table] = Sql.Ids(conn, table);
        _byBlockedModId = new(IndexByBlockedModId);
        _leaderEfficacies = new(LoadLeaderEfficacies);

        _causalities = Sql.Query(conn,
                "SELECT id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at FROM skill_causalities ORDER BY id",
                r => new SkillCausality(Sql.Long(r, 0), Sql.Long(r, 1), Sql.Long(r, 2), Sql.Long(r, 3), Sql.Long(r, 4),
                                        Sql.Text(r, 5), Sql.Text(r, 6)))
            .ToDictionary(c => c.Id);
    }

    public string Path { get; }
    public CodeLibrary? Codes { get; }

    /// <summary>IDs in one of the V1 tables, or (loaded on first use) one of the V2 character tables of the game DB.</summary>
    public IReadOnlyList<long> IdsIn(string table)
    {
        if (_ids.TryGetValue(table, out var ids)) return ids;
        if (!IdAllocator.Schemes.ContainsKey(table)) throw new ArgumentException($"Not a table with mod IDs: {table}", nameof(table));
        lock (_lock)
        {
            if (_v2Ids.TryGetValue(table, out ids)) return ids;
            using var conn = Sql.Open(Path, readOnly: true);
            return _v2Ids[table] = Sql.IdsIfExists(conn, table);
        }
    }

    /// <summary>The distinct values of a column that holds mod IDs (e.g. battle_params.param_no), loaded on first use.</summary>
    public IReadOnlyList<long> ValuesIn(string table, string column)
    {
        if (column == "id") return IdsIn(table);
        lock (_lock)
        {
            var key = IdAllocator.ColumnLabel(table, column);
            if (_columnValues.TryGetValue(key, out var values)) return values;
            using var conn = Sql.Open(Path, readOnly: true);
            return _columnValues[key] = Sql.ValuesIfExists(conn, table, column);
        }
    }

    // ------------------------------------------------------------------ V2 picker lists

    /// <summary>A searchable list with names (characters, card_unique_infos, link_skills …), loaded on first use.</summary>
    public LookupList Lookup(LookupKind kind)
    {
        lock (_lock)
        {
            if (_lookups.TryGetValue(kind, out var list)) return list;
            var (table, sql) = LookupList.Sources[kind];
            using var conn = Sql.Open(Path, readOnly: true);
            var items = Sql.TableExists(conn, table)
                ? Sql.Query(conn, sql, r => new LookupItem(Sql.Long(r, 0), Sql.Text(r, 1).Trim(), Sql.Text(r, 2).Trim()))
                : [];
            return _lookups[kind] = new LookupList(kind, table, items);
        }
    }

    public LookupList Characters => Lookup(LookupKind.Character);
    public LookupList CardUniqueInfos => Lookup(LookupKind.CardUniqueInfo);
    public LookupList LinkSkills => Lookup(LookupKind.LinkSkill);
    public LookupList CardCategories => Lookup(LookupKind.CardCategory);
    public LookupList UltimateSpecials => Lookup(LookupKind.UltimateSpecial);
    public LookupList SpecialViews => Lookup(LookupKind.SpecialView);
    public LookupList SpecialBonuses => Lookup(LookupKind.SpecialBonus);
    public LookupList PotentialBoards => Lookup(LookupKind.PotentialBoard);
    public LookupList SubTargetSets => Lookup(LookupKind.SubTargetSet);
    public LookupList TransformationTypes => Lookup(LookupKind.TransformationType);
    public LookupList EffectPacks => Lookup(LookupKind.EffectPack);

    // ------------------------------------------------------------------ mod ID clashes

    /// <summary>
    /// The game DB's rows (V1 and V2 tables) that a new mod ID would clash with, e.g. 100391 →
    /// card 1003911. Built once, on first use.
    /// </summary>
    public IReadOnlyList<(string Table, long Id)> RowsClashingWith(long modId) =>
        _byBlockedModId.Value.TryGetValue(modId, out var rows) ? rows : [];

    /// <summary>Every mod ID that some game DB row blocks.</summary>
    public IEnumerable<long> BlockedModIds => _byBlockedModId.Value.Keys;

    private IReadOnlyDictionary<long, IReadOnlyList<(string Table, long Id)>> IndexByBlockedModId()
    {
        var index = new Dictionary<long, List<(string, long)>>();
        foreach (var (table, column, scheme) in IdAllocator.CheckedColumns)
        foreach (var id in ValuesIn(table, column))
        {
            if (IdAllocator.BlockedModId(scheme, id) is not { } modId) continue;
            if (!index.TryGetValue(modId, out var rows)) index[modId] = rows = [];
            rows.Add((IdAllocator.ColumnLabel(table, column), id));
        }
        return index.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(string, long)>)kv.Value);
    }

    // ------------------------------------------------------------------ leader skill efficacy codes

    /// <summary>
    /// Every efficacy_type used in the game DB's leader_skills, with how often and one official example
    /// (the lowest leader_skills ID using it). Loaded on first use. See also PatchDb.LeaderEfficacies.
    /// </summary>
    public IReadOnlyList<LeaderEfficacyUse> LeaderEfficacies => _leaderEfficacies.Value;

    private IReadOnlyList<LeaderEfficacyUse> LoadLeaderEfficacies()
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, "leader_skills")) return [];
        var hasSets = Sql.TableExists(conn, "leader_skill_sets");
        var sql = hasSets
            ? """
              SELECT l.efficacy_type, u.uses, l.id, l.leader_skill_set_id, s.name, s.description, l.efficacy_values
              FROM (SELECT efficacy_type, count(*) AS uses, min(id) AS first_id FROM leader_skills GROUP BY efficacy_type) u
              JOIN leader_skills l ON l.id = u.first_id
              LEFT JOIN leader_skill_sets s ON s.id = l.leader_skill_set_id
              ORDER BY l.efficacy_type
              """
            : """
              SELECT l.efficacy_type, u.uses, l.id, l.leader_skill_set_id, NULL, NULL, l.efficacy_values
              FROM (SELECT efficacy_type, count(*) AS uses, min(id) AS first_id FROM leader_skills GROUP BY efficacy_type) u
              JOIN leader_skills l ON l.id = u.first_id
              ORDER BY l.efficacy_type
              """;
        return Sql.Query(conn, sql, r => new LeaderEfficacyUse(
            Sql.Long(r, 0), (int)Sql.Long(r, 1), 0,
            new LeaderSkillExample(Sql.Long(r, 2), Sql.Long(r, 3), Sql.Text(r, 4).Trim(), Sql.Text(r, 5).Trim(), Sql.Text(r, 6).Trim())));
    }

    public IReadOnlyCollection<SkillCausality> Causalities => _causalities.Values;

    public SkillCausality? GetCausality(long id) => _causalities.GetValueOrDefault(id);

    public bool HasCausality(long id) => _causalities.ContainsKey(id);

    /// <summary>
    /// Built-in conditions matching the text (ID prefix, or words in the plain-words description),
    /// exact ID first.
    /// </summary>
    public IReadOnlyList<SkillCausality> SearchCausalities(string? query, int limit = 200)
    {
        var q = (query ?? "").Trim();
        IEnumerable<SkillCausality> all = _causalities.Values;
        if (q.Length == 0) return all.Take(limit).ToList();

        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all
            .Where(c => words.All(w => Describe(c).Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(c => c.Id.ToString() == q ? 0 : c.Id.ToString().StartsWith(q, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(c => c.Id)
            .Take(limit)
            .ToList();
    }

    public string Describe(SkillCausality c) => DescribeCausality(c, Codes, CategoryName);

    /// <summary>An official category's name (game DB card_categories), or null when the ID isn't one.</summary>
    public string? CategoryName(long id) => CardCategories.Find(id)?.Name;

    /// <summary>
    /// Plain words for a condition, using causality conditions.txt:
    /// "2122 – Checks card slot position (Slot (0, 1, 2) = 0)",
    /// "1180 – Amount of Dragon Balls Required to Activate (Greater Than = 5, Amount of Dragon Balls = 3)".
    /// With <paramref name="categoryName"/> (3.0.2) a category value (see <see cref="CausalityValueKinds"/>) shows its name:
    /// "1206 – 1+ "Fusion" (1) category allies in the deck", "… (Category = 7777 (not an official category))".
    /// </summary>
    public static string DescribeCausality(SkillCausality c, CodeLibrary? codes, Func<long, string?>? categoryName = null)
    {
        long[] values = [c.CauVal1, c.CauVal2, c.CauVal3];
        var type = codes != null && codes.Has(CodeKind.Causality) ? codes.Causalities.Find(c.CausalityType) : null;

        if (type == null)
        {
            return $"{c.Id} – unknown causality type {c.CausalityType} (values {values[0]}, {values[1]}, {values[2]})";
        }

        bool IsCategory(int i) => CausalityValueKinds.KindOf(c.CausalityType, i + 1, values[0], values[1], values[2]) == CausalityValueKind.Category;

        // 34 (category cards present) reads best as a sentence: "3+ "Fusion" (1) category allies attacking this turn".
        if (c.CausalityType == 34 && IsCategory(1) && values[0] is >= 0 and <= 2)
        {
            var who = values[0] switch { 0 => "allies in the deck", 1 => "enemies", _ => "allies attacking this turn" };
            var category = CategoryWords(values[1], categoryName);
            return $"{c.Id} – {values[2]}+ {category} {who}";
        }

        var parts = new List<string>();
        for (var i = 0; i < values.Length; i++)
        {
            var field = i < type.Values.Count ? type.Values[i] : null;
            if (field is { IsUsed: true })
            {
                var option = field.Options.FirstOrDefault(o => o.Value == values[i]);
                if (IsCategory(i))
                    parts.Add($"{(field.Label.Length == 0 ? "Category" : field.Label)} = {CategoryValue(values[i], categoryName)}");
                else
                    parts.Add(option != null && field.Label.Length == 0
                        ? option.Text
                        : $"{field.Label} = {values[i]}{(option != null ? $" ({option.Text})" : "")}");
            }
            else if (values[i] != 0)
            {
                parts.Add($"value {i + 1} = {values[i]}");
            }
        }

        return parts.Count == 0 ? $"{c.Id} – {type.Name}" : $"{c.Id} – {type.Name} ({string.Join(", ", parts)})";
    }

    /// <summary>"1 "Fusion"", "7777 (not an official category)", or just the number without a category list.</summary>
    public static string CategoryValue(long id, Func<long, string?>? categoryName)
    {
        if (categoryName == null) return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return categoryName(id) is { } name ? $"{id} \"{name}\"" : $"{id} ({NotOfficialCategory})";
    }

    /// <summary>""Fusion" (1) category", "category 7777 (not an official category)", "category 7777".</summary>
    public static string CategoryWords(long id, Func<long, string?>? categoryName)
    {
        if (categoryName == null) return $"category {id}";
        return categoryName(id) is { } name ? $"\"{name}\" ({id}) category" : $"category {id} ({NotOfficialCategory})";
    }

    public const string NotOfficialCategory = "not an official category";
}
