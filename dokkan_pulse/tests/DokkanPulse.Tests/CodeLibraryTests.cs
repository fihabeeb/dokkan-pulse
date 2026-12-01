using System.Text;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.Tests;

/// <summary>Reads the real codes folder (read-only).</summary>
public class CodeLibraryReadTests
{
    private static readonly CodeLibrary Lib = CodeLibrary.Load(TestFiles.RealCodesFolder);

    [Fact]
    public void All_six_files_parse_without_problems()
    {
        Assert.Empty(Lib.Problems);
        foreach (var kind in Enum.GetValues<CodeKind>()) Assert.True(Lib.Has(kind), kind.ToString());
        Assert.NotEmpty(Lib.BattleParams);
    }

    [Fact]
    public void Dropdown_summary_is_one_line_from_description_or_notes()
    {
        // efficacy: Description
        Assert.Equal(Lib.Efficacies.Find(120)!.Description.Trim(), Lib.Efficacies.Find(120)!.Summary);
        // exec timing keeps its description in Notes
        var timing = Lib.ExecTimings.Find(1)!;
        Assert.Equal("", timing.Description);
        Assert.Equal(timing.Notes.Replace("\r", "").Replace("\n", " ").Trim().Length > 0, timing.Summary.Length > 0);
        Assert.All(Lib.Efficacies.Entries.Concat(Lib.ExecTimings.Entries).Concat(Lib.Targets.Entries).Concat(Lib.CalcOptions.Entries),
            e => Assert.DoesNotContain('\n', e.Summary));

        var made = new CodeEntry { Kind = CodeKind.Target, Id = 9, Name = "x", Description = "", Notes = "line one\r\n  line two " };
        Assert.Equal("line one line two", made.Summary);
        Assert.Equal("", new CodeEntry { Kind = CodeKind.Target, Id = 9, Name = "x" }.Summary);
    }

    [Fact]
    public void List_sizes_match_the_files()
    {
        Assert.Equal(13, Lib.ExecTimings.Entries.Count);
        Assert.Equal(11, Lib.Targets.Entries.Count);       // 10 in the file + 0 – None
        Assert.Equal(5, Lib.CalcOptions.Entries.Count);
        Assert.Equal(90, Lib.Efficacies.Entries.Count);
        Assert.Equal(69, Lib.Causalities.Entries.Count);   // 0–67 + 9001
    }

    [Fact]
    public void Exec_timing_ids_match_concept()
    {
        Assert.Equal([1L, 3, 4, 5, 6, 7, 9, 11, 12, 14, 15, 17, 18], Lib.ExecTimings.Entries.Select(e => e.Id));
        Assert.Equal("At the start of turn", Lib.ExecTimings.Find(1)!.Name);
        Assert.Equal("No multiplicative stats (unlike types 4 and 5)", Lib.ExecTimings.Find(3)!.Notes);
    }

    [Fact]
    public void Efficacy_78_is_guard()
    {
        var guard = Lib.Efficacies.Find(78)!;
        Assert.Equal("Guard Against All Attacks", guard.Name);
        Assert.Equal("78 – Guard Against All Attacks", guard.Display);
        Assert.StartsWith("Leave all 3 eff values at 0", guard.Notes);
        Assert.All(guard.Values, v => Assert.False(v.IsUsed));
    }

    [Fact]
    public void Efficacy_90_has_two_value_labels()
    {
        var crit = Lib.Efficacies.Find(90)!;
        Assert.Equal("Critical Hit", crit.Name);
        Assert.Equal(["eff_value1", "eff_value2", "eff_value3", "efficacy_values"], crit.Values.Select(v => v.Column));
        Assert.Equal(2, crit.Values.Count(v => v.IsUsed));
        Assert.Equal("Percentage chance of critical hit", crit.Value("eff_value1")!.Label);
        Assert.Equal("% of ignored DEF", crit.Value("eff_value2")!.Label);
        Assert.Equal("not used", crit.Value("eff_value3")!.Label);
        Assert.Equal("not used", crit.Value("efficacy_values")!.Label);
        Assert.Equal("eff_value2 only works for enemies", crit.Notes);
    }

