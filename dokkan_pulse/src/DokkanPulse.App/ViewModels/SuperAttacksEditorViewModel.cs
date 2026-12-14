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

/// <summary>An SA in the list on the left.</summary>
public sealed record SuperAttackItem(long SetId, string Title, string Subtitle);

/// <summary>An effect in the selected SA's table, with codes turned into names.</summary>
public sealed record SpecialRowItem(SpecialRow Row, string Type, string Effect, string Target, string Calc, string Conditions)
{
    /// <summary>Makes <see cref="ConditionsTip"/>, the first time it's shown.</summary>
    public Func<string?>? MakeConditionsTip { get; init; }

    /// <summary>The conditions in plain words (category names included), for the table's tooltip; null when none.</summary>
    public string? ConditionsTip => (_tip ??= new Lazy<string?>(() => MakeConditionsTip?.Invoke() is { Length: > 0 } t ? t : null)).Value;
    private Lazy<string?>? _tip;

    public long Id => Row.Id;
}

/// <summary>
/// The Super Attacks tab: the mod's SAs on the left; the selected one on the right in three parts:
/// the SA (special_sets), its effects (specials, passive codes) and its row on each card (card_specials).
/// </summary>
public sealed partial class SuperAttacksEditorViewModel : ObservableObject
{
    // Field keys (Tag="…") for the details panel.
    public const string FieldName = "special_sets.name";
    public const string FieldDescription = "special_sets.description";
    public const string FieldCausalityDescription = "causality_description";
    public const string FieldIncreaseRate = "increase_rate";
    public const string FieldLvBonus = "lv_bonus";
    public const string FieldAimTarget = "aim_target";
    public const string FieldInactive = "is_inactive";
    public const string FieldStyle = "style";
    public const string FieldEball = "eball_num_start";
    public const string FieldView = "view_id";
    public const string FieldBonus1 = "special_bonus_id1";
    public const string FieldBonus2 = "special_bonus_id2";
    public const string FieldCardConditions = "card_specials.causality_conditions";
    public const string FieldEffectType = "type";
    public const string FieldEfficacy = "efficacy_type";
    public const string FieldTarget = "target_type";
    public const string FieldCalc = "calc_option";
    public const string FieldEffectConditions = "specials.causality_conditions";

    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action _goToCardTab;
    private string _focused = FieldName;

