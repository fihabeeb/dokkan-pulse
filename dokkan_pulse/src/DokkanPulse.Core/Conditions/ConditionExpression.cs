using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DokkanPulse.Core.Conditions;

public enum ConditionOp
{
    And, // &
    Or,  // |
}

/// <summary>A condition tree: a single skill_causalities ID, or an AND/OR group.</summary>
public abstract record ConditionNode
{
    /// <summary>Every skill_causalities ID in the tree, in order (may repeat).</summary>
    public abstract IEnumerable<long> Ids();

    /// <summary>A copy of the tree with every ID passed through <paramref name="map"/>.</summary>
    public ConditionNode MapIds(Func<long, long> map) => this switch
    {
        ConditionRef r => new ConditionRef(map(r.Id)),
        ConditionGroup g => new ConditionGroup(g.Op, g.Items.Select(i => i.MapIds(map)).ToList()),
        _ => throw new InvalidOperationException(),
    };

    public static ConditionNode Ref(long id) => new ConditionRef(id);
    public static ConditionNode And(params ConditionNode[] items) => new ConditionGroup(ConditionOp.And, items);
    public static ConditionNode Or(params ConditionNode[] items) => new ConditionGroup(ConditionOp.Or, items);
}

public sealed record ConditionRef(long Id) : ConditionNode
{
    public override IEnumerable<long> Ids() { yield return Id; }
}

public sealed record ConditionGroup : ConditionNode
{
    public ConditionGroup(ConditionOp op, IReadOnlyList<ConditionNode> items)
    {
        if (items.Count < 2) throw new ArgumentException("An AND/OR group needs at least two conditions.");
        Op = op;
        Items = items.ToArray();
    }

    public ConditionOp Op { get; }
    public IReadOnlyList<ConditionNode> Items { get; }

    public override IEnumerable<long> Ids() => Items.SelectMany(i => i.Ids());

    public bool Equals(ConditionGroup? other) =>
        other is not null && Op == other.Op && Items.SequenceEqual(other.Items);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Op);
        foreach (var i in Items) h.Add(i);
        return h.ToHashCode();
    }
}

/// <summary>Why a causality_conditions value couldn't be read.</summary>
public enum ConditionProblem
{
    /// <summary>Empty string instead of NULL.</summary>
    EmptyString,
    /// <summary>Not valid JSON, e.g. {"source":"1193745",compiled":1193745}.</summary>
    InvalidJson,
    /// <summary>Valid JSON, but not {"source": "...", "compiled": ...}.</summary>
    WrongShape,
    /// <summary>source can't be read, e.g. "12&|3" or mixing & and | without brackets.</summary>
    BadSource,
    /// <summary>compiled can't be read, e.g. ["^", 1, 2].</summary>
    BadCompiled,
    /// <summary>source and compiled describe different conditions.</summary>
    SourceCompiledMismatch,
}

public sealed class ConditionFormatException(ConditionProblem problem, string message) : FormatException(message)
{
    public ConditionProblem Problem { get; } = problem;
}

/// <summary>
/// Converts between a condition tree, its <c>source</c> text ("2129|(1742&amp;1743)") and its
/// <c>compiled</c> JSON (["|", 2129, ["&amp;", 1742, 1743]]), and reads/writes the whole
/// passive_skills.causality_conditions value. A single condition compiles to a plain number;
/// chains are n-ary (a|b|c → ["|", a, b, c]); no condition = NULL.
/// </summary>
public static class ConditionExpression
{
    // ---------------- whole column value ----------------

    /// <summary>
    /// The causality_conditions value for a tree, in the spaced style used by most existing rows:
    /// {"source": "2129|(1742&amp;1743)", "compiled": ["|", 2129, ["&amp;", 1742, 1743]]}. Null → NULL.
    /// </summary>
    public static string? ToColumnValue(ConditionNode? node) =>
        node == null ? null : $"{{\"source\": \"{ToSource(node)}\", \"compiled\": {ToCompiled(node)}}}";

