using DokkanPulse.Core.Codes;

namespace DokkanPulse.Core.Data;

/// <summary>
/// The game's own data (database_decrypted.db), always opened READ-ONLY.
/// V1 uses its skill_causalities (built-in conditions) and the IDs of the four V1 tables.
/// </summary>
public sealed class GameReference
{
    public const string Label = "game DB";

    private readonly Dictionary<long, SkillCausality> _causalities;
    private readonly Dictionary<string, IReadOnlyList<long>> _ids = [];

    public GameReference(string gameDbPath, CodeLibrary? codes = null)
    {
        Path = gameDbPath;
        Codes = codes;

        using var conn = Sql.Open(gameDbPath, readOnly: true);
        Sql.RequireTables(conn, Label, Sql.V1Tables);

        foreach (var table in Sql.V1Tables) _ids[table] = Sql.Ids(conn, table);

        _causalities = Sql.Query(conn,
                "SELECT id, causality_type, cau_val1, cau_val2, cau_val3, created_at, updated_at FROM skill_causalities ORDER BY id",
                r => new SkillCausality(Sql.Long(r, 0), Sql.Long(r, 1), Sql.Long(r, 2), Sql.Long(r, 3), Sql.Long(r, 4),
                                        Sql.Text(r, 5), Sql.Text(r, 6)))
            .ToDictionary(c => c.Id);
    }

    public string Path { get; }
    public CodeLibrary? Codes { get; }

    /// <summary>IDs in one of the four V1 tables of the game DB.</summary>
    public IReadOnlyList<long> IdsIn(string table) => _ids[table];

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

    public string Describe(SkillCausality c) => DescribeCausality(c, Codes);

    /// <summary>
    /// Plain words for a condition, using causality conditions.txt:
    /// "2122 – Checks card slot position (Slot (0, 1, 2) = 0)",
    /// "1180 – Amount of Dragon Balls Required to Activate (Greater Than = 5, Amount of Dragon Balls = 3)".
    /// </summary>
    public static string DescribeCausality(SkillCausality c, CodeLibrary? codes)
    {
        long[] values = [c.CauVal1, c.CauVal2, c.CauVal3];
        var type = codes != null && codes.Has(CodeKind.Causality) ? codes.Causalities.Find(c.CausalityType) : null;

        if (type == null)
        {
            return $"{c.Id} – unknown causality type {c.CausalityType} (values {values[0]}, {values[1]}, {values[2]})";
        }

        var parts = new List<string>();
        for (var i = 0; i < values.Length; i++)
        {
            var field = i < type.Values.Count ? type.Values[i] : null;
            if (field is { IsUsed: true })
            {
                var option = field.Options.FirstOrDefault(o => o.Value == values[i]);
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
}
