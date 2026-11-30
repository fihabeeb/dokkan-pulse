using System.Text.RegularExpressions;

namespace DokkanPulse.Core.Codes;

/// <summary>One battle_params index, e.g. 0 = Maximum Turns.</summary>
public sealed record BattleParam(int Index, string Description);

/// <summary>A table of params, linked to one eff_value of the efficacy type when known.</summary>
public sealed record BattleParamGroup(int? EffValue, IReadOnlyList<BattleParam> Params);

/// <summary>battle_params info for one efficacy type (103 Transformation, 79 Giant Form).</summary>
public sealed record BattleParamSection(
    long EfficacyType,
    string Name,
    IReadOnlyDictionary<int, string> EffValueNotes,
    IReadOnlyList<BattleParamGroup> Groups);

/// <summary>
/// Reads battle params.txt. Read-only (not used by V1 screens). Layout:
///   Efficacy Type 103 - Transformation
///   Eff Value 3: Links to battle_params.param_no
///   Idx\tDescription         ← table for the eff value that links to battle_params
///   0\tMaximum Turns
///   Eff Value 2\t            ← or a table explicitly for eff value 2
///   0\tMinimum Turns
/// </summary>
public static partial class BattleParamsParser
{
    public static IReadOnlyList<BattleParamSection> Load(string path)
    {
        if (!File.Exists(path)) throw new CodeFileException(path, "File not found.");

        var sections = new List<BattleParamSection>();
        long? efficacy = null;
        string name = "";
        Dictionary<int, string> notes = [];
        List<BattleParamGroup> groups = [];
        int? groupEff = null;
        List<BattleParam>? current = null;

        void CloseGroup()
        {
            if (current != null) groups.Add(new BattleParamGroup(groupEff, current));
            current = null;
        }

        void CloseSection()
        {
            CloseGroup();
            if (efficacy is long id) sections.Add(new BattleParamSection(id, name, notes, groups));
            notes = [];
            groups = [];
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.TrimEnd();
            Match m;

            if ((m = SectionLine().Match(line)).Success)
            {
                CloseSection();
                efficacy = long.Parse(m.Groups[1].Value);
                name = m.Groups[2].Value.Trim();
            }
            else if (efficacy == null)
            {
                // preamble
            }
            else if ((m = EffNoteLine().Match(line)).Success)
            {
                notes[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value.Trim();
            }
            else if ((m = EffTableHeader().Match(line)).Success)
            {
                CloseGroup();
                groupEff = int.Parse(m.Groups[1].Value);
                current = [];
            }
            else if (line.StartsWith("Idx\t", StringComparison.OrdinalIgnoreCase))
            {
                CloseGroup();
                // The table belongs to the eff value whose note mentions battle_params.
                var linked = notes.Where(n => n.Value.Contains("battle_params", StringComparison.OrdinalIgnoreCase))
                                  .Select(n => (int?)n.Key).ToList();
                groupEff = linked.Count == 1 ? linked[0] : null;
                current = [];
            }
            else if ((m = ParamLine().Match(line)).Success && current != null)
            {
                current.Add(new BattleParam(int.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim()));
            }
        }

        CloseSection();
        return sections;
    }

    [GeneratedRegex(@"^Efficacy Type (\d+)\s*-\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SectionLine();

    [GeneratedRegex(@"^Eff Value (\d)\s*:\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex EffNoteLine();

    [GeneratedRegex(@"^Eff Value (\d)\s*\t?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EffTableHeader();

    [GeneratedRegex(@"^(\d+)\t(.*)$")]
    private static partial Regex ParamLine();
}