    [Fact]
    public void Calc_option_4_is_equal()
    {
        var eq = Lib.CalcOptions.Find(4)!;
        Assert.Equal("Equal", eq.Name);
        Assert.Equal("Sets the value to the number (for example, Ki = 5)", eq.Description);
        Assert.Equal([0L, 1, 2, 3, 4], Lib.CalcOptions.Entries.Select(e => e.Id));
    }

    [Fact]
    public void Target_0_none_is_added_and_marked_synthetic()
    {
        var none = Lib.Targets.Find(0)!;
        Assert.Equal("None", none.Name);
        Assert.True(none.IsSynthetic);
        Assert.Equal(0, Lib.Targets.Entries[0].Id);
        Assert.False(Lib.Targets.Find(1)!.IsSynthetic);
    }

    [Fact]
    public void Obsolete_codes_are_flagged()
    {
        Assert.True(Lib.ExecTimings.Find(17)!.IsObsolete);   // "Does not exist anymore"
        Assert.True(Lib.Targets.Find(5)!.IsObsolete);        // "Completely unused"
        Assert.False(Lib.ExecTimings.Find(1)!.IsObsolete);
        Assert.False(Lib.Targets.Find(2)!.IsObsolete);
        Assert.Equal(2, Lib.ExecTimings.Entries.Concat(Lib.Targets.Entries).Concat(Lib.CalcOptions.Entries)
                           .Concat(Lib.Efficacies.Entries).Count(e => e.IsObsolete));
    }

    [Fact]
    public void Inline_type_options_are_parsed()
    {
        var v1 = Lib.Efficacies.Find(16)!.Value("eff_value1")!;
        Assert.Equal("Type", v1.Label);
        Assert.Equal(["0 = AGL", "1 = TEQ", "2 = INT", "3 = STR", "4 = PHY"], v1.Options.Select(o => o.Display));
    }

    [Fact]
    public void Option_text_may_contain_commas()
    {
        var v1 = Lib.Efficacies.Find(68)!.Value("eff_value1")!;
        Assert.Equal("Ki Sphere Types", v1.Label);
        Assert.Equal("AGL, TEQ or INT", v1.Options.Single(o => o.Value == 7).Text);
        Assert.Equal("Carrots", v1.Options.Last().Text);
        Assert.Equal(4096, v1.Options.Last().Value);
    }

    [Fact]
    public void Bitset_options_keep_large_values()
    {
        var v1 = Lib.Efficacies.Find(82)!.Value("eff_value1")!;
        Assert.Equal("Type/class", v1.Label);
        Assert.Equal(2097152, v1.Options.Single(o => o.Text == "E. PHY").Value);
    }

    [Fact]
    public void Plain_labels_have_no_options()
    {
        var v2 = Lib.Efficacies.Find(103)!.Value("eff_value2")!;
        Assert.Equal("Turn from which the transformation can be made (T1 = 0)", v2.Label);
        Assert.Empty(v2.Options);
        Assert.Empty(Lib.Efficacies.Find(13)!.Value("eff_value1")!.Options);
    }

    [Fact]
    public void Efficacy_values_json_hint_is_kept()
    {
        var revival = Lib.Efficacies.Find(109)!;
        Assert.True(revival.Value("efficacy_values")!.IsUsed);
        Assert.Equal("{\"priority\": 1}", revival.Value("efficacy_values")!.Text);
    }

