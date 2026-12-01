namespace DokkanPulse.Core.Codes;

/// <summary>
/// One code list (e.g. efficacy types), backed by its codes\*.txt file.
/// Edits are written straight back to that file.
/// </summary>
public sealed class CodeList : IPickList
{
    IPickItem? IPickList.FindItem(long id) => Find(id);
    IReadOnlyList<IPickItem> IPickList.SearchItems(string? query) => Search(query);
    string IPickList.MissingText => "(not in the codes file)";

    /// <summary>passive_skills columns described by an efficacy type's value fields.</summary>
    public static readonly string[] EfficacyColumns = ["eff_value1", "eff_value2", "eff_value3", "efficacy_values"];

    /// <summary>skill_causalities columns described by a causality type's value fields.</summary>
    public static readonly string[] CausalityColumns = ["cau_val1", "cau_val2", "cau_val3"];

    /// <summary>target_type 0 isn't in the file but efficacy 63 (Reduce Ki Cost) needs it.</summary>
    public static readonly CodeEntry TargetNone = new()
    {
        Kind = CodeKind.Target,
        Id = 0,
        Name = "None",
        Notes = "Not in target types.txt – added by the app. Required by efficacy 63 (Reduce Ki Cost).",
        IsSynthetic = true,
    };

    private List<CodeEntry> _entries = [];

    internal CodeList(CodeKind kind, string path)
    {
        Kind = kind;
        FilePath = path;
        Reload();
    }

    public CodeKind Kind { get; }
    public string FilePath { get; }

    /// <summary>Header row of the file, e.g. ["Efficacy ID", "Name", …].</summary>
    public IReadOnlyList<string> Header { get; private set; } = [];

    /// <summary>All codes, sorted by ID.</summary>
    public IReadOnlyList<CodeEntry> Entries => _entries;

    public CodeEntry? Find(long id) => _entries.FirstOrDefault(e => e.Id == id);

    public bool Contains(long id) => Find(id) != null;

