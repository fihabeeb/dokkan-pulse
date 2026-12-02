using System.Text.Json;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Core.Templates;

/// <summary>A condition saved in a template by its definition, because its ID belonged to one mod.</summary>
public sealed record TemplateCondition(long CausalityType, long CauVal1 = 0, long CauVal2 = 0, long CauVal3 = 0)
{
    public CausalityInput ToInput() => new(CausalityType, CauVal1, CauVal2, CauVal3);
    public static TemplateCondition From(CausalityInput c) => new(c.CausalityType, c.CauVal1, c.CauVal2, c.CauVal3);
    public static TemplateCondition From(SkillCausality c) => new(c.CausalityType, c.CauVal1, c.CauVal2, c.CauVal3);
}

/// <summary>
/// A saved passive setup (e.g. "Guard – whole battle"), kept in app_data\templates.json, never in
/// the patches DB. Holds every passive_skills field except id, name, timestamps and exec_game_type
/// (always 0). Built-in (game DB) conditions are kept as IDs; a mod's own and new conditions are kept
/// as definitions (new1, new2 … in <see cref="Conditions"/>), so loading into any mod makes them that
/// mod's new conditions.
/// </summary>
public sealed class PassiveTemplate
{
    public string Name { get; set; } = "";

    /// <summary>When it was saved ("yyyy-MM-dd HH:mm:ss"); for the list only.</summary>
    public string Saved { get; set; } = "";

    public long ExecTimingType { get; set; }
    public long EfficacyType { get; set; }
    public long TargetType { get; set; }
    public long SubTargetTypeSetId { get; set; }
    /// <summary>0 means none: kept as null (2.0.1).</summary>
    public long? PassiveSkillEffectId { get; set => field = value is 0 ? null : value; }
    public long CalcOption { get; set; }
    public long Turn { get; set; }
    public bool IsOnce { get; set; }
    public long Probability { get; set; } = 100;
    public long EffValue1 { get; set; }
    public long EffValue2 { get; set; }
    public long EffValue3 { get; set; }
    public string EfficacyValues { get; set; } = "{}";

    /// <summary>Source text, e.g. "2122|(new1&amp;new2)"; "" = no conditions.</summary>
    public string Conditions { get; set; } = "";

    /// <summary>Definitions of new1, new2 … in <see cref="Conditions"/>.</summary>
    public List<TemplateCondition> NewConditions { get; set; } = [];

    /// <summary>
    /// Makes a template from the passive form's values. <paramref name="input"/>'s conditions reference
    /// existing conditions by ID and the form's new ones as -1, -2 … (entries of <paramref name="newConditions"/>).
    /// IDs of <paramref name="modId"/>'s own conditions are looked up with <paramref name="findCondition"/>
    /// and saved as definitions too. Other IDs (built-in) stay as IDs.
    /// </summary>
    public static PassiveTemplate FromForm(string name, PassiveInput input, IReadOnlyList<CausalityInput> newConditions,
        long modId, Func<long, SkillCausality?> findCondition, string saved = "")
    {
        var definitions = new List<TemplateCondition>();
        var placeholder = new Dictionary<long, long>();     // form ID (own ID or -n) → template -k

        long Map(long id)
        {
            if (placeholder.TryGetValue(id, out var known)) return known;
            TemplateCondition definition;
            if (id < 0)
            {
                var index = (int)-id - 1;
                if (index >= newConditions.Count)
                    throw new TemplateException($"{ConditionExpression.NewToken(id)} isn't defined.");
                definition = TemplateCondition.From(newConditions[index]);
            }
            else if (IdAllocator.BelongsTo(id, modId))
            {
                definition = findCondition(id) is { } found
                    ? TemplateCondition.From(found)
                    : throw new TemplateException($"Condition {id} (this mod's) isn't in the patches DB, so it can't be saved in a template.");
            }
            else
            {
                return id;                                  // built-in: kept as an ID
            }
            definitions.Add(definition);
            return placeholder[id] = -definitions.Count;
        }

        var conditions = input.Conditions?.MapIds(Map);
        return new PassiveTemplate
        {
            Name = name.Trim(),
            Saved = saved,
            ExecTimingType = input.ExecTimingType,
            EfficacyType = input.EfficacyType,
            TargetType = input.TargetType,
            SubTargetTypeSetId = input.SubTargetTypeSetId,
            PassiveSkillEffectId = input.PassiveSkillEffectId,
            CalcOption = input.CalcOption,
            Turn = input.Turn,
            IsOnce = input.IsOnce,
            Probability = input.Probability,
            EffValue1 = input.EffValue1,
            EffValue2 = input.EffValue2,
            EffValue3 = input.EffValue3,
            EfficacyValues = string.IsNullOrWhiteSpace(input.EfficacyValues) ? "{}" : input.EfficacyValues.Trim(),
            Conditions = conditions == null ? "" : ConditionExpression.ToSource(conditions),
            NewConditions = definitions,
        };
    }