    [Fact]
    public void Causality_types_relabel_values()
    {
        var hp = Lib.Causalities.Find(1)!;
        Assert.Equal("1 – HP is above %", hp.Display);
        Assert.Equal("isOverHpRate", hp.Identifier);
        Assert.Equal(["cau_val1", "cau_val2", "cau_val3"], hp.Values.Select(v => v.Column));
        Assert.Equal("HP Percent", hp.Value("cau_val1")!.Label);
        Assert.False(hp.Value("cau_val2")!.IsUsed);
        Assert.False(hp.Value("cau_val3")!.IsUsed);

        Assert.All(Lib.Causalities.Find(14)!.Values, v => Assert.False(v.IsUsed)); // "Leave all 0"
        Assert.All(Lib.Causalities.Find(47)!.Values, v => Assert.False(v.IsUsed)); // "-"
        Assert.True(Lib.Causalities.Contains(9001));
    }

    [Fact]
    public void Causality_option_styles_are_parsed()
    {
        var db = Lib.Causalities.Find(64)!.Value("cau_val1")!;
        Assert.Equal(6, db.Options.Count);
        Assert.Equal("Greater Than", db.Options.Single(o => o.Value == 5).Text);

        var team = Lib.Causalities.Find(41)!.Value("cau_val1")!;   // "(0 = Team, 1 = Enemy, 2 = Attacking Turn)"
        Assert.Equal(["Team", "Enemy", "Attacking Turn"], team.Options.Select(o => o.Text));

        var cat = Lib.Causalities.Find(34)!.Value("cau_val1")!;    // "0 for deck; 1 for enemy; 2 for …"
        Assert.Equal(["deck", "enemy", "Attacking in the turn"], cat.Options.Select(o => o.Text));
    }

    [Fact]
    public void Unicode_text_is_read_correctly()
    {
        Assert.Contains("…", Lib.Causalities.Find(45)!.Value("cau_val1")!.Text);
        Assert.Contains("’", Lib.Causalities.Find(55)!.Name);
    }

    [Fact]
    public void Search_finds_guard_and_ranks_exact_id_first()
    {
        var guard = Lib.Efficacies.Search("guard");
        Assert.Contains(guard, e => e.Id == 78);
        Assert.All(guard, e => Assert.Contains("guard", (e.Name + e.Description + e.Notes + string.Join("", e.Values.Select(v => v.Text))), StringComparison.OrdinalIgnoreCase));

        Assert.Equal(78, Lib.Efficacies.Search("78")[0].Id);
        Assert.Equal(78, Lib.Efficacies.Search("guard against")[0].Id);
        Assert.Equal(90, Lib.Efficacies.Search("critical")[0].Id);
        Assert.Equal(1, Lib.Causalities.Search("isOverHpRate")[0].Id);
        Assert.Equal(Lib.Efficacies.Entries.Count, Lib.Efficacies.Search("  ").Count);
        Assert.Empty(Lib.Efficacies.Search("zzzz-nothing"));
    }

    [Fact]
    public void Codes_used_in_the_patches_db_are_all_in_the_lists()
    {
        // Values found in mine 2.sqlite (Concept.md → Database Findings).
        foreach (var id in new long[] { 0, 1, 3, 4, 5, 6, 7, 9, 11, 12, 15 })
            if (id != 0) Assert.True(Lib.ExecTimings.Contains(id), $"exec {id}");
        foreach (var id in new long[] { 0, 1, 2, 3, 4, 12, 13 }) Assert.True(Lib.Targets.Contains(id), $"target {id}");
        foreach (var id in new long[] { 0, 1, 2, 3 }) Assert.True(Lib.CalcOptions.Contains(id), $"calc {id}");
    }

    [Fact]
    public void Battle_params_sections_parse()
    {
        var transform = Lib.BattleParamsFor(103)!;
        Assert.Equal("Transformation", transform.Name);
        Assert.Equal("Transform Card Id", transform.EffValueNotes[1]);
        var table = Assert.Single(transform.Groups);
        Assert.Equal(3, table.EffValue);
        Assert.Equal(12, table.Params.Count);
        Assert.Equal(new BattleParam(0, "Maximum Turns"), table.Params[0]);
        Assert.Equal("transformation_views.id", table.Params[11].Description);

        var giant = Lib.BattleParamsFor(79)!;
        Assert.Equal("Metamorphic Transformation", giant.Name);
        Assert.Equal([2, 3], giant.Groups.Select(g => g.EffValue ?? -1));
        Assert.Equal(7, giant.Groups[0].Params.Count);
        Assert.Equal(13, giant.Groups[1].Params.Count);
        Assert.Equal("metamorphic_views.id", giant.Groups[1].Params[12].Description);
    }
}