    /// <summary>Re-reads the file from disk.</summary>
    public void Reload()
    {
        var file = TabFile.Load(FilePath);
        var minColumns = MinColumns(Kind);
        if (file.Header.Length < minColumns)
            throw new CodeFileException(FilePath, $"Header has {file.Header.Length} columns, expected at least {minColumns}.");

        Header = file.Header;
        var entries = new List<CodeEntry>();
        var seen = new HashSet<long>();
        foreach (var (_, id, fields) in file.Rows())
        {
            if (!seen.Add(id))
                throw new CodeFileException(FilePath, $"Code {id} appears more than once.");
            entries.Add(FromFields(Kind, id, Pad(fields, file.Header.Length)));
        }

        if (Kind == CodeKind.Target && !seen.Contains(TargetNone.Id))
            entries.Add(TargetNone);

        _entries = entries.OrderBy(e => e.Id).ToList();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after the list is (re)read, e.g. after a code was saved, so dropdowns can refresh.</summary>
    public event EventHandler? Changed;

    /// <summary>The ID after the highest code in the file (0 when empty), as a suggestion for a new code.</summary>
    public long NextFreeId() => _entries.Where(e => !e.IsSynthetic).Select(e => e.Id + 1).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The field a kind keeps its free text in, where "Obsolete" marks a code as obsolete:
    /// notes (exec timing, target, efficacy), description (calc options) or the name (causality).
    /// </summary>
    public static string ObsoleteField(CodeKind kind) => kind switch
    {
        CodeKind.CalcOption => nameof(CodeEntry.Description),
        CodeKind.Causality => nameof(CodeEntry.Name),
        _ => nameof(CodeEntry.Notes),
    };

    /// <summary>
    /// Searches codes for a dropdown. Every word must match the ID, name, description,
    /// notes, identifier or a value label. Best matches first: exact ID, ID prefix,
    /// name starting with the text, name containing it, then anything else.
    /// </summary>
    public IReadOnlyList<CodeEntry> Search(string? query)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return _entries;

        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _entries
            .Where(e => words.All(w => SearchText(e).Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(e => Rank(e, q))
            .ThenBy(e => e.Id)
            .ToList();
    }

    /// <summary>
    /// Adds the code or replaces the one with the same ID, and writes the file.
    /// The file is re-read first, so changes made outside the app aren't lost;
    /// only this code's line is rewritten. Tabs and line breaks in text become spaces.
    /// </summary>
    public void Save(CodeEntry entry)
    {
        if (entry.Kind != Kind) throw new ArgumentException($"Entry is a {entry.Kind} code, not {Kind}.");
        if (entry.Id < 0) throw new ArgumentException("Code ID can't be negative.");
        if (string.IsNullOrWhiteSpace(entry.Name)) throw new ArgumentException("Code name can't be empty.");

        var file = TabFile.Load(FilePath);
        var line = file.FindRow(entry.Id);
        if (line is int index)
        {
            var existing = Pad(file.Rows().First(r => r.LineIndex == index).Fields, file.Header.Length);
            file.ReplaceRow(index, ToFields(entry, existing));
        }
        else
        {
            file.AppendRow(ToFields(entry, new string[file.Header.Length]));
        }

        file.Save();
        Reload();
    }

    /// <summary>Removes a code from the file. Returns false if it isn't in the file.</summary>
    public bool Delete(long id)
    {
        var file = TabFile.Load(FilePath);
        if (file.FindRow(id) is not int index) return false;
        file.RemoveRow(index);
        file.Save();
        Reload();
        return true;
    }

    // ---- column layout per file ----------------------------------------------------
    // exec timing / target / element: ID, Type (name), Type Description (notes)
    // calc options:         ID, Type (name), Type Description (description)
    // efficacy:             ID, Name, Description, ef_value1, ef_value2, ef_value3, efficacy_values, Notes
    // causality:            ID, Causality (identifier), Causality Description (name), Value 1, Value 2, Value 3

    private static int MinColumns(CodeKind kind) => kind switch
    {
        CodeKind.Efficacy => 8,
        CodeKind.Causality => 6,
        _ => 3,
    };

    private static CodeEntry FromFields(CodeKind kind, long id, string[] f) => kind switch
    {
        CodeKind.ExecTiming or CodeKind.Target or CodeKind.Element => new CodeEntry
        {
            Kind = kind, Id = id, Name = f[1].Trim(), Notes = f[2].Trim(),
        },
        CodeKind.CalcOption => new CodeEntry
        {
            Kind = kind, Id = id, Name = f[1].Trim(), Description = f[2].Trim(),
        },
        CodeKind.Efficacy => new CodeEntry
        {
            Kind = kind, Id = id, Name = f[1].Trim(), Description = f[2].Trim(),
            Values = EfficacyColumns.Select((c, i) => new ValueField(c, f[3 + i].Trim())).ToList(),
            Notes = f[7].Trim(),
        },
        CodeKind.Causality => new CodeEntry
        {
            Kind = kind, Id = id, Identifier = f[1].Trim(), Name = f[2].Trim(),
            Values = CausalityColumns.Select((c, i) => new ValueField(c, f[3 + i].Trim())).ToList(),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string[] ToFields(CodeEntry e, string[] existing)
    {
        // Start from the existing line so any extra columns beyond the known ones are kept.
        var f = existing.Select(x => x ?? "").ToArray();
        f[0] = e.Id.ToString();
        switch (e.Kind)
        {
            case CodeKind.ExecTiming or CodeKind.Target or CodeKind.Element:
                f[1] = Clean(e.Name); f[2] = Clean(e.Notes);
                break;
            case CodeKind.CalcOption:
                f[1] = Clean(e.Name); f[2] = Clean(e.Description);
                break;
            case CodeKind.Efficacy:
                f[1] = Clean(e.Name); f[2] = Clean(e.Description);
                for (var i = 0; i < EfficacyColumns.Length; i++) f[3 + i] = Clean(e.Value(EfficacyColumns[i])?.Text);
                f[7] = Clean(e.Notes);
                break;
            case CodeKind.Causality:
                f[1] = Clean(e.Identifier); f[2] = Clean(e.Name);
                for (var i = 0; i < CausalityColumns.Length; i++) f[3 + i] = Clean(e.Value(CausalityColumns[i])?.Text);
                break;
        }
        return f;
    }

    private static string Clean(string? s) =>
        (s ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Trim();

    private static string[] Pad(string[] fields, int count) =>
        fields.Length >= count ? fields : [.. fields, .. Enumerable.Repeat("", count - fields.Length)];

    private static string SearchText(CodeEntry e) =>
        string.Join('\n', [e.Id.ToString(), e.Name, e.Description, e.Notes, e.Identifier, .. e.Values.Select(v => v.Text)]);

    private static int Rank(CodeEntry e, string q)
    {
        var id = e.Id.ToString();
        if (id == q) return 0;
        if (id.StartsWith(q, StringComparison.Ordinal)) return 1;
        if (e.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 2;
        if (e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return 3;
        if (e.Identifier.Contains(q, StringComparison.OrdinalIgnoreCase)) return 4;
        if (e.Description.Contains(q, StringComparison.OrdinalIgnoreCase)) return 5;
        return 6;
    }
}
