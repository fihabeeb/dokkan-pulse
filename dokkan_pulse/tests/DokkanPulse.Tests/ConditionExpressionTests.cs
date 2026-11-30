using System.Text.Json;
using System.Text.RegularExpressions;
using DokkanPulse.Core.Conditions;
using Xunit.Abstractions;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

public class ConditionExpressionTests
{
    // The four forms listed in Concept.md → Conditions builder.
    public static TheoryData<string, string, ConditionNode> ConceptExamples => new()
    {
        { "154976", "154976", Ref(154976) },
        { "1317|2035", "[\"|\", 1317, 2035]", Or(Ref(1317), Ref(2035)) },
        { "1595&141", "[\"&\", 1595, 141]", And(Ref(1595), Ref(141)) },
        { "2129|(1742&1743)", "[\"|\", 2129, [\"&\", 1742, 1743]]", Or(Ref(2129), And(Ref(1742), Ref(1743))) },
        { "392|(391&396)|(390&397)|(389&398)",
          "[\"|\", 392, [\"&\", 391, 396], [\"&\", 390, 397], [\"&\", 389, 398]]",
          Or(Ref(392), And(Ref(391), Ref(396)), And(Ref(390), Ref(397)), And(Ref(389), Ref(398))) },
    };

    [Theory]
    [MemberData(nameof(ConceptExamples))]
    public void Source_and_compiled_convert_both_ways(string source, string compiled, ConditionNode tree)
    {
        Assert.Equal(tree, ConditionExpression.ParseSource(source));
        Assert.Equal(tree, ConditionExpression.ParseCompiled(compiled));
        Assert.Equal(source, ConditionExpression.ToSource(tree));
        Assert.Equal(compiled, ConditionExpression.ToCompiled(tree));

        var column = ConditionExpression.ToColumnValue(tree);
        Assert.Equal($"{{\"source\": \"{source}\", \"compiled\": {compiled}}}", column);
        Assert.Equal(tree, ConditionExpression.FromColumnValue(column));
    }

    [Fact]
    public void Single_condition_compiles_to_a_plain_number()
    {
        Assert.Equal("{\"source\": \"2122\", \"compiled\": 2122}", ConditionExpression.ToColumnValue(Ref(2122)));
    }

    [Fact]
    public void No_condition_is_null()
    {
        Assert.Null(ConditionExpression.ToColumnValue(null));
        Assert.Null(ConditionExpression.FromColumnValue(null));
    }

    [Fact]
    public void Both_existing_spacing_styles_and_spaces_in_source_are_read()
    {
        var tree = And(Ref(3464), Ref(1448));
        Assert.Equal(tree, ConditionExpression.FromColumnValue("{\"source\":\"3464&1448\",\"compiled\":[\"&\",3464,1448]}"));
        Assert.Equal(tree, ConditionExpression.FromColumnValue("{\"source\": \"3464 & 1448\", \"compiled\": [\"&\", 3464, 1448]}"));
        Assert.Equal(tree, ConditionExpression.ParseSource("  ( 3464 &1448 ) "));
    }

    [Fact]
    public void Redundant_brackets_collapse()
    {
        Assert.Equal(Ref(5), ConditionExpression.ParseSource("((5))"));
        Assert.Equal(Or(Ref(1), Ref(2)), ConditionExpression.ParseSource("(1|2)"));
    }

    [Fact]
    public void Ids_lists_every_condition_in_order()
    {
        Assert.Equal([2129L, 1742, 1743], ConditionExpression.ParseSource("2129|(1742&1743)").Ids());
    }