    /// <summary>
    /// The template's conditions for the form of <paramref name="modId"/>: source text with new1, new2 …
    /// and their definitions. A definition that matches one of the mod's existing conditions exactly
    /// reuses that condition's ID instead of making a duplicate.
    /// </summary>
    public (string Text, IReadOnlyList<CausalityInput> NewConditions) ConditionsFor(IReadOnlyList<SkillCausality> modConditions)
    {
        var node = ConditionExpression.ParseEditable(Conditions);
        if (node == null) return ("", []);

        var created = new List<CausalityInput>();
        var placeholder = new Dictionary<long, long>();
        long Map(long id)
        {
            if (id > 0) return id;
            if (placeholder.TryGetValue(id, out var known)) return known;
            var index = (int)-id - 1;
            if (index >= NewConditions.Count)
                throw new TemplateException($"{ConditionExpression.NewToken(id)} has no definition in the template.");
            var c = NewConditions[index];
            var existing = modConditions.FirstOrDefault(m =>
                m.CausalityType == c.CausalityType && m.CauVal1 == c.CauVal1 && m.CauVal2 == c.CauVal2 && m.CauVal3 == c.CauVal3);
            if (existing != null) return placeholder[id] = existing.Id;
            created.Add(c.ToInput());
            return placeholder[id] = -created.Count;
        }

        return (ConditionExpression.ToSource(node.MapIds(Map)), created);
    }

    /// <summary>How many different conditions the template uses (0 when none or unreadable).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int ConditionCount
    {
        get
        {
            try { return ConditionExpression.ParseEditable(Conditions)?.Ids().Distinct().Count() ?? 0; }
            catch (ConditionFormatException) { return 0; }
        }
    }
}

public sealed class TemplateException(string message) : Exception(message);

/// <summary>
/// app_data\templates.json (or the sandbox folder's). Names are unique, ignoring case.
/// A file that can't be read is never overwritten: the error says so, and it can be fixed or restored.
/// </summary>
public sealed class TemplateStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public string FilePath { get; } = filePath;

    public IReadOnlyList<PassiveTemplate> Load()
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<PassiveTemplate>>(File.ReadAllText(FilePath), JsonOptions) ?? [];
            foreach (var t in list) t.NewConditions ??= [];
            return list.Where(t => !string.IsNullOrWhiteSpace(t.Name)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (JsonException ex)
        {
            throw new TemplateException($"templates.json can't be read ({ex.Message}). Fix or restore it before saving templates.");
        }
    }

    public PassiveTemplate? Find(string name) =>
        Load().FirstOrDefault(t => SameName(t.Name, name));

    /// <summary>Templates whose name contains every word of <paramref name="query"/> (any case); all when blank.</summary>
    public IReadOnlyList<PassiveTemplate> Search(string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Load().Where(t => words.All(w => t.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
    }

    /// <summary>Adds the template, or replaces the one with the same name.</summary>
    public void Save(PassiveTemplate template)
    {
        var name = CheckName(template.Name);
        template.Name = name;
        var list = Load().Where(t => !SameName(t.Name, name)).ToList();
        list.Add(template);
        Write(list);
    }

    public void Rename(string oldName, string newName)
    {
        var name = CheckName(newName);
        var list = Load().ToList();
        var template = list.FirstOrDefault(t => SameName(t.Name, oldName))
                       ?? throw new TemplateException($"There's no template called \"{oldName}\".");
        if (!SameName(oldName, name) && list.Any(t => SameName(t.Name, name)))
            throw new TemplateException($"There's already a template called \"{name}\".");
        template.Name = name;
        Write(list);
    }

    public void Delete(string name)
    {
        var list = Load().ToList();
        if (list.RemoveAll(t => SameName(t.Name, name)) == 0)
            throw new TemplateException($"There's no template called \"{name}\".");
        Write(list);
    }

    public static bool SameName(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private static string CheckName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) throw new TemplateException("Give the template a name.");
        return trimmed;
    }

    private void Write(List<PassiveTemplate> list)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(
            list.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase), JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }
}
