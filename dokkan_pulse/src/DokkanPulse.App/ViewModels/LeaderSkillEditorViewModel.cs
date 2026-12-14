using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>A picker entry made by the app (e.g. "0 – no sub-target", a leader efficacy code).</summary>
public sealed record PickItem(long Id, string Name, string Summary = "", bool IsSynthetic = false) : IPickItem
{
    public string Display => $"{Id.ToString(CultureInfo.InvariantCulture)} – {Name}";
    public bool IsObsolete => false;
    public override string ToString() => Display;
}

/// <summary>A fixed list of <see cref="PickItem"/>s for a CodePicker.</summary>
public sealed class PickItemList(IEnumerable<PickItem> items, string missingText) : IPickList
{
    private readonly List<PickItem> _items = [.. items.OrderBy(i => i.Id)];

    public IReadOnlyList<PickItem> Items => _items;
    public PickItem? Find(long id) => _items.FirstOrDefault(i => i.Id == id);
    public IPickItem? FindItem(long id) => Find(id);
    public string MissingText { get; } = missingText;
    public event EventHandler? Changed { add { } remove { } }

    public IReadOnlyList<IPickItem> SearchItems(string? query)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return _items;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _items.Where(i => words.All(w => $"{i.Id}\n{i.Name}\n{i.Summary}".Contains(w, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(i => i.Id.ToString(CultureInfo.InvariantCulture) == q ? 0 : i.Id.ToString(CultureInfo.InvariantCulture).StartsWith(q, StringComparison.Ordinal) ? 1 : 2)
                     .ThenBy(i => i.Id)
                     .ToList<IPickItem>();
    }
}

/// <summary>A game DB list plus a "0 – none" entry (sub-target sets, special bonuses …).</summary>
public class NoneOrLookupList(LookupList? list, string noneName, string missingText) : IPickList
{
    public PickItem None { get; } = new(0, noneName, "", IsSynthetic: true);

    public IPickItem? FindItem(long id) => id == 0 ? None : list?.Find(id);
    public string MissingText { get; } = missingText;
    public event EventHandler? Changed { add { } remove { } }

    public IReadOnlyList<IPickItem> SearchItems(string? query)
    {
        var found = list?.Search(query, limit: 1000) ?? [];
        var q = (query ?? "").Trim();
        var withNone = q.Length == 0 || $"0 {None.Name} none".Contains(q, StringComparison.OrdinalIgnoreCase);
        return withNone ? [None, .. found] : [.. found];
    }

    /// <summary>The entry's name, or the missing text.</summary>
    public string Describe(long id) => id == 0 ? None.Name : list?.Find(id)?.Name is { Length: > 0 } name ? name : MissingText.Trim('(', ')');
}

/// <summary>Sub-target sets from the game DB, plus "0 – no sub-target".</summary>
public sealed class SubTargetPickList(LookupList? sets)
    : NoneOrLookupList(sets, "no sub-target", "(not in the game DB's sub_target_types)");

/// <summary>A row in the leader skill table, with codes turned into names.</summary>
public sealed record LeaderRowItem(LeaderSkillRow Row, string Timing, string Effect, string Values, string Target, string SubTarget, string Calc, string Conditions)
{
    /// <summary>Makes <see cref="ConditionsTip"/>, the first time it's shown.</summary>
    public Func<string?>? MakeConditionsTip { get; init; }

    /// <summary>The conditions in plain words (category names included), for the table's tooltip; null when none.</summary>
    public string? ConditionsTip => (_tip ??= new Lazy<string?>(() => MakeConditionsTip?.Invoke() is { Length: > 0 } t ? t : null)).Value;
    private Lazy<string?>? _tip;

    public long Id => Row.Id;
}

/// <summary>
/// The Leader Skill tab: the set (leader_skill_sets, id = mod ID: name + description) and its effect
/// rows (leader_skills, prefix IDs), with a form + table like the Passive tab.
/// </summary>
public sealed partial class LeaderSkillEditorViewModel : ObservableObject
{
    public const string FieldExecTiming = "exec_timing_type";
    public const string FieldEfficacy = "efficacy_type";
    public const string FieldTarget = "target_type";
    public const string FieldSubTarget = "sub_target_type_set_id";
    public const string FieldCalc = "calc_option";
    public const string FieldValues = "efficacy_values";
    public const string FieldConditions = "causality_conditions";
    public const string FieldSetName = "name";
    public const string FieldSetDescription = "description";

    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly ConditionDescriber _describer;
    private string _focused = FieldEfficacy;
    private bool _loadingSet;

    public LeaderSkillEditorViewModel(AppServices services, IDialogService dialogs, long modId)
    {
        _services = services;
        _dialogs = dialogs;
        ModId = modId;
        _describer = new ConditionDescriber(services, modId);
        SubTargets = new SubTargetPickList(services.Game?.SubTargetSets);
        LoadEfficacies();
        LoadSet();
        LoadRows();
        UpdateDetails();
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");
    private CodeLibrary Codes => _services.Codes;

    public long ModId { get; }

    public CodeList? ExecTimings => Codes.Has(CodeKind.ExecTiming) ? Codes.ExecTimings : null;
    public CodeList? Targets => Codes.Has(CodeKind.Target) ? Codes.Targets : null;
    public CodeList? CalcOptions => Codes.Has(CodeKind.CalcOption) ? Codes.CalcOptions : null;
    public SubTargetPickList SubTargets { get; }

    /// <summary>Efficacy codes used by leader skills (game DB + patches DB), with use counts and an official example.</summary>
    [ObservableProperty] public partial PickItemList Efficacies { get; private set; } = new([], "");
    private Dictionary<long, LeaderEfficacyUse> _uses = [];

    private void LoadEfficacies()
    {
        var uses = _services.Db?.LeaderEfficacies() ?? _services.Game?.LeaderEfficacies ?? [];
        _uses = uses.ToDictionary(u => u.EfficacyType);
        Efficacies = new PickItemList(uses.Select(u =>
        {
            var labels = LeaderValues.Labels(u.EfficacyType);
            var meaning = labels == null ? "" : string.Join(" / ", labels.Where(l => l != "(unused)")) + " · ";
            var example = u.Example == null ? "" : $"e.g. {OneLine(u.Example.Description)} {u.Example.EfficacyValues}";
            return new PickItem(u.EfficacyType, $"{meaning}used {u.TotalUses}×", example);
        }), "(not used by any leader skill yet)");
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // ------------------------------------------------------------------ the set

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoSet))]
    public partial bool HasSet { get; private set; }

    public bool HasNoSet => !HasSet;

    [ObservableProperty] public partial string SetName { get; set; } = "";
    [ObservableProperty] public partial string SetDescription { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveSetCommand))]
    public partial bool SetDirty { get; private set; }

    partial void OnSetNameChanged(string value) { if (!_loadingSet && HasSet) SetDirty = true; }
    partial void OnSetDescriptionChanged(string value) { if (!_loadingSet && HasSet) SetDirty = true; }

    private void LoadSet()
    {
        var set = _services.Db == null ? null : Db.GetLeaderSkillSet(ModId);
        _loadingSet = true;
        try
        {
            HasSet = set != null;
            SetName = set?.Name ?? "";
            SetDescription = (set?.Description ?? "").Replace("\r\n", "\n");
            SetDirty = false;
        }
        finally { _loadingSet = false; }
        AddNewCommand.NotifyCanExecuteChanged();
        RemoveLeaderSkillCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CreateSet()
    {
        if (string.IsNullOrWhiteSpace(SetName)) { Show("Give the leader skill a name.", isError: true); return; }
        if (Run(() => Db.CreateLeaderSkillSet(ModId, SetName, SetDescription), $"Created leader skill {ModId}."))
        {
            LoadSet();
            LoadRows();
        }
    }

    [RelayCommand(CanExecute = nameof(SetDirty))]
    private void SaveSet()
    {
        var written = false;
        if (!Run(() => written = Db.UpdateLeaderSkillSet(ModId, SetName, SetDescription), "")) return;
        LoadSet();
        Show(written ? "Leader skill name and description saved." : "No changes to save.", isError: false);
    }

    private bool CanRemove() => HasSet;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveLeaderSkill()
    {
        if (!_dialogs.Confirm($"Remove the leader skill: leader_skill_sets {ModId} and all {Rows.Count} of its leader_skills rows?\n" +
                              "(The mod's own conditions they alone use are removed too. A backup is made first.)", "Remove leader skill"))
            return;
        if (Run(() => Db.DeleteLeaderSkillSet(ModId), $"Removed leader skill {ModId}."))
        {
            ResetForm();
            LoadSet();
            LoadRows();
        }
    }

    /// <summary>Unsaved name/description or row edits.</summary>
    public bool HasUnsavedChanges => SetDirty || HasUnsavedRowChanges;

    // ------------------------------------------------------------------ the row form

    /// <summary>
    /// The new / cleared row's defaults (2.0.2), from official leader skills and mine: timing 1, target 2
    /// (allies), no sub-target, efficacy 5 (Ki) with calc 0, values [0,0,0].
    /// </summary>
    public const long DefaultExecTiming = 1, DefaultTarget = 2, DefaultSubTarget = 0, DefaultEfficacy = 5, DefaultCalcOption = 0;
    public const string DefaultValues = "[0,0,0]";

    /// <summary>
    /// The calc_option that goes with an efficacy in official leader skills (2.0.2): picking one of these by
    /// hand sets the calc too (it can still be changed afterwards); other codes keep the current calc.
    /// </summary>
    public static readonly IReadOnlyDictionary<long, long> CalcForEfficacy = new Dictionary<long, long>
    {
        [104] = 2, [82] = 2, [5] = 0, [83] = 0,
    };

    [ObservableProperty] public partial long? ExecTimingId { get; set; } = DefaultExecTiming;
    [ObservableProperty] public partial long? TargetId { get; set; } = DefaultTarget;
    [ObservableProperty] public partial long? SubTargetId { get; set; } = DefaultSubTarget;
    [ObservableProperty] public partial long? EfficacyId { get; set; } = DefaultEfficacy;
    [ObservableProperty] public partial long? CalcOptionId { get; set; } = DefaultCalcOption;
    [ObservableProperty] public partial string Value1Text { get; set; } = "0";
    [ObservableProperty] public partial string Value2Text { get; set; } = "0";
    [ObservableProperty] public partial string Value3Text { get; set; } = "0";

    /// <summary>Edit efficacy_values as raw JSON instead of three numbers.</summary>
    [ObservableProperty] public partial bool RawValues { get; set; }
    [ObservableProperty] public partial string RawValuesText { get; set; } = "[0,0,0]";
    [ObservableProperty] public partial string ConditionsText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(FormTitle))]
    [NotifyCanExecuteChangedFor(nameof(SaveChangesCommand), nameof(DeleteCommand))]
    public partial long? EditingId { get; set; }

    public bool IsEditing => EditingId != null;
    public string FormTitle => EditingId is long id ? $"Editing leader row {id}" : $"New leader row (will be {NextId})";
    public long NextId => IdAllocator.NextId(Rows.Select(r => r.Id), ModId);

    partial void OnExecTimingIdChanged(long? value) => FieldChanged(FieldExecTiming);
    partial void OnTargetIdChanged(long? value) => FieldChanged(FieldTarget);
    partial void OnCalcOptionIdChanged(long? value) => FieldChanged(FieldCalc);
    partial void OnSubTargetIdChanged(long? value)
    {
        OnPropertyChanged(nameof(SubTargetText));
        FieldChanged(FieldSubTarget);
    }

    /// <summary>True while a row or the defaults are put into the form: their values and calc stay.</summary>
    private bool _fillingForm;

    partial void OnEfficacyIdChanged(long? oldValue, long? newValue)
    {
        // Changing the effect by hand (2.0.2): its values start afresh and the calc follows the efficacy.
        if (_fillingForm || oldValue == newValue) return;
        LoadValues(DefaultValues);
        if (newValue is long id && CalcForEfficacy.TryGetValue(id, out var calc)) CalcOptionId = calc;
    }

    partial void OnEfficacyIdChanged(long? value)
    {
        OnPropertyChanged(nameof(Value1Label));
        OnPropertyChanged(nameof(Value2Label));
        OnPropertyChanged(nameof(Value3Label));
        FieldChanged(FieldEfficacy);
    }

    partial void OnConditionsTextChanged(string value)
    {
        OnPropertyChanged(nameof(ConditionsPreview));
        FieldChanged(FieldConditions);
    }

    private bool _settingValues;

    partial void OnRawValuesChanged(bool value)
    {
        if (_settingValues) return;
        if (value)
        {
            if (TryReadFields(out var v)) RawValuesText = LeaderValues.Format(v[0], v[1], v[2]);
        }
        else if (LeaderValues.TryParse(RawValuesText) is { } v)
        {
            SetFields(v);
        }
        else
        {
            Show("The raw JSON isn't three whole numbers, so it stays as raw JSON.", isError: true);
            Post(() => RawValues = true);
        }
    }

    /// <summary>"Super Heroes" category … for the sub-target set field.</summary>
    public string SubTargetText => SubTargetId is long id ? SubTargets.Describe(id) : "";

    private IReadOnlyList<string>? Labels => EfficacyId is long id ? LeaderValues.Labels(id) : null;
    public string Value1Label => Labels?[0] ?? "Value 1";
    public string Value2Label => Labels?[1] ?? "Value 2";
    public string Value3Label => Labels?[2] ?? "Value 3";

    private void SetFields(long[] v)
    {
        Value1Text = v[0].ToString(CultureInfo.InvariantCulture);
        Value2Text = v[1].ToString(CultureInfo.InvariantCulture);
        Value3Text = v[2].ToString(CultureInfo.InvariantCulture);
    }

    private bool TryReadFields(out long[] values)
    {
        values = new long[3];
        string[] texts = [Value1Text, Value2Text, Value3Text];
        for (var i = 0; i < 3; i++)
            if (!long.TryParse(texts[i].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i])) return false;
        return true;
    }

    /// <summary>What efficacy_values will be written: "[a,b,c]", or the raw JSON as typed.</summary>
    public string ValuesToSave => RawValues ? RawValuesText.Trim() : TryReadFields(out var v) ? LeaderValues.Format(v[0], v[1], v[2]) : "";

    // ------------------------------------------------------------------ conditions (same builder as passives)

    private List<CausalityInput> _newConditions = [];

    private void SetNewConditions(IEnumerable<CausalityInput> conditions)
    {
        _newConditions = [.. conditions];
        OnPropertyChanged(nameof(ConditionsPreview));
        FieldChanged(FieldConditions);
    }

    [RelayCommand]
    private void OpenConditionBuilder()
    {
        var builder = new ConditionBuilderViewModel(_services, ModId, ConditionsText, _newConditions);
        if (!_dialogs.ShowConditionBuilder(builder) || builder.Result is not { } result) return;
        _newConditions = [.. result.NewConditions];
        ConditionsText = result.Text;
        SetNewConditions(result.NewConditions);
    }

    /// <summary>Sets the conditions as the builder would (text, plus new conditions referenced as new1 …).</summary>
    public void SetConditions(string text, IReadOnlyList<CausalityInput> newConditions)
    {
        _newConditions = [.. newConditions];
        ConditionsText = text;
        SetNewConditions(newConditions);
    }

    private (ConditionNode? Node, List<CausalityInput> New) ReadConditions()
    {
        var node = ConditionExpression.ParseEditable(ConditionsText);
        var used = node?.Ids().Where(id => id < 0).Distinct().OrderByDescending(id => id).ToList() ?? [];
        foreach (var id in used)
            if ((int)-id > _newConditions.Count)
                throw new ConditionFormatException(ConditionProblem.BadSource,
                    $"{ConditionExpression.NewToken(id)} isn't defined. Add new conditions with the Builder.");
        var renumber = used.Select((old, i) => (old, now: -(long)(i + 1))).ToDictionary(p => p.old, p => p.now);
        return (node?.MapIds(id => id < 0 ? renumber[id] : id), used.Select(id => _newConditions[(int)-id - 1]).ToList());
    }

    public string ConditionsPreview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ConditionsText)) return "No conditions (NULL).";
            try
            {
                var (node, _) = ReadConditions();
                var predicted = _describer.PredictIds(node);
                return ConditionExpression.ToColumnValue(node!.MapIds(id => id < 0 ? predicted[id] : id))!;
            }
            catch (ConditionFormatException ex) { return "⚠ " + ex.Message; }
        }
    }

    // ------------------------------------------------------------------ rows

    public ObservableCollection<LeaderRowItem> Rows { get; } = [];

    [ObservableProperty] public partial LeaderRowItem? SelectedRow { get; set; }

    private bool _selectingInternally;

    partial void OnSelectedRowChanged(LeaderRowItem? oldValue, LeaderRowItem? newValue)
    {
        if (_selectingInternally || newValue == null || newValue.Id == EditingId) return;
        if (!ConfirmDiscardRowChanges())
        {
            var editing = Rows.FirstOrDefault(r => r.Id == EditingId) ?? oldValue;
            Post(() => SelectInternally(editing));
            return;
        }
        LoadForm(newValue.Row);
    }

    private void SelectInternally(LeaderRowItem? item)
    {
        _selectingInternally = true;
        try { SelectedRow = item; }
        finally { _selectingInternally = false; }
    }

    private static void Post(Action action)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } ui) ui.BeginInvoke(action);
        else action();
    }

    private void LoadRows()
    {
        Rows.Clear();
        if (_services.Db != null && HasSet)
            foreach (var r in Db.GetLeaderSkills(ModId)) Rows.Add(ToItem(r));
        OnPropertyChanged(nameof(NextId));
        OnPropertyChanged(nameof(FormTitle));
        SelectInternally(EditingId is long id ? Rows.FirstOrDefault(r => r.Id == id) : null);
    }

    private LeaderRowItem ToItem(LeaderSkillRow r)
    {
        string Name(IPickList? list, long id) => list?.FindItem(id)?.Name ?? "(unknown)";
        string conditions;
        try
        {
            var node = ConditionExpression.FromColumnValue(r.CausalityConditions);
            conditions = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException) { conditions = "⚠ " + r.CausalityConditions; }
        return new LeaderRowItem(r,
            $"{r.ExecTimingType} – {Name(ExecTimings, r.ExecTimingType)}",
            r.EfficacyType.ToString(CultureInfo.InvariantCulture),
            r.EfficacyValues ?? "",
            $"{r.TargetType} – {Name(Targets, r.TargetType)}",
            $"{r.SubTargetTypeSetId} – {SubTargets.Describe(r.SubTargetTypeSetId)}",
            $"{r.CalcOption} – {Name(CalcOptions, r.CalcOption)}",
            conditions)
        { MakeConditionsTip = () => _describer.DescribeColumn(r.CausalityConditions) };
    }

    private sealed record FormSnapshot(long? Exec, long? Target, long? Sub, long? Eff, long? Calc, string Values, string Conditions, string New);

    private FormSnapshot? _savedForm;

    private FormSnapshot CurrentForm() => new(ExecTimingId, TargetId, SubTargetId, EfficacyId, CalcOptionId,
        RawValues ? RawValuesText.Trim() : $"{Value1Text.Trim()},{Value2Text.Trim()},{Value3Text.Trim()}",
        ConditionsText.Trim(), string.Join(";", _newConditions));

    public bool HasUnsavedRowChanges => EditingId != null && _savedForm != null && _savedForm != CurrentForm();

    private bool ConfirmDiscardRowChanges() =>
        !HasUnsavedRowChanges || _dialogs.Confirm($"Leader row {EditingId} has unsaved changes. Discard them?", "Unsaved changes");

    private void LoadForm(LeaderSkillRow r)
    {
        EditingId = r.Id;
        ExecTimingId = r.ExecTimingType;
        TargetId = r.TargetType;
        SubTargetId = r.SubTargetTypeSetId;
        _fillingForm = true;
        try { EfficacyId = r.EfficacyType; }        // the row's values and calc stay
        finally { _fillingForm = false; }
        CalcOptionId = r.CalcOption;
        LoadValues(r.EfficacyValues);
        LoadConditions(r);
        _savedForm = CurrentForm();
    }

    private void LoadValues(string? json)
    {
        _settingValues = true;
        try
        {
            if (LeaderValues.TryParse(json) is { } v)
            {
                SetFields(v);
                RawValuesText = LeaderValues.Format(v[0], v[1], v[2]);
                RawValues = false;
            }
            else
            {
                RawValuesText = json ?? "";
                RawValues = true;
            }
        }
        finally { _settingValues = false; }
    }

    private void LoadConditions(LeaderSkillRow r)
    {
        _newConditions = [];
        try
        {
            var node = ConditionExpression.FromColumnValue(r.CausalityConditions);
            ConditionsText = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException) { ConditionsText = r.CausalityConditions ?? ""; }
        SetNewConditions([]);
    }

    /// <summary>The row from the form and the new conditions it creates, or what's missing.</summary>
    public LeaderSkillInput? BuildInput(out string error, out IReadOnlyList<CausalityInput> newConditions)
    {
        newConditions = [];
        var problems = new List<string>();
        long Required(long? v, string name)
        {
            if (v == null) problems.Add($"Choose {name}.");
            return v ?? 0;
        }

        var values = ValuesToSave;
        if (RawValues)
        {
            if (!LeaderValues.IsValidJson(values)) problems.Add("efficacy_values isn't valid JSON.");
        }
        else if (values.Length == 0) problems.Add("The three values must be whole numbers.");

        var input = new LeaderSkillInput
        {
            ExecTimingType = Required(ExecTimingId, "exec_timing_type"),
            TargetType = Required(TargetId, "target_type"),
            SubTargetTypeSetId = SubTargetId ?? 0,
            EfficacyType = Required(EfficacyId, "efficacy_type"),
            CalcOption = Required(CalcOptionId, "calc_option"),
            EfficacyValues = values,
        };

        ConditionNode? conditions = null;
        try
        {
            (conditions, var created) = ReadConditions();
            newConditions = created;
        }
        catch (ConditionFormatException ex) { problems.Add("Conditions: " + ex.Message); }

        error = string.Join("\n", problems);
        return problems.Count == 0 ? input with { Conditions = conditions } : null;
    }

    private bool CanAdd() => HasSet;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void AddNew()
    {
        var input = BuildInput(out var error, out var newConditions);
        if (input == null) { Show(error, isError: true); return; }
        LeaderSkillRow? added = null;
        if (Run(() => added = Db.AddLeaderSkill(ModId, input, newConditions), ""))
        {
            // 2.0.2: back to the defaults for the next row, like the Passive tab.
            ResetForm();
            LoadRows();
            Show($"Added leader row {added!.Id}.", isError: false);
        }
    }

    [RelayCommand(CanExecute = nameof(IsEditing))]
    private void SaveChanges()
    {
        if (EditingId is not long id) return;
        var input = BuildInput(out var error, out var newConditions);
        if (input == null) { Show(error, isError: true); return; }
        if (newConditions.Count == 0 && Db.IsLeaderSkillUnchanged(id, input))
        {
            _savedForm = CurrentForm();
            Show($"No changes to save in leader row {id}.", isError: false);
            return;
        }
        LeaderSkillRow? saved = null;
        if (Run(() => saved = Db.UpdateLeaderSkill(id, input, newConditions), $"Saved leader row {id}."))
        {
            LoadConditions(saved!);
            _savedForm = CurrentForm();
            LoadRows();
        }
    }

    /// <summary>The empty form as <see cref="ResetForm"/> leaves it.</summary>
    private static readonly FormSnapshot DefaultForm =
        new(DefaultExecTiming, DefaultTarget, DefaultSubTarget, DefaultEfficacy, DefaultCalcOption, "0,0,0", "", "");

    /// <summary>True while the new-row form still holds just the defaults (nothing filled in yet).</summary>
    public bool IsUntouchedNewRow => EditingId == null && !RawValues && CurrentForm() == DefaultForm;

    /// <summary>
    /// Ctrl+S: the name/description if changed, then the row (save when editing, add when new and filled in;
    /// a form still at its defaults isn't added, so saving the name doesn't make an empty Ki row).
    /// </summary>
    public void SaveAll()
    {
        if (!HasSet) { CreateSet(); return; }
        if (SetDirty) SaveSet();
        if (IsEditing) SaveChanges();
        else if (EfficacyId != null && !IsUntouchedNewRow) AddNew();
    }

    [RelayCommand(CanExecute = nameof(IsEditing))]
    private void Delete()
    {
        if (EditingId is not long id) return;
        if (!_dialogs.Confirm($"Delete leader row {id}?\n(A backup is made first.)", "Delete leader row")) return;
        if (Run(() => Db.DeleteLeaderSkill(id), $"Deleted leader row {id}."))
        {
            EditingId = null;
            SelectInternally(null);
            LoadRows();
        }
    }

    [RelayCommand]
    private void Clear()
    {
        if (!ConfirmDiscardRowChanges()) return;
        ResetForm();
        Message = "";
    }

    /// <summary>Back to a "new leader row" form with the defaults (2.0.2).</summary>
    private void ResetForm()
    {
        SelectInternally(null);
        EditingId = null;
        _savedForm = null;
        ExecTimingId = DefaultExecTiming;
        TargetId = DefaultTarget;
        SubTargetId = DefaultSubTarget;
        _fillingForm = true;
        try { EfficacyId = DefaultEfficacy; }
        finally { _fillingForm = false; }
        CalcOptionId = DefaultCalcOption;
        LoadValues(DefaultValues);
        ConditionsText = "";
        SetNewConditions([]);
    }

    // ------------------------------------------------------------------ messages

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    private void Show(string message, bool isError)
    {
        MessageIsError = isError;
        Message = message;
    }

    private bool Run(Action action, string success)
    {
        try
        {
            action();
            if (success.Length > 0) Show(success, isError: false);
            return true;
        }
        catch (Exception ex) when (ex is PatchDbException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Show(ex.Message, isError: true);
            return false;
        }
    }

    // ------------------------------------------------------------------ details panel

    [ObservableProperty] public partial string DetailsTitle { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<DetailSection> DetailsSections { get; set; } = [];

    public void FocusField(string field)
    {
        _focused = field;
        UpdateDetails();
    }

    private void FieldChanged(string field)
    {
        if (_focused == field || (field == FieldEfficacy && _focused == FieldValues)) UpdateDetails();
    }

    private void UpdateDetails()
    {
        var (title, sections) = _focused switch
        {
            FieldExecTiming => CodeDetails("exec_timing_type", ExecTimings, ExecTimingId),
            FieldTarget => CodeDetails("target_type", Targets, TargetId),
            FieldCalc => CodeDetails("calc_option", CalcOptions, CalcOptionId),
            FieldSubTarget => SubTargetDetails(),
            FieldConditions => ConditionDetails(),
            FieldEfficacy or FieldValues => EfficacyDetails(),
            FieldSetName => ("Leader skill name", (IReadOnlyList<DetailSection>)[new DetailSection("", "leader_skill_sets.name – shown as the leader skill's title in the game.")]),
            FieldSetDescription => ("Leader skill description", [new DetailSection("", "leader_skill_sets.description – the text shown in the game, kept exactly as typed (line breaks included).")]),
            _ => (_focused, []),
        };
        DetailsTitle = title;
        DetailsSections = sections;
    }

    private static (string, IReadOnlyList<DetailSection>) CodeDetails(string field, CodeList? list, long? id)
    {
        if (list == null) return (field, [new DetailSection("", "This code list couldn't be loaded.")]);
        if (id == null) return (field, [new DetailSection("", "Pick a code. Type to search, e.g. a number or a word.")]);
        var e = list.Find(id.Value);
        if (e == null) return ($"{id} – unknown", [new DetailSection("", $"{id} isn't in the codes file.")]);
        var sections = new List<DetailSection>();
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        if (sections.Count == 0) sections.Add(new DetailSection("", "No notes for this code."));
        return (e.Display, sections);
    }

    private (string, IReadOnlyList<DetailSection>) EfficacyDetails()
    {
        var intro = new DetailSection("", "Leader skills have no code list: these are the efficacy codes already used by leader skills " +
                                          "(game DB + patches DB), each with an official example.");
        if (EfficacyId is not long id) return ("efficacy_type", [intro]);

        var sections = new List<DetailSection>();
        if (_uses.TryGetValue(id, out var use))
        {
            sections.Add(new DetailSection("Used", $"{use.GameUses}× in the game DB, {use.MyUses}× in the patches DB."));
            if (use.Example is { } ex)
                sections.Add(new DetailSection("Official example",
                    $"{ex.SetName} (leader_skill_sets {ex.SetId})\n{ex.Description.Replace("\r\n", "\n")}\n\nefficacy_values {ex.EfficacyValues}"));
            else sections.Add(new DetailSection("Official example", "Only used in the patches DB, so there's no official example."));
        }
        else sections.Add(new DetailSection("⚠ Not used by any leader skill yet", $"{id} isn't used by any leader skill in either DB. Check it works in-game.", true));

        var labels = LeaderValues.Labels(id);
        sections.Add(new DetailSection("efficacy_values",
            labels == null
                ? "Three numbers, saved as [a,b,c]. Their meaning isn't clear from the examples: compare with the official example."
                : $"Saved as [a,b,c]:\n  value 1 = {labels[0]}\n  value 2 = {labels[1]}\n  value 3 = {labels[2]}",
            _focused == FieldValues));
        return ($"{id} – leader efficacy", sections);
    }

    private (string, IReadOnlyList<DetailSection>) SubTargetDetails() =>
        ("sub_target_type_set_id",
        [
            new DetailSection("", "Narrows target_type to allies matching a set from the game DB's sub_target_types: " +
                                  "target_value_type 1 = a category (shown by name), other types as \"type X = value Y\". 0 = no sub-target. " +
                                  "Type a number or search by category name."),
            new DetailSection(SubTargetId is long id ? $"Set {id}" : "Set", SubTargetText, true),
        ]);

    private (string, IReadOnlyList<DetailSection>) ConditionDetails()
    {
        var sections = new List<DetailSection>
        {
            new("How to write conditions",
                "Same as passives: click Builder… or type condition IDs joined with & (AND) or | (OR), brackets for groups. " +
                "new1, new2 … are new conditions made in the builder; they get the mod's next condition IDs when saved. Blank = none (NULL)."),
        };
        if (string.IsNullOrWhiteSpace(ConditionsText)) return ("Conditions", sections);
        try
        {
            var (node, created) = ReadConditions();
            var predicted = _describer.PredictIds(node);
            sections.Add(new DetailSection("Conditions used",
                string.Join("\n", node!.Ids().Distinct().Select(id => _describer.Describe(id, created, predicted).Display))));
            sections.Add(new DetailSection("Will be saved as", ConditionsPreview));
        }
        catch (ConditionFormatException ex) { sections.Add(new DetailSection("⚠ Problem", ex.Message, true)); }
        return ("Conditions", sections);
    }
}
