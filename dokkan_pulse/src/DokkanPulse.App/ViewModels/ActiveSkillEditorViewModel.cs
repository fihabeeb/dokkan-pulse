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

/// <summary>
/// Ultimate specials of both DBs: the game DB's and the patches DB's (e.g. 449966 "For MY blue fusions"),
/// each shown with its multiplier. <see cref="Reload"/> after the patches DB's change.
/// </summary>
public sealed class UltimateSpecialPickList(LookupList? game, Func<IReadOnlyList<UltimateSpecialRow>> mine) : IPickList
{
    private List<PickItem> _mine = Read(mine);

    private static List<PickItem> Read(Func<IReadOnlyList<UltimateSpecialRow>> mine) =>
        [.. mine().Select(u => new PickItem(u.Id, $"{u.Name} (×{u.IncreaseRate.ToString(CultureInfo.InvariantCulture)})", $"{u.Description} · patches DB"))];

    public void Reload()
    {
        _mine = Read(mine);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IPickItem? FindItem(long id) => (IPickItem?)_mine.FirstOrDefault(i => i.Id == id) ?? game?.Find(id);
    public string MissingText => "(not in ultimate_specials of either DB)";
    public event EventHandler? Changed;

    public IReadOnlyList<IPickItem> SearchItems(string? query)
    {
        var q = (query ?? "").Trim();
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var mineFound = _mine.Where(i => words.All(w => $"{i.Id}\n{i.Name}\n{i.Summary}".Contains(w, StringComparison.OrdinalIgnoreCase)));
        var gameFound = game?.Search(q, limit: 1000).Where(i => _mine.All(m => m.Id != i.Id)) ?? [];
        return [.. mineFound, .. gameFound];
    }
}

/// <summary>An effect in the active skill's table, with codes turned into names.</summary>
public sealed record ActiveRowItem(ActiveSkillRow Row, string Effect, string Target, string SubTarget, string Calc)
{
    public long Id => Row.Id;
}

/// <summary>
/// The Active Skill tab: one active skill per mod. The set (active_skill_sets, id = mod ID), its effects
/// (active_skills, passive codes) and its card_active_skills row on the awakened card (written automatically).
/// </summary>
public sealed partial class ActiveSkillEditorViewModel : ObservableObject
{
    public const string FieldName = "active_skill_sets.name";
    public const string FieldEffectDescription = "effect_description";
    public const string FieldConditionDescription = "condition_description";
    public const string FieldTurn = "turn";
    public const string FieldExecLimit = "exec_limit";
    public const string FieldConditions = "causality_conditions";
    public const string FieldUltimate = "ultimate_special_id";
    public const string FieldView = "special_view_id";
    public const string FieldCostumeView = "costume_special_view_id";
    public const string FieldBgm = "bgm_id";
    public const string FieldEfficacy = "efficacy_type";
    public const string FieldTarget = "target_type";
    public const string FieldSubTarget = "sub_target_type_set_id";
    public const string FieldCalc = "calc_option";
    public const string FieldValues = "efficacy_values";
    public const string FieldThumb = "thumb_effect_id";
    public const string FieldSe = "effect_se_id";

    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action _goToCardTab;
    private string _focused = FieldName;

