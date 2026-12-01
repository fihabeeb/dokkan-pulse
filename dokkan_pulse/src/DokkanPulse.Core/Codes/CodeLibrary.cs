namespace DokkanPulse.Core.Codes;

/// <summary>
/// All code lists from the codes folder. A missing or broken file doesn't stop the
/// others loading: its list is left out and the reason is added to <see cref="Problems"/>.
/// </summary>
public sealed class CodeLibrary
{
    public static readonly IReadOnlyDictionary<CodeKind, string> FileNames = new Dictionary<CodeKind, string>
    {
        [CodeKind.ExecTiming] = "exec timing types.txt",
        [CodeKind.Efficacy] = "efficacy type.txt",
        [CodeKind.Target] = "target types.txt",
        [CodeKind.CalcOption] = "calc options.txt",
        [CodeKind.Causality] = "causality conditions.txt",
        [CodeKind.Element] = "elements.txt",
    };

    public const string BattleParamsFileName = "battle params.txt";

    private readonly Dictionary<CodeKind, CodeList> _lists = [];
    private readonly List<string> _problems = [];

    private CodeLibrary(string folder)
    {
        Folder = folder;
    }

    public string Folder { get; }

    /// <summary>Files that couldn't be loaded, with the reason. Empty when all is well.</summary>
    public IReadOnlyList<string> Problems => _problems;

    public IReadOnlyList<BattleParamSection> BattleParams { get; private set; } = [];

    public static CodeLibrary Load(string codesFolder)
    {
        var lib = new CodeLibrary(codesFolder);

        foreach (var (kind, fileName) in FileNames)
        {
            try
            {
                lib._lists[kind] = new CodeList(kind, Path.Combine(codesFolder, fileName));
            }
            catch (Exception ex) when (ex is CodeFileException or IOException or UnauthorizedAccessException)
            {
                lib._problems.Add(ex.Message);
            }
        }

        try
        {
            lib.BattleParams = BattleParamsParser.Load(Path.Combine(codesFolder, BattleParamsFileName));
        }
        catch (Exception ex) when (ex is CodeFileException or IOException or UnauthorizedAccessException)
        {
            lib._problems.Add(ex.Message);
        }

        return lib;
    }

    public bool Has(CodeKind kind) => _lists.ContainsKey(kind);

    public CodeList this[CodeKind kind] =>
        _lists.TryGetValue(kind, out var list)
            ? list
            : throw new InvalidOperationException($"\"{FileNames[kind]}\" couldn't be loaded.");

    public CodeList ExecTimings => this[CodeKind.ExecTiming];
    public CodeList Efficacies => this[CodeKind.Efficacy];
    public CodeList Targets => this[CodeKind.Target];
    public CodeList CalcOptions => this[CodeKind.CalcOption];
    public CodeList Causalities => this[CodeKind.Causality];
    public CodeList Elements => this[CodeKind.Element];

    public BattleParamSection? BattleParamsFor(long efficacyType) =>
        BattleParams.FirstOrDefault(s => s.EfficacyType == efficacyType);
}