    [Theory]
    [InlineData("1|2&3", "Mixed & and | need brackets")]
    [InlineData("", "Expected a condition ID")]
    [InlineData("12&", "Expected a condition ID")]
    [InlineData("&12", "Expected a condition ID")]
    [InlineData("(1|2", "Missing ')'")]
    [InlineData("1|2)", "Unexpected ')'")]
    [InlineData("1 2", "Expected & or |")]
    [InlineData("1^2", "Expected & or |")]
    [InlineData("0", "Invalid condition ID")]
    [InlineData("-5", "Expected a condition ID")]
    public void Bad_source_is_rejected_with_a_reason(string source, string reason)
    {
        var ex = Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseSource(source));
        Assert.Equal(ConditionProblem.BadSource, ex.Problem);
        Assert.Contains(reason, ex.Message);
    }

    [Theory]
    [InlineData("[\"^\", 1, 2]")]
    [InlineData("[\"|\", 1]")]
    [InlineData("[1, 2]")]
    [InlineData("\"2122\"")]
    [InlineData("0")]
    [InlineData("1.5")]
    [InlineData("[\"|\", 1, [\"&\", 2]]")]
    public void Bad_compiled_is_rejected(string compiled)
    {
        var ex = Assert.Throws<ConditionFormatException>(() => ConditionExpression.ParseCompiled(compiled));
        Assert.Equal(ConditionProblem.BadCompiled, ex.Problem);
    }

    [Theory]
    [InlineData("", ConditionProblem.EmptyString)]
    [InlineData("   ", ConditionProblem.EmptyString)]
    [InlineData("{\"source\":\"1193745\",compiled\":1193745}", ConditionProblem.InvalidJson)]
    [InlineData("{}", ConditionProblem.WrongShape)]
    [InlineData("{\"source\": 5, \"compiled\": 5}", ConditionProblem.WrongShape)]
    [InlineData("[1]", ConditionProblem.WrongShape)]
    [InlineData("{\"source\": \"1679955\", \"compiled\": 167995}", ConditionProblem.SourceCompiledMismatch)]
    [InlineData("{\"source\": \"1|2\", \"compiled\": [\"&\", 1, 2]}", ConditionProblem.SourceCompiledMismatch)]
    public void Broken_column_values_report_the_problem(string value, ConditionProblem problem)
    {
        Assert.False(ConditionExpression.TryFromColumnValue(value, out var node, out var error));
        Assert.Null(node);
        Assert.Equal(problem, error!.Problem);
    }
}