    public ActiveSkillEditorViewModel(AppServices services, IDialogService dialogs, long modId, Action goToCardTab)
    {
        _services = services;
        _dialogs = dialogs;
        _goToCardTab = goToCardTab;
        ModId = modId;
        Conditions = new ConditionField(services, dialogs, modId);
        Conditions.PropertyChanged += (_, _) => FieldChanged(FieldConditions);
        SubTargets = new SubTargetPickList(services.Game?.SubTargetSets);
        Ultimates = new UltimateSpecialPickList(services.Game?.UltimateSpecials, () => _services.Db?.GetUltimateSpecials() ?? []);
        Load();
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");
    private CodeLibrary Codes => _services.Codes;

    public long ModId { get; }

    // ------------------------------------------------------------------ pick lists

    public IPickList? Views => _services.Game?.SpecialViews;
    public UltimateSpecialPickList Ultimates { get; }
    public SubTargetPickList SubTargets { get; }
    public CodeList? Efficacies => Codes.Has(CodeKind.Efficacy) ? Codes.Efficacies : null;
    public CodeList? Targets => Codes.Has(CodeKind.Target) ? Codes.Targets : null;
    public CodeList? CalcOptions => Codes.Has(CodeKind.CalcOption) ? Codes.CalcOptions : null;

    // ------------------------------------------------------------------ state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCards), nameof(CanCreate))]
    public partial bool HasCards { get; private set; }

    public bool HasNoCards => !HasCards;

    /// <summary>The active_skill_sets row exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowForm), nameof(CanCreate), nameof(Title), nameof(SaveSetLabel))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(AddEffectCommand), nameof(SaveTransformationCommand))]
    public partial bool HasActive { get; private set; }

    /// <summary>"Create active skill" was clicked: the form is open but nothing is saved yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowForm), nameof(CanCreate), nameof(Title), nameof(SaveSetLabel))]
    public partial bool IsDraft { get; private set; }

    public bool ShowForm => HasActive || IsDraft;
    public bool CanCreate => HasCards && !HasActive && !IsDraft;
    public string Title => HasActive ? $"Active skill {ModId}" : $"New active skill (will be {ModId})";
    public string SaveSetLabel => HasActive ? "Save active skill" : "Create active skill";

    [ObservableProperty] public partial string CardRowNote { get; private set; } = "";

    private ActiveSkill? _loaded;

    // ------------------------------------------------------------------ 1. the active skill (active_skill_sets)

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string EffectDescription { get; set; } = "";
    [ObservableProperty] public partial string ConditionDescription { get; set; } = "";
    [ObservableProperty] public partial string TurnText { get; set; } = "1";
    [ObservableProperty] public partial string ExecLimitText { get; set; } = "1";
    [ObservableProperty] public partial long? UltimateSpecialId { get; set; }
    [ObservableProperty] public partial long? SpecialViewId { get; set; }
    [ObservableProperty] public partial string CostumeViewText { get; set; } = "0";
    [ObservableProperty] public partial string BgmText { get; set; } = "";

    public ConditionField Conditions { get; }

    partial void OnUltimateSpecialIdChanged(long? value) => FieldChanged(FieldUltimate);
    partial void OnSpecialViewIdChanged(long? value) => FieldChanged(FieldView);

    // ------------------------------------------------------------------ the mod's own ultimate special

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UltimateButtonLabel), nameof(UltimateNote))]
    public partial bool HasOwnUltimate { get; private set; }

    [ObservableProperty] public partial string UltimateName { get; set; } = "";
    [ObservableProperty] public partial string UltimateDescription { get; set; } = "";
    [ObservableProperty] public partial string UltimateRateText { get; set; } = "";

    public string UltimateButtonLabel => HasOwnUltimate ? "Save ultimate special" : "Create ultimate special";
    public string UltimateNote => HasOwnUltimate
        ? $"This mod's own ultimate special ({ModId})."
        : $"Optional: an ultimate special of this mod's own (ultimate_specials {ModId}, aim_target 0); it's then chosen above.";

    private void LoadUltimate()
    {
        var own = _services.Db?.GetUltimateSpecial(ModId);
        HasOwnUltimate = own != null;
        UltimateName = own?.Name ?? "";
        UltimateDescription = (own?.Description ?? "").Replace("\r\n", "\n");
        UltimateRateText = own == null ? "" : Text(own.IncreaseRate);
    }

    [RelayCommand]
    private void SaveUltimate()
    {
        if (!long.TryParse(UltimateRateText.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var rate))
        {
            Show("The ultimate special's multiplier (increase_rate) must be a whole number, e.g. 700.", isError: true);
            return;
        }
        if (HasOwnUltimate)
        {
            var written = false;
            if (!Run(() => written = Db.UpdateUltimateSpecial(ModId, UltimateName, UltimateDescription, rate), "")) return;
            Show(written ? $"Saved ultimate special {ModId}." : $"No changes to save in ultimate special {ModId}.", isError: false);
        }
        else
        {
            if (!Run(() => Db.CreateUltimateSpecial(ModId, UltimateName, UltimateDescription, rate), "")) return;
            UltimateSpecialId = ModId;
            Show($"Created ultimate special {ModId} and chose it for the active skill. Save the active skill to use it.", isError: false);
        }
        LoadUltimate();
        Ultimates.Reload();
    }

    // ------------------------------------------------------------------ load

    /// <summary>Reads the cards, the active skill and the mod's ultimate special. Drops unsaved edits.</summary>
    public void Load()
    {
        if (_services.Db == null) { HasCards = false; return; }
        var (c0, c1) = Db.GetCards(ModId);
        HasCards = c0 != null && c1 != null;
        _loaded = Db.GetActiveSkill(ModId);
        HasActive = _loaded != null;
        IsDraft = false;
        if (_loaded != null) FillSet(_loaded.Set);
        else ClearSet();
        CardRowNote = _loaded == null ? ""
            : _loaded.CardRow is { } row ? $"card_active_skills {row.Id}: on the awakened card {row.CardId} only (written automatically)."
            : $"⚠ The awakened card {IdAllocator.AwakenedCardId(ModId)} has no card_active_skills row for it; Save adds it.";
        LoadUltimate();
        Ultimates.Reload();
        LoadEffects();
        ClearEffectForm();
        LoadTransformation();
        _savedSet = HasActive ? SetSnapshot() : null;
        UpdateDetails();
    }

    /// <summary>After the Card tab created or removed the cards: reload unless there are unsaved edits.</summary>
    public void Refresh()
    {
        if (!HasUnsavedChanges) Load();
    }

    private void FillSet(ActiveSkillSetRow s)
    {
        Name = s.Name;
        EffectDescription = s.EffectDescription.Replace("\r\n", "\n");
        ConditionDescription = s.ConditionDescription.Replace("\r\n", "\n");
        TurnText = Text(s.Turn);
        ExecLimitText = Text(s.ExecLimit);
        Conditions.Load(s.CausalityConditions);
        UltimateSpecialId = s.UltimateSpecialId;
        SpecialViewId = s.SpecialViewId;
        CostumeViewText = Text(s.CostumeSpecialViewId);
        BgmText = s.BgmId is long b ? Text(b) : "";
    }

    private void ClearSet()
    {
        Name = EffectDescription = ConditionDescription = "";
        TurnText = ExecLimitText = "1";
        Conditions.Set("", []);
        UltimateSpecialId = null;
        SpecialViewId = null;
        CostumeViewText = "0";
        BgmText = "";
    }

    private static string Text(long v) => v.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ create / save / revert / remove

    [RelayCommand]
    private void Create()
    {
        if (!HasCards) { Show("Create the cards first.", isError: true); return; }
        if (HasActive) return;
        ClearSet();
        IsDraft = true;
        Show("Fill in the active skill, then click Create active skill.", isError: false);
        UpdateDetails();
    }

    private string? _savedSet;

    private string SetSnapshot() => string.Join("|", Name, EffectDescription, ConditionDescription, TurnText.Trim(), ExecLimitText.Trim(),
        Conditions.Snapshot, UltimateSpecialId, SpecialViewId, CostumeViewText.Trim(), BgmText.Trim());

    public bool HasUnsavedSetChanges => IsDraft || (HasActive && _savedSet != null && _savedSet != SetSnapshot());
    public bool HasUnsavedChanges => HasUnsavedSetChanges || HasUnsavedEffectChanges || HasUnsavedTransformationChanges;

    /// <summary>The set's fields from the form, or what's wrong.</summary>
    public (ActiveSkillSetInput Input, IReadOnlyList<CausalityInput> New)? BuildSet(out string error)
    {
        var problems = new List<string>();
        long Number(string text, string name)
        {
            if (long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n;
            problems.Add($"{name} must be a whole number.");
            return 0;
        }

        if (string.IsNullOrWhiteSpace(Name)) problems.Add("Give the active skill a name.");
        ConditionNode? node = null;
        List<CausalityInput> created = [];
        try { (node, created) = Conditions.Read(); }
        catch (ConditionFormatException ex) { problems.Add("Conditions: " + ex.Message); }

        var input = new ActiveSkillSetInput
        {
            Name = Name.Trim(), EffectDescription = EffectDescription, ConditionDescription = ConditionDescription,
            Turn = Number(TurnText, "turn"), ExecLimit = Number(ExecLimitText, "exec_limit"), Conditions = node,
            UltimateSpecialId = UltimateSpecialId, SpecialViewId = SpecialViewId,
            CostumeSpecialViewId = Number(CostumeViewText, "costume_special_view_id"),
            BgmId = string.IsNullOrWhiteSpace(BgmText) ? null : Number(BgmText, "bgm_id"),
        };
        error = string.Join("\n", problems);
        return problems.Count == 0 ? (input, created) : null;
    }

    [RelayCommand]
    private void SaveSet()
    {
        if (!ShowForm) return;
        if (BuildSet(out var error) is not var (input, created)) { Show(error, isError: true); return; }
        if (!HasActive)
        {
            if (!Run(() => Db.CreateActiveSkill(ModId, input, created), "")) return;
            Load();
            Show($"Created active skill {ModId} (and its card_active_skills row on the awakened card). Now add its effects.", isError: false);
            return;
        }
        var written = false;
        if (!Run(() => written = Db.UpdateActiveSkill(ModId, input, created), "")) return;
        if (!HasUnsavedEffectChanges) Load();
        else { _savedSet = SetSnapshot(); _loaded = Db.GetActiveSkill(ModId); }
        Show(written ? $"Saved active skill {ModId}." : $"No changes to save in active skill {ModId}.", isError: false);
    }

    [RelayCommand]
    private void Revert() => Load();

    private bool CanRemove() => HasActive;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        if (!HasActive || _loaded == null) return;
        if (!_dialogs.Confirm($"Remove active skill {ModId} \"{_loaded.Set.Name}\": its active_skill_sets row, its {_loaded.Effects.Count} effect(s) " +
                              "and its card_active_skills row?\n(The mod's own conditions only it uses are removed too. A backup is made first.)",
                "Remove active skill"))
            return;
        var alsoUltimate = Db.CanDeleteOwnUltimateSpecial(ModId) &&
            _dialogs.Confirm($"Also delete this mod's own ultimate special {ModId} \"{Db.GetUltimateSpecial(ModId)!.Name}\"? Nothing else uses it.",
                "Delete ultimate special");
        if (!Run(() => Db.DeleteActiveSkill(ModId, alsoUltimate), alsoUltimate
                ? $"Removed active skill {ModId} and ultimate special {ModId}."
                : $"Removed active skill {ModId}."))
            return;
        var (m, e) = (Message, MessageIsError);
        Load();
        Show(m, e);
    }

    // ------------------------------------------------------------------ 2. effects (active_skills)

    public ObservableCollection<ActiveRowItem> Effects { get; } = [];

    [ObservableProperty] public partial ActiveRowItem? SelectedEffect { get; set; }

    /// <summary>A new / cleared effect's defaults (V3.2, as on the Passive tab): target 1, calc 2, sub-target 0, values 0, {}.</summary>
    public const long DefaultEffectTarget = 1, DefaultEffectCalc = 2, DefaultEffectSubTarget = 0;
    public const string DefaultEfficacyValues = "{}";

    [ObservableProperty] public partial long? EfficacyId { get; set; }
    [ObservableProperty] public partial long? TargetId { get; set; } = DefaultEffectTarget;
    [ObservableProperty] public partial long? SubTargetId { get; set; } = DefaultEffectSubTarget;
    [ObservableProperty] public partial long? CalcOptionId { get; set; } = DefaultEffectCalc;
    [ObservableProperty] public partial string EffVal1Text { get; set; } = "0";
    [ObservableProperty] public partial string EffVal2Text { get; set; } = "0";
    [ObservableProperty] public partial string EffVal3Text { get; set; } = "0";
    [ObservableProperty] public partial string EfficacyValuesText { get; set; } = DefaultEfficacyValues;
    [ObservableProperty] public partial string ThumbText { get; set; } = "";
    [ObservableProperty] public partial string SeText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingEffect), nameof(EffectFormTitle))]
    [NotifyCanExecuteChangedFor(nameof(SaveEffectCommand), nameof(DeleteEffectCommand))]
    public partial long? EditingEffectId { get; private set; }

    public bool IsEditingEffect => EditingEffectId != null;
    public string EffectFormTitle => EditingEffectId is long id ? $"Editing effect {id}" : $"New effect (will be {_nextEffectId})";
    public string EffectsNote => HasActive ? "" : "Create the active skill first, then add its effects.";

    private long _nextEffectId;

    partial void OnHasActiveChanged(bool value) => OnPropertyChanged(nameof(EffectsNote));

    partial void OnEfficacyIdChanged(long? value)
    {
        foreach (var n in new[] { nameof(EffVal1Label), nameof(EffVal2Label), nameof(EffVal3Label), nameof(EffVal1Used), nameof(EffVal2Used), nameof(EffVal3Used) })
            OnPropertyChanged(n);
        FieldChanged(FieldEfficacy);
    }

    /// <summary>True while a saved effect or the defaults are put into the form: their values stay.</summary>
    private bool _fillingEffect;

    partial void OnEfficacyIdChanged(long? oldValue, long? newValue)
    {
        // Changing the effect by hand starts its values afresh (V3.2, as on the Passive tab).
        if (_fillingEffect || oldValue == newValue) return;
        EffVal1Text = EffVal2Text = EffVal3Text = "0";
        EfficacyValuesText = DefaultEfficacyValues;
    }

    partial void OnTargetIdChanged(long? value) => FieldChanged(FieldTarget);
    partial void OnSubTargetIdChanged(long? value) => FieldChanged(FieldSubTarget);
    partial void OnCalcOptionIdChanged(long? value) => FieldChanged(FieldCalc);

    // The codes file describes passive value columns as eff_value1–3; active_skills calls them eff_val1–3.
    private CodeEntry? Efficacy => EfficacyId is long id ? Efficacies?.Find(id) : null;
    private ValueField? EffField(int n) => Efficacy?.Value($"eff_value{n}");
    private string ValueLabel(int n) => Efficacy == null ? $"eff_val{n}" : EffField(n)?.Label is { } l ? (l.Length == 0 ? "Option" : l) : $"eff_val{n}";

    public string EffVal1Label => ValueLabel(1);
    public string EffVal2Label => ValueLabel(2);
    public string EffVal3Label => ValueLabel(3);
    public bool EffVal1Used => EffField(1)?.IsUsed ?? true;
    public bool EffVal2Used => EffField(2)?.IsUsed ?? true;
    public bool EffVal3Used => EffField(3)?.IsUsed ?? true;

    private bool _selectingEffect;

    partial void OnSelectedEffectChanged(ActiveRowItem? oldValue, ActiveRowItem? newValue)
    {
        if (_selectingEffect || newValue == null || newValue.Id == EditingEffectId) return;
        if (newValue.Row.EfficacyType == PatchDb.Transformation)
        {
            // The 103 row belongs to the Transformation section; it's never loaded into the effects form.
            Show("That's the transformation: change or remove it in the Transformation section above.", isError: false);
            var back = EditingEffectId is long e ? Effects.FirstOrDefault(r => r.Id == e) : null;
            if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(() => SelectEffectInternally(back));
            else SelectEffectInternally(back);
            return;
        }
        if (HasUnsavedEffectChanges && !_dialogs.Confirm($"Effect {EditingEffectId} has unsaved changes. Discard them?", "Unsaved changes"))
        {
            var editing = Effects.FirstOrDefault(r => r.Id == EditingEffectId) ?? oldValue;
            if (System.Windows.Application.Current?.Dispatcher is { } ui) ui.BeginInvoke(() => SelectEffectInternally(editing));
            else SelectEffectInternally(editing);
            return;
        }
        LoadEffectForm(newValue.Row);
    }

    private void SelectEffectInternally(ActiveRowItem? item)
    {
        _selectingEffect = true;
        try { SelectedEffect = item; }
        finally { _selectingEffect = false; }
    }

    private void LoadEffects()
    {
        Effects.Clear();
        if (_services.Db != null && Db.GetActiveSkill(ModId) is { } a)
            foreach (var r in a.Effects) Effects.Add(ToItem(r));
        _nextEffectId = _services.Db == null ? 0 : Db.NextActiveEffectId(ModId);
        OnPropertyChanged(nameof(EffectFormTitle));
        SelectEffectInternally(EditingEffectId is long e ? Effects.FirstOrDefault(r => r.Id == e) : null);
    }

    private ActiveRowItem ToItem(ActiveSkillRow r)
    {
        string Name(CodeList? list, long id) => list?.Find(id)?.Name ?? "(unknown)";
        var sub = r.SubTargetTypeSetId is long s ? $"{s} – {SubTargets.Describe(s)}" : "NULL";
        return new ActiveRowItem(r, r.EfficacyType == PatchDb.Transformation ? TransformationLabel(r) : $"{r.EfficacyType} – {Name(Efficacies, r.EfficacyType)}", $"{r.TargetType} – {Name(Targets, r.TargetType)}",
            sub, $"{r.CalcOption} – {Name(CalcOptions, r.CalcOption)}");
    }

    private string? _savedEffect;

    private string EffectSnapshot() => string.Join("|", EfficacyId, TargetId, SubTargetId, CalcOptionId, EffVal1Text.Trim(), EffVal2Text.Trim(),
        EffVal3Text.Trim(), EfficacyValuesText.Trim(), ThumbText.Trim(), SeText.Trim());

    public bool HasUnsavedEffectChanges => EditingEffectId != null && _savedEffect != null && _savedEffect != EffectSnapshot();

    private void LoadEffectForm(ActiveSkillRow r)
    {
        EditingEffectId = r.Id;
        _fillingEffect = true;
        try { EfficacyId = r.EfficacyType; }
        finally { _fillingEffect = false; }
        TargetId = r.TargetType;
        SubTargetId = r.SubTargetTypeSetId;
        CalcOptionId = r.CalcOption;
        EffVal1Text = Text(r.EffVal1);
        EffVal2Text = Text(r.EffVal2);
        EffVal3Text = Text(r.EffVal3);
        EfficacyValuesText = r.EfficacyValues ?? "";
        ThumbText = r.ThumbEffectId is long t ? Text(t) : "";
        SeText = r.EffectSeId is long e ? Text(e) : "";
        _savedEffect = EffectSnapshot();
    }

    private void ClearEffectForm()
    {
        SelectEffectInternally(null);
        EditingEffectId = null;
        _savedEffect = null;
        _fillingEffect = true;
        try { EfficacyId = null; }
        finally { _fillingEffect = false; }
        TargetId = DefaultEffectTarget;
        SubTargetId = DefaultEffectSubTarget;
        CalcOptionId = DefaultEffectCalc;
        EffVal1Text = EffVal2Text = EffVal3Text = "0";
        EfficacyValuesText = DefaultEfficacyValues;
        ThumbText = SeText = "";
    }

    public ActiveSkillInput? BuildEffect(out string error)
    {
        var problems = new List<string>();
        long Required(long? v, string name)
        {
            if (v == null) problems.Add($"Choose {name}.");
            return v ?? 0;
        }
        long Number(string text, string name)
        {
            if (long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n;
            problems.Add($"{name} must be a whole number.");
            return 0;
        }
        long? Optional(string text, string name) => string.IsNullOrWhiteSpace(text) ? null : Number(text, name);

        var values = EfficacyValuesText.Trim();
        if (values.Length > 0 && !LeaderValues.IsValidJson(values)) problems.Add("efficacy_values isn't valid JSON (e.g. {} ), or leave it blank for NULL.");
        var input = new ActiveSkillInput
        {
            EfficacyType = Required(EfficacyId, "efficacy_type"), TargetType = Required(TargetId, "target_type"),
            SubTargetTypeSetId = SubTargetId, CalcOption = Required(CalcOptionId, "calc_option"),
            EffVal1 = Number(EffVal1Text, "eff_val1"), EffVal2 = Number(EffVal2Text, "eff_val2"), EffVal3 = Number(EffVal3Text, "eff_val3"),
            EfficacyValues = values.Length == 0 ? null : values,
            ThumbEffectId = Optional(ThumbText, "thumb_effect_id"), EffectSeId = Optional(SeText, "effect_se_id"),
        };
        error = string.Join("\n", problems);
        return problems.Count == 0 ? input : null;
    }

    private bool CanAddEffect() => HasActive;

    [RelayCommand(CanExecute = nameof(CanAddEffect))]
    private void AddEffect()
    {
        var input = BuildEffect(out var error);
        if (input == null) { Show(error, isError: true); return; }
        ActiveSkillRow? added = null;
        if (!Run(() => added = Db.AddActiveEffect(ModId, input), "")) return;
        ClearEffectForm();                                   // V3.2: back to the defaults for the next effect
        LoadEffects();
        Show($"Added effect {added!.Id}.", isError: false);
    }

    [RelayCommand(CanExecute = nameof(IsEditingEffect))]
    private void SaveEffect()
    {
        if (EditingEffectId is not long id) return;
        var input = BuildEffect(out var error);
        if (input == null) { Show(error, isError: true); return; }
        if (Db.IsActiveEffectUnchanged(id, input))
        {
            _savedEffect = EffectSnapshot();
            Show($"No changes to save in effect {id}.", isError: false);
            return;
        }
        if (!Run(() => Db.UpdateActiveEffect(id, input), $"Saved effect {id}.")) return;
        _savedEffect = EffectSnapshot();
        LoadEffects();
    }

    [RelayCommand(CanExecute = nameof(IsEditingEffect))]
    private void DeleteEffect()
    {
        if (EditingEffectId is not long id) return;
        if (!_dialogs.Confirm($"Delete effect {id}?\n(A backup is made first.)", "Delete effect")) return;
        if (!Run(() => Db.DeleteActiveEffect(id), $"Deleted effect {id}.")) return;
        ClearEffectForm();
        LoadEffects();
    }

    [RelayCommand]
    private void ClearEffect()
    {
        if (HasUnsavedEffectChanges && !_dialogs.Confirm($"Effect {EditingEffectId} has unsaved changes. Discard them?", "Unsaved changes")) return;
        ClearEffectForm();
    }

    // ------------------------------------------------------------------ builder / Ctrl+S

    [RelayCommand]
    private void OpenConditionBuilder()
    {
        if (ShowForm) Conditions.OpenBuilder();
    }

    /// <summary>Ctrl+S: the set if it has changes, the transformation if it has changes, then the effect being edited (or added, if filled in).</summary>
    public void SaveAll()
    {
        if (HasUnsavedSetChanges)
        {
            SaveSet();
            if (MessageIsError) return;
        }
        if (!HasActive) return;
        if (HasUnsavedTransformationChanges)
        {
            SaveTransformation();
            if (MessageIsError) return;
        }
        if (IsEditingEffect) SaveEffect();
        else if (EfficacyId != null) AddEffect();
    }

    [RelayCommand]
    private void GoToCardTab() => _goToCardTab();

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
        if (_focused == field || (field == FieldEfficacy && _focused.StartsWith("eff_val", StringComparison.Ordinal))) UpdateDetails();
    }

    private static IReadOnlyList<DetailSection> Note(string text) => [new DetailSection("", text)];

    private void UpdateDetails()
    {
        (string Title, IReadOnlyList<DetailSection> Sections) d = _focused switch
        {
            FieldName => ("Active skill name", Note("active_skill_sets.name – shown in the game.")),
            FieldEffectDescription => ("effect_description", Note("What the active skill does, kept exactly as typed (line breaks included).")),
            FieldConditionDescription => ("condition_description", Note("When it can be used, e.g. \"Can be activated once 7 or more turns have elapsed …\". Kept exactly as typed.")),
            FieldTurn => ("turn", Note("Default 1. Mod 154976 uses 99.")),
            FieldExecLimit => ("exec_limit", Note("How many times it can be used per battle. Default 1.")),
            FieldConditions => ("Active skill conditions", Conditions.Details()),
            FieldUltimate => UltimateDetails(),
            FieldView => ("special_view_id", [
                new DetailSection("", "The active's animation, from the game DB's special_views (like the SA animations). Empty = NULL."),
                new DetailSection("Chosen", SpecialViewId is long v ? Views?.FindItem(v)?.Display ?? $"{v} – (not in the game DB)" : "none (NULL)", true)]),
            FieldCostumeView => ("costume_special_view_id", Note("Default 0 (every official active skill).")),
            FieldBgm => ("bgm_id", Note("Music while it plays, e.g. 473 (mod 154976). Blank = NULL.")),
            FieldTarget => CodeDetails("target_type", Targets, TargetId),
            FieldCalc => CodeDetails("calc_option", CalcOptions, CalcOptionId),
            FieldSubTarget => ("sub_target_type_set_id", [
                new DetailSection("", "Narrows the target (e.g. a category), as on the Leader Skill tab. 0 = no sub-target (official rows and mod 154976); empty = NULL."),
                new DetailSection("Chosen", SubTargetId is long s ? $"{s} – {SubTargets.Describe(s)}" : "NULL", true)]),
            FieldValues => ("efficacy_values", Note("Optional JSON. Official active skills write {}; mod 154976 leaves it NULL. Blank = NULL.")),
            FieldThumb => ("thumb_effect_id", Note("The effect icon, e.g. 5015 (mod 154976). Blank = NULL.")),
            FieldSe => ("effect_se_id", Note("The sound effect, e.g. 44. Blank = NULL.")),
            FieldEfficacy or "eff_val1" or "eff_val2" or "eff_val3" => EfficacyDetails(),
            _ => TransformationDetails() ?? (_focused, []),
        };
        DetailsTitle = d.Title;
        DetailsSections = d.Sections;
    }

    private (string, IReadOnlyList<DetailSection>) UltimateDetails()
    {
        var sections = new List<DetailSection>
        {
            new("", "The active's attack, from ultimate_specials of both DBs (the game's, and your patches DB's such as 449966). " +
                    "Empty = NULL: most official active skills have none."),
        };
        if (UltimateSpecialId is long id)
        {
            var item = Ultimates.FindItem(id);
            sections.Add(new DetailSection(item?.Display ?? $"{id} – (not in either DB)", item?.Summary ?? "", true));
        }
        return ("ultimate_special_id", sections);
    }

    private static (string, IReadOnlyList<DetailSection>) CodeDetails(string field, CodeList? list, long? id)
    {
        if (list == null) return (field, Note("This code list couldn't be loaded."));
        if (id == null) return (field, Note("Pick a code. Type to search, e.g. a number or a word."));
        var e = list.Find(id.Value);
        if (e == null) return ($"{id} – unknown", Note($"{id} isn't in the codes file."));
        var sections = new List<DetailSection>();
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        if (sections.Count == 0) sections.Add(new DetailSection("", "No notes for this code."));
        return (e.Display, sections);
    }

    private (string, IReadOnlyList<DetailSection>) EfficacyDetails()
    {
        if (Efficacies == null) return ("efficacy_type", Note("The efficacy list couldn't be loaded."));
        var e = Efficacy;
        if (e == null) return ("efficacy_type", Note("Same efficacy codes as passives: the value fields relabel themselves for it."));
        var sections = new List<DetailSection>();
        if (e.IsObsolete) sections.Add(new DetailSection("⚠ Obsolete", "Marked unused/obsolete in the codes file."));
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        foreach (var v in e.Values.Where(v => v.Column.StartsWith("eff_value", StringComparison.Ordinal)))
        {
            var column = v.Column.Replace("eff_value", "eff_val");
            sections.Add(new DetailSection(column, v.IsUsed ? v.Text : "not used", column == _focused));
        }
        return (e.Display, sections);
    }
}
