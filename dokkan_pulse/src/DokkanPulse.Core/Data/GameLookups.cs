using System.Globalization;

namespace DokkanPulse.Core.Data;

/// <summary>The game DB's reference tables offered as searchable pickers (V2).</summary>
public enum LookupKind
{
    Character,
    CardUniqueInfo,
    LinkSkill,
    CardCategory,
    UltimateSpecial,
    SpecialView,
    SpecialBonus,
    PotentialBoard,
    /// <summary>sub_target_type_sets, described from their sub_target_types rows (category names where type 1).</summary>
    SubTargetSet,
    /// <summary>transformation_type_names: the label of a transformation (battle_params idx 7), by battle_param_value (V3.3).</summary>
    TransformationType,
    /// <summary>effect_packs: begin / end movies of a transformation (battle_params idx 1 / 2), name with pack / scene (V3.3).</summary>
    EffectPack,
}

/// <summary>One picker entry: "594 – Goku (Ultra Instinct)", with optional extra text (e.g. a description).</summary>
public sealed record LookupItem(long Id, string Name, string Detail = "") : IPickItem
{
    public string Display => Label;
    public string Summary => string.Join(' ', Detail.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    private static readonly char[] LineBreaks = ['\r', '\n'];
    public bool IsObsolete => false;
    public bool IsSynthetic => false;

    public string Label => Name.Length == 0
        ? Id.ToString(CultureInfo.InvariantCulture)
        : $"{Id.ToString(CultureInfo.InvariantCulture)} – {Name}";

    public override string ToString() => Label;
}

/// <summary>A searchable list of <see cref="LookupItem"/>s, sorted by ID.</summary>
public sealed class LookupList : IPickList
{
    IPickItem? IPickList.FindItem(long id) => Find(id);
    IReadOnlyList<IPickItem> IPickList.SearchItems(string? query) => Search(query, limit: 1000);
    string IPickList.MissingText => "(not in the game DB)";

    /// <summary>Game DB lists don't change while the app runs.</summary>
    event EventHandler? IPickList.Changed { add { } remove { } }

    private readonly Dictionary<long, LookupItem> _byId;

    public LookupList(LookupKind kind, string table, IEnumerable<LookupItem> items)
    {
        Kind = kind;
        Table = table;
        Items = items.OrderBy(i => i.Id).ToList();
        _byId = Items.ToDictionary(i => i.Id);
    }

    public LookupKind Kind { get; }

    /// <summary>The game DB table it comes from, e.g. "card_unique_infos".</summary>
    public string Table { get; }

    public IReadOnlyList<LookupItem> Items { get; }

    public LookupItem? Find(long id) => _byId.GetValueOrDefault(id);

    /// <summary>The name for an ID, or "" when it isn't in the list.</summary>
    public string NameOf(long id) => Find(id)?.Name ?? "";

    /// <summary>
    /// Every word must appear in the ID, name or detail. Best first: exact ID, ID prefix,
    /// name starting with the text, name containing it, then the rest.
    /// </summary>
    public IReadOnlyList<LookupItem> Search(string? query, int limit = 200)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return Items.Take(limit).ToList();

        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Items
            .Where(i => words.All(w => Text(i).Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => Rank(i, q))
            .ThenBy(i => i.Id)
            .Take(limit)
            .ToList();

        static string Text(LookupItem i) => $"{i.Id.ToString(CultureInfo.InvariantCulture)}\n{i.Name}\n{i.Detail}";
    }

    private static int Rank(LookupItem i, string q)
    {
        var id = i.Id.ToString(CultureInfo.InvariantCulture);
        if (id == q) return 0;
        if (id.StartsWith(q, StringComparison.Ordinal)) return 1;
        if (i.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 2;
        if (i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return 3;
        return 4;
    }

    /// <summary>How each list is read from the game DB: table, and the SQL giving (id, name, detail).</summary>
    internal static readonly IReadOnlyDictionary<LookupKind, (string Table, string Sql)> Sources =
        new Dictionary<LookupKind, (string, string)>
        {
            [LookupKind.Character] = ("characters", "SELECT id, name, '' FROM characters"),
            [LookupKind.CardUniqueInfo] = ("card_unique_infos", "SELECT id, name, '' FROM card_unique_infos"),
            [LookupKind.LinkSkill] = ("link_skills", "SELECT id, name, description FROM link_skills"),
            [LookupKind.CardCategory] = ("card_categories", "SELECT id, name, '' FROM card_categories"),
            // The active skill's attack: name with its multiplier, e.g. "For Goku (Youth) (×650)".
            [LookupKind.UltimateSpecial] = ("ultimate_specials", "SELECT id, name || ' (×' || increase_rate || ')', description FROM ultimate_specials"),
            // SA animations have no name: show the script name and the card whose cut-in they use.
            [LookupKind.SpecialView] = ("special_views",
                "SELECT id, script_name, CASE WHEN cut_in_card_id IS NULL THEN '' ELSE 'cut-in card ' || cut_in_card_id END FROM special_views"),
            [LookupKind.SpecialBonus] = ("special_bonuses", "SELECT id, name, description FROM special_bonuses"),
            [LookupKind.PotentialBoard] = ("potential_boards", "SELECT id, comment, '' FROM potential_boards"),
            // A set's rows: target_value_type 1 = a category (shown by name), others "type X = value Y".
            [LookupKind.SubTargetSet] = ("sub_target_types", """
                SELECT t.sub_target_type_set_id,
                       group_concat(CASE WHEN t.target_value_type = 1 AND c.name IS NOT NULL THEN '"' || c.name || '" category'
                                         WHEN t.target_value_type = 1 THEN 'category ' || t.target_value
                                         ELSE 'type ' || t.target_value_type || ' = ' || t.target_value END, ', '),
                       ''
                FROM (SELECT * FROM sub_target_types ORDER BY sub_target_type_set_id, id) t
                LEFT JOIN card_categories c ON c.id = t.target_value
                GROUP BY t.sub_target_type_set_id
                """),
            [LookupKind.TransformationType] = ("transformation_type_names", "SELECT battle_param_value, name, '' FROM transformation_type_names"),
            [LookupKind.EffectPack] = ("effect_packs", "SELECT id, name, pack_name || ' / ' || scene_name FROM effect_packs"),
        };
}

/// <summary>An official leader skill row, shown as an example of an efficacy code.</summary>
public sealed record LeaderSkillExample(long LeaderSkillId, long SetId, string SetName, string Description, string EfficacyValues);

/// <summary>
/// A leader skill efficacy code in use: how often it appears in leader_skills of the game DB and of
/// the patches DB, with one official example (null when only the patches DB uses it).
/// </summary>
public sealed record LeaderEfficacyUse(long EfficacyType, int GameUses, int MyUses, LeaderSkillExample? Example)
{
    public int TotalUses => GameUses + MyUses;
}