    /// <summary>
    /// Reads a causality_conditions value. NULL → null. Accepts either spacing style and spaces
    /// inside source. Throws <see cref="ConditionFormatException"/> (with the problem) if it's broken,
    /// including when source and compiled disagree.
    /// </summary>
    public static ConditionNode? FromColumnValue(string? value)
    {
        if (value == null) return null;
        if (value.Length == 0 || value.Trim().Length == 0)
            throw new ConditionFormatException(ConditionProblem.EmptyString, "Empty string instead of NULL.");

        JsonDocument doc;
        try { doc = JsonDocument.Parse(value); }
        catch (JsonException ex)
        {
            throw new ConditionFormatException(ConditionProblem.InvalidJson, $"Not valid JSON: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("compiled", out var compiled))
            {
                throw new ConditionFormatException(ConditionProblem.WrongShape,
                    "Expected {\"source\": \"...\", \"compiled\": ...}.");
            }

            var fromSource = ParseSource(source.GetString()!);
            var fromCompiled = ParseCompiled(compiled);
            if (!fromSource.Equals(fromCompiled))
            {
                throw new ConditionFormatException(ConditionProblem.SourceCompiledMismatch,
                    $"source \"{source.GetString()}\" and compiled {compiled.GetRawText()} don't match.");
            }
            return fromSource;
        }
    }

    /// <summary>Like <see cref="FromColumnValue"/> but returns the problem instead of throwing.</summary>
    public static bool TryFromColumnValue(string? value, out ConditionNode? node, out ConditionFormatException? error)
    {
        try
        {
            node = FromColumnValue(value);
            error = null;
            return true;
        }
        catch (ConditionFormatException ex)
        {
            node = null;
            error = ex;
            return false;
        }
    }

    // ---------------- source ----------------

    /// <summary>Readable form: "2129|(1742&amp;1743)". Nested groups are bracketed; no spaces.</summary>
    public static string ToSource(ConditionNode node)
    {
        var sb = new StringBuilder();
        WriteSource(sb, node, topLevel: true);
        return sb.ToString();
    }

    private static void WriteSource(StringBuilder sb, ConditionNode node, bool topLevel)
    {
        switch (node)
        {
            case ConditionRef r:
                sb.Append(r.Id < 0 ? NewToken(r.Id) : r.Id.ToString(CultureInfo.InvariantCulture));
                break;
            case ConditionGroup g:
                if (!topLevel) sb.Append('(');
                for (var i = 0; i < g.Items.Count; i++)
                {
                    if (i > 0) sb.Append(Symbol(g.Op));
                    WriteSource(sb, g.Items[i], topLevel: false);
                }
                if (!topLevel) sb.Append(')');
                break;
        }
    }

    /// <summary>
    /// Parses source text. Spaces are ignored. & and | can't be mixed at the same level without
    /// brackets ("1|2&amp;3" is rejected; write "1|(2&amp;3)"), so the meaning is never a guess.
    /// </summary>
    public static ConditionNode ParseSource(string source) => ParseSource(source, allowNew: false);

    /// <summary>
    /// Like <see cref="ParseSource(string)"/>; with <paramref name="allowNew"/> the text may also name
    /// conditions that will be created on save as new1, new2 … (read as -1, -2 …).
    /// </summary>
    public static ConditionNode ParseSource(string source, bool allowNew)
    {
        var p = new SourceParser(source, allowNew);
        var node = p.ParseExpression();
        p.SkipSpaces();
        if (!p.AtEnd) throw p.Error($"Unexpected '{p.Current}'");
        return node;
    }

    /// <summary>Placeholder text for a condition created on save: -1 → "new1".</summary>
    public static string NewToken(long placeholder) => "new" + (-placeholder).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// What a person may type or paste for a passive's conditions: a source expression
    /// ("2122|(1742&amp;1743)", new1 … allowed), a compiled list (["|", 2122, …]) or the whole
    /// column value ({"source": …, "compiled": …}). Blank = no conditions (null).
    /// </summary>
    public static ConditionNode? ParseEditable(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        if (t[0] == '{') return FromColumnValue(t);
        if (t[0] == '[') return ParseCompiled(t);
        return ParseSource(t, allowNew: true);
    }

    private sealed class SourceParser(string text, bool allowNew = false)
    {
        private int _pos;

        public bool AtEnd => _pos >= text.Length;
        public char Current => text[_pos];

        public void SkipSpaces()
        {
            while (!AtEnd && char.IsWhiteSpace(Current)) _pos++;
        }

        public ConditionFormatException Error(string what) =>
            new(ConditionProblem.BadSource, $"{what} at position {_pos + 1} in \"{text}\".");

        public ConditionNode ParseExpression()
        {
            var items = new List<ConditionNode> { ParseTerm() };
            ConditionOp? op = null;

            while (true)
            {
                SkipSpaces();
                if (AtEnd || Current == ')') break;

                var thisOp = Current switch
                {
                    '&' => ConditionOp.And,
                    '|' => ConditionOp.Or,
                    _ => throw Error($"Expected & or | but found '{Current}'"),
                };
                if (op != null && op != thisOp)
                    throw Error("Mixed & and | need brackets, e.g. 1|(2&3)");
                op = thisOp;
                _pos++;
                items.Add(ParseTerm());
            }

            return items.Count == 1 ? items[0] : new ConditionGroup(op!.Value, items);
        }

        private ConditionNode ParseTerm()
        {
            SkipSpaces();
            if (AtEnd) throw Error("Expected a condition ID or '('");

            if (Current == '(')
            {
                _pos++;
                var inner = ParseExpression();
                SkipSpaces();
                if (AtEnd || Current != ')') throw Error("Missing ')'");
                _pos++;
                return inner;
            }

            if (allowNew && string.Compare(text, _pos, "new", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
            {
                var at = _pos;
                _pos += 3;
                var digits = _pos;
                while (!AtEnd && char.IsAsciiDigit(Current)) _pos++;
                if (digits == _pos || !int.TryParse(text.AsSpan(digits, _pos - digits), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                {
                    _pos = at;
                    throw Error("Expected new1, new2 … for a new condition");
                }
                return new ConditionRef(-n);
            }

            var start = _pos;
            while (!AtEnd && char.IsAsciiDigit(Current)) _pos++;
            if (start == _pos) throw Error($"Expected a condition ID but found '{Current}'");
            if (!long.TryParse(text.AsSpan(start, _pos - start), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                throw Error("Invalid condition ID");
            return new ConditionRef(id);
        }
    }

    // ---------------- compiled ----------------

    /// <summary>Compiled JSON: 2122, or ["|", 2129, ["&amp;", 1742, 1743]] (spaced style).</summary>
    public static string ToCompiled(ConditionNode node) => node switch
    {
        ConditionRef r => r.Id.ToString(CultureInfo.InvariantCulture),
        ConditionGroup g => $"[\"{Symbol(g.Op)}\", {string.Join(", ", g.Items.Select(ToCompiled))}]",
        _ => throw new ArgumentOutOfRangeException(nameof(node)),
    };

    public static ConditionNode ParseCompiled(string compiledJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(compiledJson);
            return ParseCompiled(doc.RootElement);
        }
        catch (JsonException ex)
        {
            throw new ConditionFormatException(ConditionProblem.BadCompiled, $"compiled isn't valid JSON: {ex.Message}");
        }
    }

    public static ConditionNode ParseCompiled(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Number when e.TryGetInt64(out var id) && id > 0:
                return new ConditionRef(id);

            case JsonValueKind.Array:
                var arr = e.EnumerateArray().ToList();
                if (arr.Count < 3 || arr[0].ValueKind != JsonValueKind.String)
                    throw BadCompiled(e, "a group must be [\"&\" or \"|\", at least two conditions]");
                var op = arr[0].GetString() switch
                {
                    "&" => ConditionOp.And,
                    "|" => ConditionOp.Or,
                    var other => throw BadCompiled(e, $"unknown operator \"{other}\""),
                };
                return new ConditionGroup(op, arr.Skip(1).Select(ParseCompiled).ToList());

            default:
                throw BadCompiled(e, "expected a positive whole number or a group");
        }
    }

    private static ConditionFormatException BadCompiled(JsonElement e, string why) =>
        new(ConditionProblem.BadCompiled, $"compiled {e.GetRawText()}: {why}.");

    private static char Symbol(ConditionOp op) => op == ConditionOp.And ? '&' : '|';
}