    public SuperAttacksEditorViewModel(AppServices services, IDialogService dialogs, long modId, Action goToCardTab)
    {
        _services = services;
        _dialogs = dialogs;
        _goToCardTab = goToCardTab;
        ModId = modId;
        CardConditions = new ConditionField(services, dialogs, modId);
        EffectConditions = new ConditionField(services, dialogs, modId);
        CardConditions.PropertyChanged += (_, _) => FieldChanged(FieldCardConditions);
        EffectConditions.PropertyChanged += (_, _) => FieldChanged(FieldEffectConditions);
        Bonuses = new NoneOrLookupList(services.Game?.SpecialBonuses, "no bonus", "(not in the game DB's special_bonuses)");
        Load();
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");
    private CodeLibrary Codes => _services.Codes;

    public long ModId { get; }

    // ------------------------------------------------------------------ pick lists

    public IReadOnlyList<string> Styles => SuperAttackDefaults.Styles;
    public IReadOnlyList<string> EffectTypes => SuperAttackDefaults.EffectTypes;
    public IPickList? Views => _services.Game?.SpecialViews;
    public NoneOrLookupList Bonuses { get; }
    public CodeList? Efficacies => Codes.Has(CodeKind.Efficacy) ? Codes.Efficacies : null;
    public CodeList? Targets => Codes.Has(CodeKind.Target) ? Codes.Targets : null;
    public CodeList? CalcOptions => Codes.Has(CodeKind.CalcOption) ? Codes.CalcOptions : null;

    // ------------------------------------------------------------------ state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCards), nameof(CanAddDefault))]
    public partial bool HasCards { get; private set; }

    public bool HasNoCards => !HasCards;

    public ObservableCollection<SuperAttackItem> SuperAttacks { get; } = [];

    /// <summary>No SAs yet (offers the default 12-Ki SA).</summary>
    public bool CanAddDefault => HasCards && SuperAttacks.Count == 0 && !IsDraft;

    [ObservableProperty] public partial SuperAttackItem? SelectedItem { get; set; }

    /// <summary>The SA shown on the right: its set ID, or null for a new (draft) SA or none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSa), nameof(IsSaved), nameof(SaTitle), nameof(EffectsNote))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSaCommand), nameof(AddEffectCommand))]
    public partial long? SetId { get; private set; }

    /// <summary>A new SA being filled in, not saved yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSa), nameof(SaTitle), nameof(CanAddDefault))]
    public partial bool IsDraft { get; private set; }

    public bool HasSa => SetId != null || IsDraft;
    public bool IsSaved => SetId != null;
    public string SaTitle => SetId is long id ? $"Super Attack {id}" : IsDraft ? $"New Super Attack (will be {_nextIds.Set})" : "";
    public string EffectsNote => IsSaved ? "" : "Save the Super Attack first, then add its effects.";

    private (long Set, long Base, long Awakened) _nextIds;
    private SuperAttack? _loaded;

    // ------------------------------------------------------------------ 1. the SA (special_sets)

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string CausalityDescription { get; set; } = "";
    [ObservableProperty] public partial string IncreaseRateText { get; set; } = "";
    [ObservableProperty] public partial string LvBonusText { get; set; } = "";
    [ObservableProperty] public partial string AimTargetText { get; set; } = "0";
    [ObservableProperty] public partial bool IsInactive { get; set; }

    // ------------------------------------------------------------------ 3. on the cards (card_specials)

    [ObservableProperty] public partial string Style { get; set; } = SuperAttackDefaults.Normal;
    [ObservableProperty] public partial string EballText { get; set; } = "12";
    [ObservableProperty] public partial string PriorityText { get; set; } = "0";
    [ObservableProperty] public partial string LvStartText { get; set; } = "0";
    [ObservableProperty] public partial long? BaseViewId { get; set; }
    [ObservableProperty] public partial long? AwakenedViewId { get; set; }
    [ObservableProperty] public partial long? Bonus1Id { get; set; } = 5;
    [ObservableProperty] public partial string Bonus1LvText { get; set; } = "20";
    [ObservableProperty] public partial string BonusView1Text { get; set; } = "0";
    [ObservableProperty] public partial long? Bonus2Id { get; set; } = 0;
    [ObservableProperty] public partial string Bonus2LvText { get; set; } = "0";
    [ObservableProperty] public partial string BonusView2Text { get; set; } = "0";
    [ObservableProperty] public partial string CostumeText { get; set; } = "0";
    [ObservableProperty] public partial string AssetText { get; set; } = "";
    [ObservableProperty] public partial string DetailViewPriorityText { get; set; } = "0";

    public ConditionField CardConditions { get; }

    /// <summary>The 1 card follows the 0 card's view (+1) unless it was changed by hand.</summary>
    partial void OnBaseViewIdChanged(long? oldValue, long? newValue)
    {
        if (newValue is long v && (AwakenedViewId == null || (oldValue is long o && AwakenedViewId == SuperAttackDefaults.AwakenedView(o))))
            AwakenedViewId = SuperAttackDefaults.AwakenedView(v);
        FieldChanged(FieldView);
    }

    partial void OnAwakenedViewIdChanged(long? value) => FieldChanged(FieldView);
    partial void OnBonus1IdChanged(long? value) => FieldChanged(FieldBonus1);
    partial void OnBonus2IdChanged(long? value) => FieldChanged(FieldBonus2);

    // ------------------------------------------------------------------ load / select

    /// <summary>Reads the mod's cards and SAs. Drops unsaved edits.</summary>
    public void Load(long? select = null)
    {
        if (_services.Db == null) { HasCards = false; return; }
        var (c0, c1) = Db.GetCards(ModId);
        HasCards = c0 != null && c1 != null;
        SuperAttacks.Clear();
        foreach (var sa in Db.GetSuperAttacks(ModId)) SuperAttacks.Add(ToItem(sa));
        OnPropertyChanged(nameof(CanAddDefault));
        var item = SuperAttacks.FirstOrDefault(s => s.SetId == select) ?? SuperAttacks.FirstOrDefault();
        ShowSa(item);
    }

    /// <summary>After the Card tab created or removed the cards: reload unless there are unsaved edits.</summary>
    public void Refresh()
    {
        if (!HasUnsavedChanges) Load(SetId);
    }

    private SuperAttackItem ToItem(SuperAttack sa)
    {
        var card = sa.Base ?? sa.Awakened;
        var title = card == null ? sa.Set.Name : $"{card.EballNumStart} Ki · {card.Style} – {sa.Set.Name}";
        var missing = sa.Base == null || sa.Awakened == null ? " · ⚠ missing on a card" : "";
        return new SuperAttackItem(sa.Set.Id, title, $"{sa.Set.Id} · ×{sa.Set.IncreaseRate} · {sa.Effects.Count} effect(s){missing}");
    }

    private bool _selecting;

    partial void OnSelectedItemChanged(SuperAttackItem? oldValue, SuperAttackItem? newValue)
    {
        if (_selecting || newValue == null || newValue.SetId == SetId) return;
        if (!ConfirmDiscard())
        {
            Post(() => SelectInternally(oldValue));
            return;
        }
        ShowSa(newValue);
    }

    private void SelectInternally(SuperAttackItem? item)
    {
        _selecting = true;
        try { SelectedItem = item; }
        finally { _selecting = false; }
    }

    private static void Post(Action action)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } ui) ui.BeginInvoke(action);
        else action();
    }

    private void ShowSa(SuperAttackItem? item)
    {
        IsDraft = false;
        _loaded = item == null ? null : Db.GetSuperAttack(item.SetId);
        SetId = _loaded?.Set.Id;
        SelectInternally(item);
        if (_loaded != null) FillSa(_loaded);
        LoadEffects();
        ClearEffectForm();
        _savedSa = SaSnapshot();
        UpdateDetails();
    }

    private void FillSa(SuperAttack sa)
    {
        Name = sa.Set.Name;
        Description = sa.Set.Description.Replace("\r\n", "\n");
        CausalityDescription = (sa.Set.CausalityDescription ?? "").Replace("\r\n", "\n");
        IncreaseRateText = Text(sa.Set.IncreaseRate);
        LvBonusText = Text(sa.Set.LvBonus);
        AimTargetText = Text(sa.Set.AimTarget);
        IsInactive = sa.Set.IsInactive != 0;

        var c = sa.Base ?? sa.Awakened!;
        Style = c.Style;
        EballText = Text(c.EballNumStart);
        PriorityText = c.Priority is long p ? Text(p) : "";
        LvStartText = Text(c.LvStart);
        _settingViews = true;
        try
        {
            BaseViewId = sa.Base?.ViewId;
            AwakenedViewId = sa.Awakened?.ViewId;
        }
        finally { _settingViews = false; }
        Bonus1Id = c.SpecialBonusId1;
        Bonus1LvText = Text(c.SpecialBonusLv1);
        BonusView1Text = Text(c.BonusViewId1);
        Bonus2Id = c.SpecialBonusId2;
        Bonus2LvText = Text(c.SpecialBonusLv2);
        BonusView2Text = Text(c.BonusViewId2);
        CostumeText = Text(c.CardCostumeConditionId);
        AssetText = c.SpecialAssetId is long a ? Text(a) : "";
        DetailViewPriorityText = Text(c.DetailViewPriority);
        CardConditions.Load(c.CausalityConditions);
    }

    private bool _settingViews;

    private static string Text(long v) => v.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ new SAs

    [RelayCommand]
    private void AddDefaultSa() => StartDraft(SuperAttackDefaults.Normal, 12);

    /// <summary>Another SA: an 18-Ki Hyper (or 6 Ki above the highest) when there are SAs already.</summary>
    [RelayCommand]
    private void AddSa()
    {
        if (SuperAttacks.Count == 0) { StartDraft(SuperAttackDefaults.Normal, 12); return; }
        var highest = Db.GetSuperAttacks(ModId).Select(s => (s.Base ?? s.Awakened)?.EballNumStart ?? 12).DefaultIfEmpty(12).Max();
        StartDraft("Hyper", Math.Max(18, highest + 6));
    }

    private void StartDraft(string style, long eball)
    {
        if (!HasCards) { Show("Create the cards first.", isError: true); return; }
        if (!ConfirmDiscard()) return;
        SelectInternally(null);
        SetId = null;
        _loaded = null;
        IsDraft = true;
        _nextIds = Db.NextSuperAttackIds(ModId);
        Name = Description = CausalityDescription = "";
        IncreaseRateText = LvBonusText = "";
        AimTargetText = "0";
        IsInactive = false;
        Style = style;
        EballText = Text(eball);
        PriorityText = LvStartText = "0";
        _settingViews = true;
        try { BaseViewId = AwakenedViewId = null; }
        finally { _settingViews = false; }
        Bonus1Id = 5;
        Bonus1LvText = "20";
        BonusView1Text = "0";
        Bonus2Id = 0;
        Bonus2LvText = BonusView2Text = "0";
        CostumeText = "0";
        AssetText = "";
        DetailViewPriorityText = "0";
        CardConditions.Set("", []);
        LoadEffects();
        ClearEffectForm();
        _savedSa = null;
        OnPropertyChanged(nameof(SaTitle));
        Show($"Fill in the name, description, multiplier, lv bonus and views, then Save SA (cards {_nextIds.Base} / {_nextIds.Awakened}).", isError: false);
        UpdateDetails();
    }

    // ------------------------------------------------------------------ save / revert / delete the SA

    private string? _savedSa;

    private string SaSnapshot() => string.Join("|", Name, Description, CausalityDescription, IncreaseRateText.Trim(), LvBonusText.Trim(),
        AimTargetText.Trim(), IsInactive, Style, EballText.Trim(), PriorityText.Trim(), LvStartText.Trim(), BaseViewId, AwakenedViewId,
        Bonus1Id, Bonus1LvText.Trim(), BonusView1Text.Trim(), Bonus2Id, Bonus2LvText.Trim(), BonusView2Text.Trim(), CostumeText.Trim(),
        AssetText.Trim(), DetailViewPriorityText.Trim(), CardConditions.Snapshot);

    public bool HasUnsavedSaChanges => IsDraft || (SetId != null && _savedSa != null && _savedSa != SaSnapshot());

    public bool HasUnsavedChanges => HasUnsavedSaChanges || HasUnsavedEffectChanges;

    private bool ConfirmDiscard()
    {
        if (!HasUnsavedChanges) return true;
        var what = IsDraft ? "The new Super Attack isn't saved" : HasUnsavedSaChanges ? $"Super Attack {SetId} has unsaved changes" : $"Effect {EditingEffectId} has unsaved changes";
        return _dialogs.Confirm($"{what}. Discard?", "Unsaved changes");
    }

    /// <summary>The SA's set + card fields from the form, or what's wrong.</summary>
    public (SpecialSetInput Set, CardSpecialInput Cards, IReadOnlyList<CausalityInput> New)? BuildSa(out string error)
    {
        var problems = new List<string>();
        long Number(string text, string name)
        {
            if (long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n;
            problems.Add($"{name} must be a whole number.");
            return 0;
        }
        long? Optional(string text, string name) => string.IsNullOrWhiteSpace(text) ? null : Number(text, name);

        if (string.IsNullOrWhiteSpace(Name)) problems.Add("Give the Super Attack a name.");
        var set = new SpecialSetInput
        {
            Name = Name.Trim(), Description = Description, CausalityDescription = CausalityDescription,
            IncreaseRate = Number(IncreaseRateText, "increase_rate (multiplier)"), LvBonus = Number(LvBonusText, "lv_bonus"),
            AimTarget = Number(AimTargetText, "aim_target"), IsInactive = IsInactive ? 1 : 0,
        };
        if (BaseViewId == null || AwakenedViewId == null) problems.Add("Choose the SA animation (view_id) for both cards.");

        ConditionNode? conditions = null;
        List<CausalityInput> created = [];
        try { (conditions, created) = CardConditions.Read(); }
        catch (ConditionFormatException ex) { problems.Add("Card conditions: " + ex.Message); }

        var cards = new CardSpecialInput
        {
            Style = Style, EballNumStart = Number(EballText, "eball_num_start"), Priority = Number(PriorityText, "priority"),
            LvStart = Number(LvStartText, "lv_start"), BaseViewId = BaseViewId ?? 0, AwakenedViewId = AwakenedViewId ?? 0,
            SpecialBonusId1 = Bonus1Id ?? 0, SpecialBonusLv1 = Number(Bonus1LvText, "special_bonus_lv1"), BonusViewId1 = Number(BonusView1Text, "bonus_view_id1"),
            SpecialBonusId2 = Bonus2Id ?? 0, SpecialBonusLv2 = Number(Bonus2LvText, "special_bonus_lv2"), BonusViewId2 = Number(BonusView2Text, "bonus_view_id2"),
            CardCostumeConditionId = Number(CostumeText, "card_costume_condition_id"), SpecialAssetId = Optional(AssetText, "special_asset_id"),
            DetailViewPriority = Number(DetailViewPriorityText, "detail_view_priority"), Conditions = conditions,
        };
        error = string.Join("\n", problems);
        return problems.Count == 0 ? (set, cards, created) : null;
    }

    [RelayCommand]
    private void SaveSa()
    {
        if (!HasSa) return;
        if (BuildSa(out var error) is not var (set, cards, created)) { Show(error, isError: true); return; }
        if (IsDraft)
        {
            long newId = 0;
            if (!Run(() => newId = Db.AddSuperAttack(ModId, set, cards, created), "")) return;
            Load(newId);
            Show($"Added Super Attack {newId} on both cards. Now add its effects.", isError: false);
            return;
        }
        var written = false;
        var id = SetId!.Value;
        if (!Run(() => written = Db.UpdateSuperAttack(id, set, cards, created), "")) return;
        var effectEdits = HasUnsavedEffectChanges;
        if (!effectEdits) Load(id);
        else { _savedSa = SaSnapshot(); RefreshItems(); }
        Show(written ? $"Saved Super Attack {id}." : $"No changes to save in Super Attack {id}.", isError: false);
    }

    private void RefreshItems()
    {
        var keep = SetId;
        SuperAttacks.Clear();
        foreach (var sa in Db.GetSuperAttacks(ModId)) SuperAttacks.Add(ToItem(sa));
        SelectInternally(SuperAttacks.FirstOrDefault(s => s.SetId == keep));
    }

    [RelayCommand]
    private void RevertSa()
    {
        if (IsDraft) { IsDraft = false; Load(); return; }
        Load(SetId);
    }

    private bool CanDeleteSa() => SetId != null;

    [RelayCommand(CanExecute = nameof(CanDeleteSa))]
    private void DeleteSa()
    {
        if (SetId is not long id || _loaded is not { } sa) return;
        if (!_dialogs.Confirm($"Delete Super Attack {id} \"{sa.Set.Name}\": its special_sets row, its {sa.Effects.Count} effect(s) and its " +
                              "card_specials rows on both cards?\n(The mod's own conditions only they use are removed too. A backup is made first.)",
                "Delete Super Attack"))
            return;
        if (Run(() => Db.DeleteSuperAttack(id), $"Deleted Super Attack {id}.")) LoadKeepMessage();
    }

    private void LoadKeepMessage()
    {
        var (m, e) = (Message, MessageIsError);
        Load();
        Show(m, e);
    }

    // ------------------------------------------------------------------ 2. effects (specials)

    public ObservableCollection<SpecialRowItem> Effects { get; } = [];

    [ObservableProperty] public partial SpecialRowItem? SelectedEffect { get; set; }

    [ObservableProperty] public partial string EffectType { get; set; } = SuperAttackDefaults.NormalEfficacy;
    /// <summary>A new / cleared effect's defaults (V3.2, as on the Passive tab): target 1, calc 2, values 0.</summary>
    public const long DefaultEffectTarget = 1, DefaultEffectCalc = 2;

    [ObservableProperty] public partial long? EfficacyId { get; set; }
    [ObservableProperty] public partial long? TargetId { get; set; } = DefaultEffectTarget;
    [ObservableProperty] public partial long? CalcOptionId { get; set; } = DefaultEffectCalc;
    [ObservableProperty] public partial string TurnText { get; set; } = "1";
    [ObservableProperty] public partial string ProbText { get; set; } = "100";
    [ObservableProperty] public partial string EffValue1Text { get; set; } = "0";
    [ObservableProperty] public partial string EffValue2Text { get; set; } = "0";
    [ObservableProperty] public partial string EffValue3Text { get; set; } = "0";

    public ConditionField EffectConditions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingEffect), nameof(EffectFormTitle))]
    [NotifyCanExecuteChangedFor(nameof(SaveEffectCommand), nameof(DeleteEffectCommand))]
    public partial long? EditingEffectId { get; private set; }

    public bool IsEditingEffect => EditingEffectId != null;
    public string EffectFormTitle => EditingEffectId is long id ? $"Editing effect {id}" : IsSaved ? $"New effect (will be {_nextSpecialId})" : "Effects";

    private long _nextSpecialId;

    partial void OnEfficacyIdChanged(long? value)
    {
        foreach (var n in new[] { nameof(EffValue1Label), nameof(EffValue2Label), nameof(EffValue3Label), nameof(EffValue1Used), nameof(EffValue2Used), nameof(EffValue3Used) })
            OnPropertyChanged(n);
        FieldChanged(FieldEfficacy);
    }

    /// <summary>True while a saved effect or the defaults are put into the form: their values stay.</summary>
    private bool _fillingEffect;

    partial void OnEfficacyIdChanged(long? oldValue, long? newValue)
    {
        // Changing the effect by hand starts its values afresh (V3.2, as on the Passive tab).
        if (!_fillingEffect && oldValue != newValue) EffValue1Text = EffValue2Text = EffValue3Text = "0";
    }

    partial void OnTargetIdChanged(long? value) => FieldChanged(FieldTarget);
    partial void OnCalcOptionIdChanged(long? value) => FieldChanged(FieldCalc);

    private CodeEntry? Efficacy => EfficacyId is long id ? Efficacies?.Find(id) : null;
    private ValueField? EffField(string column) => Efficacy?.Value(column);
    private string ValueLabel(string column) => Efficacy == null ? column : EffField(column)?.Label is { } l ? (l.Length == 0 ? "Option" : l) : column;

    public string EffValue1Label => ValueLabel("eff_value1");
    public string EffValue2Label => ValueLabel("eff_value2");
    public string EffValue3Label => ValueLabel("eff_value3");
    public bool EffValue1Used => EffField("eff_value1")?.IsUsed ?? true;
    public bool EffValue2Used => EffField("eff_value2")?.IsUsed ?? true;
    public bool EffValue3Used => EffField("eff_value3")?.IsUsed ?? true;

    private bool _selectingEffect;

    partial void OnSelectedEffectChanged(SpecialRowItem? oldValue, SpecialRowItem? newValue)
    {
        if (_selectingEffect || newValue == null || newValue.Id == EditingEffectId) return;
        if (HasUnsavedEffectChanges && !_dialogs.Confirm($"Effect {EditingEffectId} has unsaved changes. Discard them?", "Unsaved changes"))
        {
            var editing = Effects.FirstOrDefault(r => r.Id == EditingEffectId) ?? oldValue;
            Post(() => SelectEffectInternally(editing));
            return;
        }
        LoadEffectForm(newValue.Row);
    }

    private void SelectEffectInternally(SpecialRowItem? item)
    {
        _selectingEffect = true;
        try { SelectedEffect = item; }
        finally { _selectingEffect = false; }
    }

    private void LoadEffects()
    {
        Effects.Clear();
        if (SetId is long id && Db.GetSuperAttack(id) is { } sa)
            foreach (var r in sa.Effects) Effects.Add(ToItem(r));
        _nextSpecialId = _services.Db == null ? 0 : Db.NextSpecialId(ModId);
        OnPropertyChanged(nameof(EffectFormTitle));
        OnPropertyChanged(nameof(EffectsNote));
        AddEffectCommand.NotifyCanExecuteChanged();
        SelectEffectInternally(EditingEffectId is long e ? Effects.FirstOrDefault(r => r.Id == e) : null);
    }

    private SpecialRowItem ToItem(SpecialRow r)
    {
        string Name(CodeList? list, long id) => list?.Find(id)?.Name ?? "(unknown)";
        string conditions;
        try
        {
            var node = string.IsNullOrWhiteSpace(r.CausalityConditions) ? null : ConditionExpression.FromColumnValue(r.CausalityConditions);
            conditions = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException) { conditions = "⚠ " + r.CausalityConditions; }
        return new SpecialRowItem(r, r.Type == SuperAttackDefaults.ExtraEfficacy ? "Extra" : "Normal",
            $"{r.EfficacyType} – {Name(Efficacies, r.EfficacyType)}", $"{r.TargetType} – {Name(Targets, r.TargetType)}",
            $"{r.CalcOption} – {Name(CalcOptions, r.CalcOption)}", conditions)
        { MakeConditionsTip = () => (_describer ??= new ConditionDescriber(_services, ModId)).DescribeColumn(r.CausalityConditions) };
    }

    private ConditionDescriber? _describer;

    private string? _savedEffect;

    private string EffectSnapshot() => string.Join("|", EffectType, EfficacyId, TargetId, CalcOptionId, TurnText.Trim(), ProbText.Trim(),
        EffValue1Text.Trim(), EffValue2Text.Trim(), EffValue3Text.Trim(), EffectConditions.Snapshot);

    public bool HasUnsavedEffectChanges => EditingEffectId != null && _savedEffect != null && _savedEffect != EffectSnapshot();

    private void LoadEffectForm(SpecialRow r)
    {
        EditingEffectId = r.Id;
        EffectType = r.Type;
        _fillingEffect = true;
        try { EfficacyId = r.EfficacyType; }
        finally { _fillingEffect = false; }
        TargetId = r.TargetType;
        CalcOptionId = r.CalcOption;
        TurnText = Text(r.Turn);
        ProbText = Text(r.Prob);
        EffValue1Text = Text(r.EffValue1);
        EffValue2Text = Text(r.EffValue2);
        EffValue3Text = Text(r.EffValue3);
        EffectConditions.Load(r.CausalityConditions);
        _savedEffect = EffectSnapshot();
    }

    private void ClearEffectForm()
    {
        SelectEffectInternally(null);
        EditingEffectId = null;
        _savedEffect = null;
        EffectType = SuperAttackDefaults.NormalEfficacy;
        _fillingEffect = true;
        try { EfficacyId = null; }
        finally { _fillingEffect = false; }
        TargetId = DefaultEffectTarget;
        CalcOptionId = DefaultEffectCalc;
        TurnText = "1";
        ProbText = "100";
        EffValue1Text = EffValue2Text = EffValue3Text = "0";
        EffectConditions.Set("", []);
    }

    public SpecialInput? BuildEffect(out string error, out IReadOnlyList<CausalityInput> newConditions)
    {
        newConditions = [];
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

        var input = new SpecialInput
        {
            Type = EffectType, EfficacyType = Required(EfficacyId, "efficacy_type"), TargetType = Required(TargetId, "target_type"),
            CalcOption = Required(CalcOptionId, "calc_option"), Turn = Number(TurnText, "turn"), Prob = Number(ProbText, "prob"),
            EffValue1 = Number(EffValue1Text, "eff_value1"), EffValue2 = Number(EffValue2Text, "eff_value2"), EffValue3 = Number(EffValue3Text, "eff_value3"),
        };
        if (input.Prob is < 0 or > 100) problems.Add("prob must be 0–100.");
        ConditionNode? conditions = null;
        try
        {
            (conditions, var created) = EffectConditions.Read();
            newConditions = created;
        }
        catch (ConditionFormatException ex) { problems.Add("Conditions: " + ex.Message); }

        error = string.Join("\n", problems);
        return problems.Count == 0 ? input with { Conditions = conditions } : null;
    }

    private bool CanAddEffect() => SetId != null;

    [RelayCommand(CanExecute = nameof(CanAddEffect))]
    private void AddEffect()
    {
        if (SetId is not long setId) return;
        var input = BuildEffect(out var error, out var created);
        if (input == null) { Show(error, isError: true); return; }
        SpecialRow? added = null;
        if (!Run(() => added = Db.AddSpecial(setId, input, created), "")) return;
        ClearEffectForm();                                   // V3.2: back to the defaults for the next effect
        LoadEffects();
        RefreshItems();
        Show($"Added effect {added!.Id}.", isError: false);
    }

    [RelayCommand(CanExecute = nameof(IsEditingEffect))]
    private void SaveEffect()
    {
        if (EditingEffectId is not long id) return;
        var input = BuildEffect(out var error, out var created);
        if (input == null) { Show(error, isError: true); return; }
        if (created.Count == 0 && Db.IsSpecialUnchanged(id, input))
        {
            _savedEffect = EffectSnapshot();
            Show($"No changes to save in effect {id}.", isError: false);
            return;
        }
        SpecialRow? saved = null;
        if (!Run(() => saved = Db.UpdateSpecial(id, input, created), $"Saved effect {id}.")) return;
        EffectConditions.Load(saved!.CausalityConditions);
        _savedEffect = EffectSnapshot();
        LoadEffects();
    }

    [RelayCommand(CanExecute = nameof(IsEditingEffect))]
    private void DeleteEffect()
    {
        if (EditingEffectId is not long id) return;
        if (!_dialogs.Confirm($"Delete effect {id}?\n(A backup is made first.)", "Delete effect")) return;
        if (!Run(() => Db.DeleteSpecial(id), $"Deleted effect {id}.")) return;
        ClearEffectForm();
        LoadEffects();
        RefreshItems();
    }

    [RelayCommand]
    private void ClearEffect()
    {
        if (HasUnsavedEffectChanges && !_dialogs.Confirm($"Effect {EditingEffectId} has unsaved changes. Discard them?", "Unsaved changes")) return;
        ClearEffectForm();
    }

    // ------------------------------------------------------------------ builder / Ctrl+S

    [RelayCommand]
    private void OpenCardConditionBuilder() => CardConditions.OpenBuilder();

    [RelayCommand]
    private void OpenEffectConditionBuilder() => EffectConditions.OpenBuilder();

    /// <summary>Ctrl+B: the builder of the conditions field last focused (the effect's by default).</summary>
    public void OpenFocusedBuilder()
    {
        if (_focused == FieldCardConditions) CardConditions.OpenBuilder();
        else if (IsSaved) EffectConditions.OpenBuilder();
    }

    /// <summary>Ctrl+S: the SA if it has changes, then the effect being edited (or added, if filled in).</summary>
    public void SaveAll()
    {
        if (HasUnsavedSaChanges) SaveSa();
        if (!IsSaved || MessageIsError) return;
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
        if (_settingViews && field == FieldView) return;
        if (_focused == field || (field == FieldEfficacy && _focused.StartsWith("eff_value", StringComparison.Ordinal))) UpdateDetails();
    }

    private void UpdateDetails()
    {
        (string Title, IReadOnlyList<DetailSection> Sections) d = _focused switch
        {
            FieldName => ("Super Attack name", [new DetailSection("", "special_sets.name – the SA's name in the game.")]),
            FieldDescription => ("SA description", [new DetailSection("", "special_sets.description – the in-game text, kept exactly as typed (line breaks included).")]),
            FieldCausalityDescription => ("causality_description", [new DetailSection("", "Optional text explaining when the SA activates (e.g. \"Activated when Ki is 18 or more …\"). Blank = NULL.")]),
            FieldIncreaseRate => ("increase_rate", [new DetailSection("", "The SA multiplier: e.g. 200 (12-Ki SA of mod 154976), 300 (its 18-Ki SA).")]),
            FieldLvBonus => ("lv_bonus", [new DetailSection("", "Extra multiplier per SA level, e.g. 5 (12-Ki) or 10 (18-Ki).")]),
            FieldAimTarget => ("aim_target", [new DetailSection("", "Usually 0 (8,045 official sets); 1 on 101.")]),
            FieldInactive => ("is_inactive", [new DetailSection("", "Ticked = the set is inactive. Normally off.")]),
            FieldStyle => ("style", [new DetailSection("", "card_specials.style: Normal (12 Ki), Hyper (18 Ki), Extra, Condition, FullPower. Written to both cards.")]),
            FieldEball => ("eball_num_start", [new DetailSection("", "The Ki needed: 12, 18, 24 … Written to both cards.")]),
            FieldView => ViewDetails(),
            FieldBonus1 => BonusDetails(Bonus1Id, "special_bonus_id1", "Default 5 (Super Attack +30%) at SA lv 20 (special_bonus_lv1)."),
            FieldBonus2 => BonusDetails(Bonus2Id, "special_bonus_id2", "Default 0 = none."),
            FieldCardConditions => ("Card SA conditions", CardConditions.Details()),
            FieldEffectConditions => ("Effect conditions", EffectConditions.Details()),
            FieldEffectType => ("type", [new DetailSection("", "Special::NormalEfficacySpecial (default) or Special::ExtraEfficacySpecial.")]),
            FieldTarget => CodeDetails("target_type", Targets, TargetId),
            FieldCalc => CodeDetails("calc_option", CalcOptions, CalcOptionId),
            FieldEfficacy or "eff_value1" or "eff_value2" or "eff_value3" => EfficacyDetails(),
            _ => (_focused, []),
        };
        DetailsTitle = d.Title;
        DetailsSections = d.Sections;
    }

    private (string, IReadOnlyList<DetailSection>) ViewDetails()
    {
        string Describe(long? id) => id is long v ? Views?.FindItem(v)?.Display ?? $"{v} – (not in the game DB)" : "not chosen";
        return ("view_id (SA animation)",
        [
            new DetailSection("", "From the game DB's special_views (script name, and the card whose cut-in it uses). " +
                                  "The 1 card follows the 0 card's view + 1 unless you change it (most of your mods do this)."),
            new DetailSection("0 card", Describe(BaseViewId), true),
            new DetailSection("1 card", Describe(AwakenedViewId), true),
        ]);
    }

    private (string, IReadOnlyList<DetailSection>) BonusDetails(long? id, string field, string note)
    {
        var sections = new List<DetailSection> { new("", note) };
        if (id is long v && v != 0 && _services.Game?.SpecialBonuses.Find(v) is { } b)
            sections.Add(new DetailSection(b.Label, b.Detail.Length > 0 ? b.Detail : b.Name, true));
        return (field, sections);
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
        if (Efficacies == null) return ("efficacy_type", [new DetailSection("", "The efficacy list couldn't be loaded.")]);
        var e = Efficacy;
        if (e == null) return ("efficacy_type", [new DetailSection("", "Same efficacy codes as passives: the value fields relabel themselves for it.")]);
        var sections = new List<DetailSection>();
        if (e.IsObsolete) sections.Add(new DetailSection("⚠ Obsolete", "Marked unused/obsolete in the codes file."));
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        foreach (var v in e.Values.Where(v => v.Column.StartsWith("eff_value", StringComparison.Ordinal)))
            sections.Add(new DetailSection(v.Column, v.IsUsed ? v.Text : "not used", v.Column == _focused));
        return (e.Display, sections);
    }
}