/// <summary>
/// Round-trips EVERY causality_conditions value in (a copy of) mine 2.sqlite.
/// The broken values listed in Concept.md's To Do list are expected failures: each one
/// is its own test that checks it fails for the expected reason, so they show up in the
/// results instead of being skipped. Any other failure, or a known one starting to pass
/// (fixed in the DB), fails the run so this list stays accurate.
/// </summary>
public class ConditionRoundTripTests(PatchDbCopyFixture db, ITestOutputHelper output)
    : IClassFixture<PatchDbCopyFixture>
{
    /// <summary>Concept.md → To Do.</summary>
    public static readonly IReadOnlyDictionary<long, ConditionProblem> KnownBroken = new Dictionary<long, ConditionProblem>
    {
        [193745] = ConditionProblem.InvalidJson,               // compiled missing its opening quote
        [32167995] = ConditionProblem.SourceCompiledMismatch,  // source 1679955 vs compiled 167995
        [6167793] = ConditionProblem.EmptyString,
        [7467793] = ConditionProblem.EmptyString,
        [8137934] = ConditionProblem.EmptyString,
        [9137934] = ConditionProblem.EmptyString,
        [9467793] = ConditionProblem.EmptyString,
        [22167793] = ConditionProblem.EmptyString,
        [26167793] = ConditionProblem.EmptyString,
        [27138648] = ConditionProblem.EmptyString,
    };

    public static TheoryData<long, ConditionProblem> KnownBrokenCases()
    {
        var data = new TheoryData<long, ConditionProblem>();
        foreach (var (id, problem) in KnownBroken) data.Add(id, problem);
        return data;
    }

    [Theory]
    [MemberData(nameof(KnownBrokenCases))]
    public void Known_broken_value_fails_as_expected(long passiveId, ConditionProblem expected)
    {
        var row = db.PassiveConditions.Single(p => p.Id == passiveId);

        var ok = ConditionExpression.TryFromColumnValue(row.Value, out _, out var error);

        Assert.False(ok, $"Passive {passiveId} now reads fine – remove it from KnownBroken.");
        Assert.Equal(expected, error!.Problem);
        output.WriteLine($"EXPECTED FAILURE  passive {passiveId}: {error.Problem} – {error.Message}");
        output.WriteLine($"  value: {(row.Value == null ? "NULL" : JsonSerializer.Serialize(row.Value))}");
    }

    [Fact]
    public void Every_causality_conditions_value_round_trips_except_the_known_broken_ones()
    {
        var values = db.PassiveConditions.Where(p => p.Value != null).ToList();
        var failures = new Dictionary<long, ConditionFormatException>();
        var exactlyReproduced = 0;

        foreach (var (id, value) in values)
        {
            if (!ConditionExpression.TryFromColumnValue(value, out var node, out var error))
            {
                failures[id] = error!;
                continue;
            }

            using var doc = JsonDocument.Parse(value!);
            var source = doc.RootElement.GetProperty("source").GetString()!;
            var compiled = doc.RootElement.GetProperty("compiled");

            // source ↔ tree ↔ compiled, both directions
            Assert.Equal(Regex.Replace(source, @"\s", ""), ConditionExpression.ToSource(node!));
            Assert.Equal(node, ConditionExpression.ParseCompiled(compiled));
            Assert.Equal(node, ConditionExpression.ParseCompiled(ConditionExpression.ToCompiled(node!)));
            Assert.Equal(StripSpaces(compiled.GetRawText()), StripSpaces(ConditionExpression.ToCompiled(node!)));

            // what the app would write reads back to the same tree
            var written = ConditionExpression.ToColumnValue(node);
            Assert.Equal(node, ConditionExpression.FromColumnValue(written));
            if (written == value) exactlyReproduced++;
        }

        output.WriteLine($"{values.Count} non-NULL values: {values.Count - failures.Count} round-trip, " +
                         $"{failures.Count} expected failures, {exactlyReproduced} reproduced byte-for-byte by the writer.");
        foreach (var (id, e) in failures.OrderBy(f => f.Key))
            output.WriteLine($"  EXPECTED FAILURE  passive {id}: {e.Problem} – {e.Message}");

        var unexpected = failures.Where(f => !KnownBroken.TryGetValue(f.Key, out var p) || p != f.Value.Problem)
                                 .Select(f => $"{f.Key}: {f.Value.Problem} – {f.Value.Message}").ToList();
        Assert.True(unexpected.Count == 0, "Unexpected failures:\n" + string.Join("\n", unexpected));

        var nowFixed = KnownBroken.Keys.Except(failures.Keys).ToList();
        Assert.True(nowFixed.Count == 0, "Listed as broken but read fine now: " + string.Join(", ", nowFixed));

        Assert.True(values.Count - failures.Count > 1000, "Expected over 1,000 good values in the DB.");
    }

    [Fact]
    public void All_referenced_condition_ids_are_collected()
    {
        var ids = new HashSet<long>();
        foreach (var (_, value) in db.PassiveConditions)
            if (ConditionExpression.TryFromColumnValue(value, out var node, out _) && node != null)
                ids.UnionWith(node.Ids());

        output.WriteLine($"{ids.Count} distinct condition IDs referenced; " +
                         $"{ids.Count(db.CausalityIds.Contains)} defined in this DB's skill_causalities.");
        Assert.Contains(2122L, ids);
        Assert.Contains(154976L, ids);
        Assert.InRange(ids.Count, 150, 200); // Concept.md: ~175
    }

    private static string StripSpaces(string s) => Regex.Replace(s, @"\s", "");
}