/// <summary>Edits — always on a temp copy of the codes folder.</summary>
public class CodeLibraryWriteTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly string _codes;

    public CodeLibraryWriteTests() => _codes = TestFiles.CopyOfCodesFolder(_tmp);

    public void Dispose() => _tmp.Dispose();

    private string FileOf(CodeKind kind) => Path.Combine(_codes, CodeLibrary.FileNames[kind]);

    [Theory]
    [InlineData(CodeKind.Efficacy, 78)]
    [InlineData(CodeKind.Causality, 45)]
    [InlineData(CodeKind.ExecTiming, 18)]   // last line, no final newline
    [InlineData(CodeKind.CalcOption, 4)]
    [InlineData(CodeKind.Target, 1)]
    public void Saving_an_unchanged_code_leaves_the_file_byte_identical(CodeKind kind, long id)
    {
        var before = File.ReadAllBytes(FileOf(kind));
        var list = CodeLibrary.Load(_codes)[kind];

        list.Save(list.Find(id)!);

        Assert.Equal(before, File.ReadAllBytes(FileOf(kind)));
    }

    [Fact]
    public void Editing_a_name_changes_only_that_line()
    {
        var path = FileOf(CodeKind.Efficacy);
        var before = File.ReadAllText(path).Split("\r\n");
        var list = CodeLibrary.Load(_codes).Efficacies;

        list.Save(list.Find(78)! with { Name = "Guard (all attacks)" });

        var after = File.ReadAllText(path).Split("\r\n");
        Assert.Equal(before.Length, after.Length);
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        var line = Assert.Single(changed);
        Assert.Equal(before[line].Replace("78\tGuard Against All Attacks\t", "78\tGuard (all attacks)\t"), after[line]);
        Assert.Equal(8, after[line].Split('\t').Length);

        Assert.Equal("Guard (all attacks)", list.Find(78)!.Name);
        Assert.Equal("Guard (all attacks)", CodeLibrary.Load(_codes).Efficacies.Find(78)!.Name);
    }

    [Fact]
    public void Editing_value_labels_and_notes_round_trips()
    {
        var list = CodeLibrary.Load(_codes).Efficacies;
        var e = list.Find(124)!;
        var values = e.Values.Select(v => v.Column == "eff_value1" ? v with { Text = "Crit step %" } : v).ToList();

        list.Save(e with { Values = values, Notes = "Found by testing\twith a tab\r\nand a new line" });

        var reloaded = CodeLibrary.Load(_codes).Efficacies.Find(124)!;
        Assert.Equal("Crit step %", reloaded.Value("eff_value1")!.Label);
        Assert.Equal("Unknown", reloaded.Value("eff_value2")!.Label);
        Assert.Equal("Found by testing with a tab and a new line", reloaded.Notes);
    }

    [Fact]
    public void Adding_a_code_appends_it_and_keeps_no_final_newline()
    {
        var path = FileOf(CodeKind.ExecTiming);
        Assert.False(File.ReadAllText(path).EndsWith('\n'));
        var list = CodeLibrary.Load(_codes).ExecTimings;

        list.Save(new CodeEntry { Kind = CodeKind.ExecTiming, Id = 19, Name = "Newly found timing", Notes = "test" });

        var text = File.ReadAllText(path);
        Assert.EndsWith("18\tJust after activating a Domain\t\r\n19\tNewly found timing\ttest", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));  // still CRLF only
        Assert.Equal(14, CodeLibrary.Load(_codes).ExecTimings.Entries.Count);
    }

    [Fact]
    public void Adding_to_a_file_with_a_final_newline_inserts_after_last_row()
    {
        var path = FileOf(CodeKind.Causality);
        var list = CodeLibrary.Load(_codes).Causalities;

        list.Save(new CodeEntry
        {
            Kind = CodeKind.Causality, Id = 68, Identifier = "isSomethingNew", Name = "Something new",
            Values = [new("cau_val1", "Amount"), new("cau_val2", "0"), new("cau_val3", "0")],
        });

        var reloaded = CodeLibrary.Load(_codes).Causalities;
        Assert.Equal(70, reloaded.Entries.Count);
        Assert.Equal("Amount", reloaded.Find(68)!.Value("cau_val1")!.Label);
        Assert.Contains("isCriticalHit", File.ReadAllText(path));
        Assert.Contains("…", File.ReadAllText(path, Encoding.UTF8));
    }

    [Fact]
    public void Deleting_a_code_removes_its_line()
    {
        var list = CodeLibrary.Load(_codes).ExecTimings;

        Assert.True(list.Delete(18));
        Assert.False(list.Delete(999));

        Assert.False(CodeLibrary.Load(_codes).ExecTimings.Contains(18));
        Assert.EndsWith("17\tJust after a revive\tDoes not exist anymore", File.ReadAllText(FileOf(CodeKind.ExecTiming)));
    }

    [Fact]
    public void Saving_target_none_writes_it_into_the_file()
    {
        var list = CodeLibrary.Load(_codes).Targets;
        list.Save(CodeList.TargetNone with { Notes = "Used by Reduce Ki Cost" });

        var none = CodeLibrary.Load(_codes).Targets.Find(0)!;
        Assert.False(none.IsSynthetic);
        Assert.Equal("Used by Reduce Ki Cost", none.Notes);
        Assert.Equal(11, CodeLibrary.Load(_codes).Targets.Entries.Count);
    }

    [Fact]
    public void Changes_made_outside_the_app_are_kept_when_saving()
    {
        var list = CodeLibrary.Load(_codes).CalcOptions;            // loaded before the outside edit
        var path = FileOf(CodeKind.CalcOption);
        File.WriteAllText(path, File.ReadAllText(path).Replace("Add Fixed Number", "Add Fixed Number (edited outside)"));

        list.Save(list.Find(4)! with { Name = "Equal (set)" });

        var reloaded = CodeLibrary.Load(_codes).CalcOptions;
        Assert.Equal("Add Fixed Number (edited outside)", reloaded.Find(0)!.Name);
        Assert.Equal("Equal (set)", reloaded.Find(4)!.Name);
    }

    [Fact]
    public void Invalid_edits_are_rejected()
    {
        var list = CodeLibrary.Load(_codes).CalcOptions;
        Assert.Throws<ArgumentException>(() => list.Save(list.Find(1)! with { Name = " " }));
        Assert.Throws<ArgumentException>(() => list.Save(list.Find(1)! with { Id = -1 }));
        Assert.Throws<ArgumentException>(() => list.Save(list.Find(1)! with { Kind = CodeKind.Target }));
    }

    [Fact]
    public void Missing_or_broken_files_are_reported_not_fatal()
    {
        File.Delete(FileOf(CodeKind.Target));
        File.WriteAllText(FileOf(CodeKind.CalcOption), "no header here\r\n1\tx\ty");
        File.AppendAllText(FileOf(CodeKind.ExecTiming), "\r\n1\tDuplicate\t");

        var lib = CodeLibrary.Load(_codes);

        Assert.Equal(3, lib.Problems.Count);
        Assert.Contains(lib.Problems, p => p.StartsWith("target types.txt") && p.Contains("not found"));
        Assert.Contains(lib.Problems, p => p.StartsWith("calc options.txt") && p.Contains("header"));
        Assert.Contains(lib.Problems, p => p.StartsWith("exec timing types.txt") && p.Contains("more than once"));
        Assert.True(lib.Has(CodeKind.Efficacy));
        Assert.False(lib.Has(CodeKind.Target));
        Assert.Throws<InvalidOperationException>(() => lib.Targets);
    }
}
