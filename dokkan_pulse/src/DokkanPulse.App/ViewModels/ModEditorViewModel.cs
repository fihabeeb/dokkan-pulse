using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;
using DokkanPulse.Core.Templates;

namespace DokkanPulse.App.ViewModels;

/// <summary>A row in the mod's passive table, with codes turned into names.</summary>
public sealed record PassiveRowItem(PassiveRow Row, string Timing, string Effect, string Target, string SubTarget, string Calc, string Conditions)
{
    /// <summary>Makes <see cref="ConditionsTip"/>, the first time it's shown.</summary>
    public Func<string?>? MakeConditionsTip { get; init; }

    /// <summary>The conditions in plain words (category names included), for the table's tooltip; null when none.</summary>
    public string? ConditionsTip => (_tip ??= new Lazy<string?>(() => MakeConditionsTip?.Invoke() is { Length: > 0 } t ? t : null)).Value;
    private Lazy<string?>? _tip;

    public long Id => Row.Id;
}

/// <summary>
/// The main screen: mod details at the top, the passive form with dropdowns in the middle,
/// the details panel beside it, and the mod's passive rows underneath.
/// </summary>
public sealed partial class ModEditorViewModel : ObservableObject
{
    // Field keys used by the view (Tag="…") to tell the details panel what's focused.
    public const string FieldExecTiming = "exec_timing_type";
    public const string FieldEfficacy = "efficacy_type";
    public const string FieldTarget = "target_type";
    public const string FieldCalc = "calc_option";
    public const string FieldConditions = "causality_conditions";
    public const string FieldSubTarget = "sub_target_type_set_id";

    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action _back;
    private readonly Action<NewModResult>? _open;
    private readonly ConditionDescriber _describer;
    private string _focused = FieldEfficacy;

    /// <param name="modId">A mod, or one of its forms (V3): every tab but Leader Skill then shows that form's rows.</param>
    /// <param name="open">Opens another form of the mod (or a new one) on a tab: the form switcher and Add form.</param>
    public ModEditorViewModel(AppServices services, IDialogService dialogs, long modId, Action back, Action<NewModResult>? open = null)
    {
        _services = services;
        _dialogs = dialogs;
        _back = back;
        _open = open;
        ModId = modId;
        _describer = new ConditionDescriber(services, modId);
        SubTargets = new SubTargetPickList(services.Game?.SubTargetSets);

        var owner = Db.FindOwner(modId) ?? throw new PatchDbException($"Mod {modId} isn't in the app's list.");
        Owner = owner;
        var set = Db.GetSet(modId) ?? throw new PatchDbException(
            owner.IsForm ? $"Form {modId} has no passive_skill_sets row in this patches DB." : $"Mod {modId} has no passive_skill_sets row in this patches DB.");
        DisplayName = owner.Form?.DisplayName ?? owner.Mod.DisplayName;
        PassiveName = set.Name ?? "";
        Description = (set.ItemizedDescription ?? "").Replace("\r\n", "\n");
        ModDetailsDirty = false;
        UpdateWindowName();

        LoadRows();
        UpdateDetails();
        Card = new CardEditorViewModel(services, dialogs, modId);
        Categories = new CategoriesEditorViewModel(services, modId, () => SelectedTab = CardTab);
        Leader = new LeaderSkillEditorViewModel(services, dialogs, BaseModId);      // shared by all forms (V3)
        SuperAttacks = new SuperAttacksEditorViewModel(services, dialogs, modId, () => SelectedTab = CardTab);
        Active = new ActiveSkillEditorViewModel(services, dialogs, modId, () => SelectedTab = CardTab);
        // A saved transformation changes the target form's "transforms from": the switcher shows it.
        Active.TransformationChanged = () => { if (Db.FindOwner(ModId) is { } o) Owner = o; };
        // Leader skill created or removed: the Card tab's "not made yet" note follows.
        Leader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LeaderSkillEditorViewModel.HasSet)) Card.RefreshLeaderSkillNote();
        };
        // Cards created or removed on the Card tab: the Categories tab follows.
        Card.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CardEditorViewModel.HasCards)) return;
            Categories.Refresh();
            SuperAttacks.Refresh();
            Active.Refresh();
        };
    }

    /// <summary>The Card tab (both cards of the mod).</summary>
    public CardEditorViewModel Card { get; }

    /// <summary>
    /// A mod just made by the New mod form: shows its tab and message; from scratch, the Super Attacks tab
    /// starts the default 12-Ki SA (V2.5) ready to fill in.
    /// </summary>
    public void ShowNewMod(NewModResult result)
    {
        SelectedTab = result.Tab;
        if (!string.IsNullOrEmpty(result.Message)) Card.ShowMessage(result.Message);
        if (result.StartDefaultSa && SuperAttacks.CanAddDefault) SuperAttacks.AddDefaultSaCommand.Execute(null);
    }

    /// <summary>The Categories tab (both cards' ordered category list).</summary>
    public CategoriesEditorViewModel Categories { get; }

    /// <summary>The Leader Skill tab (leader_skill_sets + leader_skills).</summary>
    public LeaderSkillEditorViewModel Leader { get; }

    public const int CardTab = 0;
    public const int CategoriesTab = 1;
    public const int LeaderTab = 2;
    public const int SuperAttacksTab = 3;
    public const int ActiveTab = 4;
    public const int PassiveTab = 5;

    /// <summary>The Active Skill tab (active_skill_sets, active_skills, card_active_skills).</summary>
    public ActiveSkillEditorViewModel Active { get; }

    /// <summary>The Super Attacks tab (special_sets, specials, card_specials).</summary>
    public SuperAttacksEditorViewModel SuperAttacks { get; }

    /// <summary>The tab showing: Card or Passive. Opens on Passive, as in V1.</summary>
    [ObservableProperty] public partial int SelectedTab { get; set; } = PassiveTab;

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");
    private CodeLibrary Codes => _services.Codes;

    /// <summary>The ID whose rows the tabs show: the mod's, or the selected form's (V3).</summary>
    public long ModId { get; }

    public string Title => Owner.Form is { } f ? $"Mod {BaseModId} · Form {f.Order} ({ModId})" : $"Mod {ModId}";

    // ------------------------------------------------------------------ forms (V3.1)

    /// <summary>The mod (and the form, when one is shown), as in mods.json.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormChoices), nameof(Title))]
    public partial ModOwner Owner { get; private set; }

    /// <summary>The base mod's ID (the mod ID itself when no form is shown).</summary>
    public long BaseModId => Owner.Mod.ModId;

    public bool IsForm => Owner.IsForm;

    /// <summary>The header's save button: the mod's or the form's passive set and name.</summary>
    public string SaveDetailsLabel => IsForm ? "Save form details" : "Save mod details";
    public bool HasForms => Owner.Mod.HasForms;

    /// <summary>The switcher above the tabs: Base · Form 1 · Form 2 … (display name + ID).</summary>
    public IReadOnlyList<FormChoice> FormChoices =>
    [
        new(BaseModId, $"Base – {Owner.Mod.DisplayName} ({BaseModId})", true, !IsForm),
        .. Owner.Mod.FormList.Select(f => new FormChoice(f.FormId, $"Form {f.Order} – {f.DisplayName} ({f.FormId}) ← {FromLabel(f.TransformsFrom)}", false, f.FormId == ModId)),
    ];

    /// <summary>"Base" or "Form 2": what a form transforms from (V3.3), for the switcher.</summary>
    private string FromLabel(long id) =>
        id == ModStore.NoTransformsFrom ? "(nothing – not reachable)" :
        id == BaseModId ? "Base" : Owner.Mod.FindForm(id) is { } f ? $"Form {f.Order}" : id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Shared by all forms …" above the Leader Skill tab, when the mod has forms.</summary>
    public string LeaderSharedNote => !HasForms ? ""
        : IsForm ? $"Shared by all forms: this is the base mod's leader skill (leader_skill_set_id {BaseModId}). Its cards and every form's cards use it, so a change here changes it for all of them."
        : $"Shared by all forms: every form's cards use this leader skill too (leader_skill_set_id {BaseModId}).";

    /// <summary>Shows another form of the mod (or the base), on the same tab, after asking about unsaved changes.</summary>
    [RelayCommand]
    private void ShowForm(FormChoice? choice)
    {
        if (choice == null || choice.Id == ModId || _open == null) return;
        if (!ConfirmLeave()) return;
        _open(new NewModResult(choice.Id, SelectedTab));
    }

    /// <summary>The "+ Add form…" panel, while it's open.</summary>
    [ObservableProperty] public partial AddFormViewModel? NewForm { get; set; }

    [RelayCommand]
    private void StartAddForm()
    {
        try
        {
            NewForm = new AddFormViewModel(_services, BaseModId, ModId, ConfirmLeave, created =>
            {
                NewForm = null;
                _open?.Invoke(created);
            }, () => NewForm = null);
        }
        catch (PatchDbException ex) { _dialogs.Error(ex.Message); }
    }

    /// <summary>Delete mod deletes the base and all its forms (V3.4).</summary>
    public bool CanDeleteMod => true;

    public string DeleteModNote => HasForms ? "Deletes the base and all its forms." : "";

    /// <summary>For the window title: the saved display name (or passive name) and the mod ID.</summary>
    [ObservableProperty] public partial string WindowName { get; private set; } = "";

    private void UpdateWindowName()
    {
        var name = !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim()
                 : !string.IsNullOrWhiteSpace(PassiveName) ? PassiveName.Trim()
                 : "Mod";
        WindowName = $"{name} ({ModId})";
    }

    public CodeList? ExecTimings => Codes.Has(CodeKind.ExecTiming) ? Codes.ExecTimings : null;
    public CodeList? Efficacies => Codes.Has(CodeKind.Efficacy) ? Codes.Efficacies : null;
    public CodeList? Targets => Codes.Has(CodeKind.Target) ? Codes.Targets : null;
    public CodeList? CalcOptions => Codes.Has(CodeKind.CalcOption) ? Codes.CalcOptions : null;

    /// <summary>Sub-target sets from the game DB plus "0 – no sub-target" (same list as the Leader / Active tabs).</summary>
    public SubTargetPickList SubTargets { get; }

    // ------------------------------------------------------------------ mod details

    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial string PassiveName { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial bool ModDetailsDirty { get; set; }

    partial void OnDisplayNameChanged(string value) => ModDetailsDirty = true;
    partial void OnPassiveNameChanged(string value) => ModDetailsDirty = true;
    partial void OnDescriptionChanged(string value) => ModDetailsDirty = true;

    [RelayCommand]
    private void SaveModDetails()
    {
        if (Run(() => Db.UpdateMod(ModId, DisplayName, PassiveName, Description), IsForm ? "Form details saved." : "Mod details saved."))
        {
            ModDetailsDirty = false;
            if (Db.FindOwner(ModId) is { } owner) Owner = owner;      // the switcher shows the new name
            UpdateWindowName();
            LoadRows();
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (ConfirmLeave()) _back();
    }

    /// <summary>Asks about every tab's unsaved changes before leaving the mod or switching form. True = go ahead.</summary>
    public bool ConfirmLeave()
    {
        var what = IsForm ? "form" : "mod";
        if (ModDetailsDirty && !_dialogs.Confirm($"The {what}'s name/description changes aren't saved. Leave anyway?", "Unsaved changes"))
            return false;
        if (!ConfirmDiscardRowChanges()) return false;
        if (Card.HasUnsavedChanges && !_dialogs.Confirm("The cards have unsaved changes (Card tab). Leave anyway?", "Unsaved changes"))
            return false;
        if (Categories.HasUnsavedChanges && !_dialogs.Confirm("The categories have unsaved changes (Categories tab). Leave anyway?", "Unsaved changes"))
            return false;
        if (Leader.HasUnsavedChanges && !_dialogs.Confirm("The leader skill has unsaved changes (Leader Skill tab). Leave anyway?", "Unsaved changes"))
            return false;
        if (Active.HasUnsavedChanges && !_dialogs.Confirm("The active skill has unsaved changes (Active Skill tab). Leave anyway?", "Unsaved changes"))
            return false;
        if (SuperAttacks.HasUnsavedChanges && !_dialogs.Confirm("The Super Attacks have unsaved changes (Super Attacks tab). Leave anyway?", "Unsaved changes"))
            return false;
        return true;
    }

    // ------------------------------------------------------------------ 3.1.0: before an export

    /// <summary>The tabs with changes not saved to the patches DB ("Passive", "Card", …); empty = none.</summary>
    public IReadOnlyList<string> UnsavedTabs()
    {
        var tabs = new List<string>();
        if (ModDetailsDirty) tabs.Add(IsForm ? "Form details" : "Mod details");
        if (HasUnsavedRowChanges) tabs.Add("Passive");
        if (Card.HasUnsavedChanges) tabs.Add("Card");
        if (Categories.HasUnsavedChanges) tabs.Add("Categories");
        if (Leader.HasUnsavedChanges) tabs.Add("Leader Skill");
        if (Active.HasUnsavedChanges) tabs.Add("Active Skill");
        if (SuperAttacks.HasUnsavedChanges) tabs.Add("Super Attacks");
        return tabs;
    }

    /// <summary>
    /// Saves every tab's unsaved changes as its own Save button does (each shows its message, as usual).
    /// True when nothing is left unsaved; false when a save was refused (e.g. a field to fix) – the tab says why.
    /// </summary>
    public bool SaveAllChanges()
    {
        if (ModDetailsDirty) SaveModDetailsCommand.Execute(null);
        if (HasUnsavedRowChanges) SaveChangesCommand.Execute(null);
        if (Card.HasUnsavedChanges) Card.SaveCommand.Execute(null);
        if (Categories.HasUnsavedChanges) Categories.SaveCommand.Execute(null);
        if (Leader.SetDirty) Leader.SaveSetCommand.Execute(null);
        if (Leader.HasUnsavedRowChanges) Leader.SaveChangesCommand.Execute(null);
        if (Active.HasUnsavedSetChanges) Active.SaveSetCommand.Execute(null);
        if (Active.HasUnsavedEffectChanges) Active.SaveEffectCommand.Execute(null);
        if (Active.HasUnsavedTransformationChanges) Active.SaveTransformationCommand.Execute(null);
        if (SuperAttacks.HasUnsavedSaChanges) SuperAttacks.SaveSaCommand.Execute(null);
        if (SuperAttacks.HasUnsavedEffectChanges) SuperAttacks.SaveEffectCommand.Execute(null);
        return UnsavedTabs().Count == 0;
    }

    /// <summary>
    /// Deletes the whole mod after asking (naming the mod and what goes): every row it owns in the V1 and V2
    /// tables, in one save with a backup first, and its mods.json entry. Then back to the mods list.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteMod))]
    private void DeleteMod()
    {
        DeletionPlan plan;
        try { plan = Db.PlanModDeletion(BaseModId); }
        catch (PatchDbException ex) { _dialogs.Error(ex.Message); return; }

        var mod = plan.Mod;
        var name = mod.DisplayName;
        var lines = new List<string>();
        if (mod.HasForms)
        {
            lines.Add($"With its {(mod.FormList.Count == 1 ? "form" : $"{mod.FormList.Count} forms")}:");
            foreach (var o in plan.ByOwner)
                lines.Add(o.ModId == mod.ModId
                    ? $"• Base {o.ModId}: {o.Text}"
                    : $"• Form {mod.FindForm(o.ModId)!.Order} \"{mod.FindForm(o.ModId)!.DisplayName}\" ({o.ModId}): {o.Text}");
            var transformations = plan.Ids.Select(Db.GetTransformation).OfType<Transformation>()
                .Select(t => $"{t.OwnerId} → {(t.TargetId is long target ? target.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"card {t.TargetCardId}")}")
                .ToList();
            if (transformations.Count > 0) lines.Add($"Transformations: {string.Join(", ", transformations)}.");
        }
        lines.AddRange(KeptLines(plan));
        var message = $"Delete mod {mod.ModId} \"{name}\"{(mod.HasForms ? " and all its forms" : "")}?\n\n" +
                      $"This removes {plan.All.Rows.Count} rows{(mod.HasForms ? "" : $": {plan.All.Text}")}, and the mod's entry in the app's list." +
                      (lines.Count > 0 ? "\n\n" + string.Join("\n", lines) : "") +
                      "\n\nThe shared leader skill goes with the base. Rows not owned by this mod and built-in conditions aren't touched. A backup is made first.";
        if (!_dialogs.Confirm(message, "Delete mod")) return;

        try
        {
            Db.DeleteMod(mod.ModId);
        }
        catch (PatchDbException ex)
        {
            _dialogs.Error(ex.Message);
            return;
        }
        _back();
    }

    /// <summary>"Kept: …" and "⚠ …" lines of a delete question.</summary>
    private IEnumerable<string> KeptLines(DeletionPlan plan)
    {
        // 3.0.2: an own condition still used by the base / another form (or anything else that stays) is kept; say by whom.
        if (plan.All.KeptConditions.Count > 0)
        {
            var deleting = plan.All.Rows.ToHashSet();
            var uses = Db.ConditionUses(plan.All.KeptConditions);
            foreach (var id in plan.All.KeptConditions)
                yield return $"Kept: condition {id}, still used by " +
                             $"{Db.DescribeUses(plan.Mod.ModId, uses[id].Where(u => !deleting.Contains((u.Table, u.RowId))))}.";
        }
        foreach (var o in plan.ByOwner.Where(o => o.KeptUltimateSpecial))
            yield return $"Kept: ultimate special {o.ModId}, still used by an active skill that stays.";
        foreach (var w in plan.OutsideReferences) yield return "⚠ " + w;
    }

    /// <summary>Delete form… is for a form (not the base).</summary>
    public bool CanDeleteForm => IsForm;

    /// <summary>
    /// Deletes the form shown after asking (naming it and listing what goes, the transformations pointing to it and the
    /// forms that transformed from it, which are kept). One save with a backup first; then the switcher shows the base.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteForm))]
    private void DeleteForm()
    {
        if (!IsForm || Owner.Form is not { } form) return;
        DeletionPlan plan;
        try { plan = Db.PlanFormDeletion(ModId); }
        catch (PatchDbException ex) { _dialogs.Error(ex.Message); return; }

        var lines = new List<string>
        {
            $"This removes {plan.All.Rows.Count} rows:",
            $"• its own: {plan.ByOwner[0].Text}, and its entry in the app's list;",
        };
        foreach (var t in plan.PointingTransformations) lines.Add($"• {t};");
        foreach (var f in plan.KeptForms)
            lines.Add($"⚠ Form {f.Order} \"{f.DisplayName}\" ({f.FormId}) transforms from it: it's kept, but its \"transforms from\" is cleared, " +
                      "so it can't be reached until another form transforms into it.");
        lines.AddRange(KeptLines(plan));
        var message = $"Delete form {form.Order} \"{form.DisplayName}\" ({form.FormId}) of mod {BaseModId}?\n\n" + string.Join("\n", lines) +
                      "\n\nThe base, the shared leader skill and the other forms' own rows aren't touched. A backup is made first.";
        if (!_dialogs.Confirm(message, "Delete form")) return;
        if (!ConfirmLeave()) return;

        try { Db.DeleteForm(form.FormId); }
        catch (PatchDbException ex) { _dialogs.Error(ex.Message); return; }
        _open?.Invoke(new NewModResult(BaseModId, CardTab, $"Deleted form {form.FormId} \"{form.DisplayName}\"."));
    }

    // ------------------------------------------------------------------ passive form

    /// <summary>The empty form's defaults (2.0.1): timing 1, target 1, calc 2.</summary>
    public const long DefaultExecTiming = 1, DefaultTarget = 1, DefaultCalcOption = 2, DefaultSubTarget = 0;

    [ObservableProperty] public partial long? ExecTimingId { get; set; } = DefaultExecTiming;
    [ObservableProperty] public partial long? EfficacyId { get; set; }
    [ObservableProperty] public partial long? TargetId { get; set; } = DefaultTarget;
    [ObservableProperty] public partial long? CalcOptionId { get; set; } = DefaultCalcOption;
    [ObservableProperty] public partial long? SubTargetId { get; set; } = DefaultSubTarget;
    [ObservableProperty] public partial string EffectIdText { get; set; } = "";
    [ObservableProperty] public partial string TurnText { get; set; } = "1";
    [ObservableProperty] public partial bool IsOnce { get; set; }
    [ObservableProperty] public partial string ProbabilityText { get; set; } = "100";
    [ObservableProperty] public partial string EffValue1Text { get; set; } = "0";
    [ObservableProperty] public partial string EffValue2Text { get; set; } = "0";
    [ObservableProperty] public partial string EffValue3Text { get; set; } = "0";
    [ObservableProperty] public partial string EfficacyValuesText { get; set; } = "{}";
    [ObservableProperty] public partial string ConditionsText { get; set; } = "";

    /// <summary>The passive being edited, or null when the form makes a new row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(FormTitle))]
    [NotifyCanExecuteChangedFor(nameof(SaveChangesCommand), nameof(DeleteCommand))]
    public partial long? EditingId { get; set; }

    public bool IsEditing => EditingId != null;
    public string FormTitle => EditingId is long id ? $"Editing passive {id}" : $"New passive (will be {NextPassiveId})";
    public long NextPassiveId => IdAllocator.NextId(Rows.Select(r => r.Id), ModId);

    partial void OnExecTimingIdChanged(long? value) => FieldChanged(FieldExecTiming);
    partial void OnTargetIdChanged(long? value) => FieldChanged(FieldTarget);
    partial void OnCalcOptionIdChanged(long? value) => FieldChanged(FieldCalc);
    partial void OnSubTargetIdChanged(long? value)
    {
        OnPropertyChanged(nameof(SubTargetText));
        FieldChanged(FieldSubTarget);
    }

    /// <summary>The chosen sub-target set's description, e.g. 329 → "Super Heroes" category (caption under the picker).</summary>
    public string SubTargetText => SubTargetId is long id ? SubTargets.Describe(id) : "";

    partial void OnConditionsTextChanged(string value)
    {
        OnPropertyChanged(nameof(ConditionsPreview));
        FieldChanged(FieldConditions);
    }

    /// <summary>True while a row, a template or the defaults are put into the form: their values stay.</summary>
    private bool _fillingForm;

    partial void OnEfficacyIdChanged(long? oldValue, long? newValue)
    {
        // Changing the effect by hand starts its values afresh (2.0.1).
        if (!_fillingForm && oldValue != newValue)
        {
            EffValue1Text = EffValue2Text = EffValue3Text = "0";
            EfficacyValuesText = "{}";
        }
    }

    partial void OnEfficacyIdChanged(long? value)
    {
        foreach (var name in new[]
                 {
                     nameof(EffValue1Label), nameof(EffValue2Label), nameof(EffValue3Label), nameof(EfficacyValuesLabel),
                     nameof(EffValue1Options), nameof(EffValue2Options), nameof(EffValue3Options),
                     nameof(EffValue1Used), nameof(EffValue2Used), nameof(EffValue3Used), nameof(EfficacyValuesUsed),
                 })
            OnPropertyChanged(name);
        FieldChanged(FieldEfficacy);
    }

    private CodeEntry? Efficacy => EfficacyId is long id ? Efficacies?.Find(id) : null;
    private ValueField? EffField(string column) => Efficacy?.Value(column);

    private string ValueLabel(string column, string fallback) =>
        Efficacy == null ? fallback : EffField(column)?.Label is { } l ? (l.Length == 0 ? "Option" : l) : fallback;

    public string EffValue1Label => ValueLabel("eff_value1", "eff_value1");
    public string EffValue2Label => ValueLabel("eff_value2", "eff_value2");
    public string EffValue3Label => ValueLabel("eff_value3", "eff_value3");
    public string EfficacyValuesLabel => ValueLabel("efficacy_values", "efficacy_values");

    public bool EffValue1Used => EffField("eff_value1")?.IsUsed ?? true;
    public bool EffValue2Used => EffField("eff_value2")?.IsUsed ?? true;
    public bool EffValue3Used => EffField("eff_value3")?.IsUsed ?? true;
    public bool EfficacyValuesUsed => EffField("efficacy_values")?.IsUsed ?? true;

    public IReadOnlyList<CodeOption> EffValue1Options => EffField("eff_value1")?.Options ?? [];
    public IReadOnlyList<CodeOption> EffValue2Options => EffField("eff_value2")?.Options ?? [];
    public IReadOnlyList<CodeOption> EffValue3Options => EffField("eff_value3")?.Options ?? [];

    /// <summary>Picking an option from a value's list fills its box.</summary>
    [RelayCommand] private void PickEffValue1(CodeOption? o) { if (o != null) EffValue1Text = o.Value.ToString(CultureInfo.InvariantCulture); }
    [RelayCommand] private void PickEffValue2(CodeOption? o) { if (o != null) EffValue2Text = o.Value.ToString(CultureInfo.InvariantCulture); }
    [RelayCommand] private void PickEffValue3(CodeOption? o) { if (o != null) EffValue3Text = o.Value.ToString(CultureInfo.InvariantCulture); }

    // ------------------------------------------------------------------ conditions

    /// <summary>
    /// New conditions used in <see cref="ConditionsText"/> as new1, new2 … They're created
    /// (as skill_causalities rows with the mod's next condition IDs) when the passive is saved.
    /// </summary>
    private List<CausalityInput> _newConditions = [];

    public IReadOnlyList<CausalityInput> NewConditions => _newConditions;

    private void SetNewConditions(IEnumerable<CausalityInput> conditions)
    {
        _newConditions = [.. conditions];
        OnPropertyChanged(nameof(NewConditions));
        OnPropertyChanged(nameof(ConditionsPreview));
        FieldChanged(FieldConditions);
    }

    /// <summary>Opens the condition builder on the form's conditions; using its result fills the form.</summary>
    [RelayCommand]
    private void OpenConditionBuilder()
    {
        var builder = new ConditionBuilderViewModel(_services, ModId, ConditionsText, _newConditions);
        if (!_dialogs.ShowConditionBuilder(builder) || builder.Result is not { } result) return;
        _newConditions = [.. result.NewConditions];      // before the text, so the preview sees both
        ConditionsText = result.Text;
        SetNewConditions(result.NewConditions);
    }

    /// <summary>
    /// The form's conditions, with the new ones still used numbered in order (new1 first),
    /// or a ConditionFormatException explaining what's wrong.
    /// </summary>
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

    /// <summary>What will be saved, with new conditions shown as the IDs they'll get, or what's wrong.</summary>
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
            catch (ConditionFormatException ex)
            {
                return "⚠ " + ex.Message;
            }
        }
    }

    // ------------------------------------------------------------------ rows

    /// <summary>All the mod's passive rows.</summary>
    public ObservableCollection<PassiveRowItem> Rows { get; } = [];

    /// <summary>The rows the table shows: those matching <see cref="RowFilter"/> (all when it's blank).</summary>
    public ObservableCollection<PassiveRowItem> ShownRows { get; } = [];

    /// <summary>Search box above the table: ID, efficacy (number or name), timing, target or condition IDs.</summary>
    [ObservableProperty]
    public partial string RowFilter { get; set; } = "";

    partial void OnRowFilterChanged(string value) => ApplyFilter();

    public bool IsFiltering => RowFilter.Trim().Length > 0;

    /// <summary>The search hides every row (shows a hint above the empty table).</summary>
    public bool NoRowsMatch => IsFiltering && ShownRows.Count == 0 && Rows.Count > 0;

    /// <summary>"(5)", or "(2 of 5 rows)" while filtering.</summary>
    public string RowCountText => IsFiltering ? $"({ShownRows.Count} of {Rows.Count} rows)" : $"({Rows.Count})";

    /// <summary>
    /// Refills the table from <see cref="Rows"/>. Never changes which row is edited: a hidden edited row
    /// stays in the form, and is selected again when the filter shows it.
    /// </summary>
    private void ApplyFilter()
    {
        ShownRows.Clear();
        foreach (var r in Rows.Where(r => RowMatches(r, RowFilter))) ShownRows.Add(r);
        OnPropertyChanged(nameof(RowCountText));
        OnPropertyChanged(nameof(IsFiltering));
        OnPropertyChanged(nameof(NoRowsMatch));
        SelectInternally(EditingId is long id ? ShownRows.FirstOrDefault(r => r.Id == id) : null);
    }

    /// <summary>
    /// True when every word of the query matches the row. A number matches part of the row's ID, or
    /// its efficacy / timing / target / calc code, its sub-target set, or one of its condition IDs. Words match the code
    /// names (any case) or the conditions text.
    /// </summary>
    public static bool RowMatches(PassiveRowItem row, string? query)
    {
        foreach (var word in (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool ok;
            if (long.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                var p = row.Row;
                ok = row.Id.ToString(CultureInfo.InvariantCulture).Contains(word, StringComparison.Ordinal) ||
                     p.EfficacyType == n || p.ExecTimingType == n || p.TargetType == n || p.CalcOption == n ||
                     p.SubTargetTypeSetId == n ||
                     ConditionIds(row).Contains(n);
            }
            else
            {
                ok = new[] { row.Effect, row.Timing, row.Target, row.SubTarget, row.Calc, row.Conditions }
                    .Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            }
            if (!ok) return false;
        }
        return true;
    }

    private static IEnumerable<long> ConditionIds(PassiveRowItem row) =>
        System.Text.RegularExpressions.Regex.Matches(row.Conditions, "[0-9]+")
            .Select(m => long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1);

    [ObservableProperty]
    public partial PassiveRowItem? SelectedRow { get; set; }

    // Set while the view model itself changes SelectedRow (refreshing the table, undoing a
    // declined row switch), so that doesn't load the form or ask about unsaved changes.
    private bool _selectingInternally;

    partial void OnSelectedRowChanged(PassiveRowItem? oldValue, PassiveRowItem? newValue)
    {
        if (_selectingInternally || newValue == null || newValue.Id == EditingId) return;

        if (!ConfirmDiscardRowChanges())
        {
            // Put the selection back on the row being edited. Deferred, because the grid is
            // still in the middle of pushing the new selection into this property.
            var editing = Rows.FirstOrDefault(r => r.Id == EditingId) ?? oldValue;
            Post(() => SelectInternally(editing));
            return;
        }
        LoadForm(newValue.Row);
    }

    private void SelectInternally(PassiveRowItem? item)
    {
        _selectingInternally = true;
        try { SelectedRow = item; }
        finally { _selectingInternally = false; }
    }

    /// <summary>Runs on the UI thread after the current event (immediately when there's no app running, e.g. tests).</summary>
    private static void Post(Action action)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } ui) ui.BeginInvoke(action);
        else action();
    }

    /// <summary>Refreshes the table. Keeps the edited row selected but never reloads the form, so unsaved edits survive.</summary>
    private void LoadRows()
    {
        Rows.Clear();
        foreach (var p in Db.GetPassives(ModId)) Rows.Add(ToItem(p));
        OnPropertyChanged(nameof(NextPassiveId));
        OnPropertyChanged(nameof(FormTitle));
        ApplyFilter();      // also keeps the edited row selected (when it's shown)
    }

    // ------------------------------------------------------------------ unsaved row changes

    /// <summary>The form's values when the edited row was loaded or last saved.</summary>
    private FormSnapshot? _savedForm;

    private sealed record FormSnapshot(
        long? ExecTiming, long? Efficacy, long? Target, long? Calc, long? SubTarget, string EffectId, string Turn,
        bool IsOnce, string Probability, string V1, string V2, string V3, string Values, string Conditions, string NewConditions);

    private FormSnapshot CurrentForm() => new(
        ExecTimingId, EfficacyId, TargetId, CalcOptionId, SubTargetId, EffectIdText.Trim(), TurnText.Trim(),
        IsOnce, ProbabilityText.Trim(), EffValue1Text.Trim(), EffValue2Text.Trim(), EffValue3Text.Trim(),
        EfficacyValuesText.Trim(), ConditionsText.Trim(), string.Join(";", _newConditions));

    /// <summary>True when a row is being edited and the form differs from what's saved.</summary>
    public bool HasUnsavedRowChanges => EditingId != null && _savedForm != null && _savedForm != CurrentForm();

    /// <summary>Asks before throwing away unsaved edits to the row. True = go ahead.</summary>
    private bool ConfirmDiscardRowChanges() =>
        !HasUnsavedRowChanges ||
        _dialogs.Confirm($"Passive {EditingId} has unsaved changes. Discard them?", "Unsaved changes");

    private PassiveRowItem ToItem(PassiveRow p)
    {
        string Name(CodeList? list, long id) => list?.Find(id)?.Name ?? $"{id} (unknown)";
        string conditions;
        try
        {
            var node = ConditionExpression.FromColumnValue(p.CausalityConditions);
            conditions = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException)
        {
            conditions = "⚠ " + p.CausalityConditions;
        }
        return new PassiveRowItem(p, $"{p.ExecTimingType} – {Name(ExecTimings, p.ExecTimingType)}",
            $"{p.EfficacyType} – {Name(Efficacies, p.EfficacyType)}", $"{p.TargetType} – {Name(Targets, p.TargetType)}",
            $"{p.SubTargetTypeSetId} – {SubTargets.Describe(p.SubTargetTypeSetId)}",
            $"{p.CalcOption} – {Name(CalcOptions, p.CalcOption)}", conditions)
        { MakeConditionsTip = () => _describer.DescribeColumn(p.CausalityConditions) };
    }

    private void LoadForm(PassiveRow p)
    {
        _fillingForm = true;
        try { FillForm(p); }
        finally { _fillingForm = false; }
        LoadConditions(p);
        _savedForm = CurrentForm();
    }

    private void FillForm(PassiveRow p)
    {
        EditingId = p.Id;
        ExecTimingId = p.ExecTimingType;
        EfficacyId = p.EfficacyType;
        TargetId = p.TargetType;
        CalcOptionId = p.CalcOption;
        SubTargetId = p.SubTargetTypeSetId;
        EffectIdText = EffectIdShown(p.PassiveSkillEffectId);
        TurnText = p.Turn.ToString(CultureInfo.InvariantCulture);
        IsOnce = p.IsOnce;
        ProbabilityText = p.Probability.ToString(CultureInfo.InvariantCulture);
        EffValue1Text = p.EffValue1.ToString(CultureInfo.InvariantCulture);
        EffValue2Text = p.EffValue2.ToString(CultureInfo.InvariantCulture);
        EffValue3Text = p.EffValue3.ToString(CultureInfo.InvariantCulture);
        EfficacyValuesText = p.EfficacyValues ?? "{}";
    }

    /// <summary>passive_skill_effect_id in the form: none (NULL, or an old 0) is an empty box.</summary>
    private static string EffectIdShown(long? id) => id is null or 0 ? "" : id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The row's saved conditions into the form (real IDs; no new ones pending).</summary>
    private void LoadConditions(PassiveRow p)
    {
        _newConditions = [];
        try
        {
            var node = ConditionExpression.FromColumnValue(p.CausalityConditions);
            ConditionsText = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException)
        {
            ConditionsText = p.CausalityConditions ?? "";      // broken JSON: shown as-is to fix by hand
        }
        SetNewConditions([]);
    }

    // ------------------------------------------------------------------ actions

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    /// <summary>Builds the row from the form, or explains what's missing.</summary>
    public PassiveInput? BuildInput(out string error) => BuildInput(out error, out _);

    /// <summary>Builds the row and the new conditions it creates (new1 = -1 …), or explains what's missing.</summary>
    public PassiveInput? BuildInput(out string error, out IReadOnlyList<CausalityInput> newConditions)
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

        var input = new PassiveInput
        {
            ExecTimingType = Required(ExecTimingId, "exec_timing_type"),
            EfficacyType = Required(EfficacyId, "efficacy_type"),
            TargetType = Required(TargetId, "target_type"),
            CalcOption = Required(CalcOptionId, "calc_option"),
            SubTargetTypeSetId = Required(SubTargetId, "sub_target_type_set_id (0 = no sub-target)"),
            // 0 / empty = no intro effect = NULL (PassiveInput turns 0 into null)
            PassiveSkillEffectId = string.IsNullOrWhiteSpace(EffectIdText) ? null : Number(EffectIdText, "passive_skill_effect_id"),
            Turn = Number(TurnText, "turn"),
            IsOnce = IsOnce,
            Probability = Number(ProbabilityText, "probability"),
            EffValue1 = Number(EffValue1Text, "eff_value1"),
            EffValue2 = Number(EffValue2Text, "eff_value2"),
            EffValue3 = Number(EffValue3Text, "eff_value3"),
            EfficacyValues = string.IsNullOrWhiteSpace(EfficacyValuesText) ? "{}" : EfficacyValuesText.Trim(),
        };

        if (input.Probability is < 0 or > 100) problems.Add("probability must be 0–100.");
        try { using var _ = JsonDocument.Parse(input.EfficacyValues); }
        catch (JsonException) { problems.Add("efficacy_values isn't valid JSON."); }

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

    [RelayCommand]
    private void AddNew()
    {
        var input = BuildInput(out var error, out var newConditions);
        if (input == null) { Show(error, isError: true); return; }

        PassiveRow? added = null;
        if (Run(() => added = Db.AddPassive(ModId, input, newConditions), ""))
        {
            // 2.0.1: back to the defaults for the next row (Copy to new makes a similar one).
            ResetForm();
            LoadRows();
            Show($"Added passive {added!.Id}.", isError: false);
        }
    }

    [RelayCommand(CanExecute = nameof(IsEditing))]
    private void SaveChanges()
    {
        if (EditingId is not long id) return;
        var input = BuildInput(out var error, out var newConditions);
        if (input == null) { Show(error, isError: true); return; }

        if (newConditions.Count == 0 && Db.IsUnchanged(id, input))
        {
            _savedForm = CurrentForm();     // e.g. "05" typed over "5": same row, nothing to discard
            Show($"No changes to save in passive {id}.", isError: false);
            return;
        }
        PassiveRow? saved = null;
        if (Run(() => saved = Db.UpdatePassive(id, input, newConditions), $"Saved passive {id}."))
        {
            LoadConditions(saved!);
            _savedForm = CurrentForm();
            LoadRows();
        }
    }

    /// <summary>Ctrl+S: save changes when editing a row, add the row when making a new one.</summary>
    public void SaveOrAdd()
    {
        if (IsEditing) SaveChanges();
        else AddNew();
    }

    [RelayCommand(CanExecute = nameof(IsEditing))]
    private void Delete()
    {
        if (EditingId is not long id) return;
        if (!_dialogs.Confirm($"Delete passive {id} and its passive_skill_set_relations row?\n(A backup is made first.)", "Delete passive"))
            return;
        if (Run(() => Db.DeletePassive(id), $"Deleted passive {id}."))
        {
            EditingId = null;
            SelectedRow = null;
            LoadRows();
        }
    }

    /// <summary>Back to a "new passive" form with the defaults.</summary>
    [RelayCommand]
    private void Clear()
    {
        if (!ConfirmDiscardRowChanges()) return;
        ResetForm();
        Message = "";
    }

    /// <summary>The new-passive form with the defaults: timing 1, target 1, calc 2, chance 100, values 0, no conditions.</summary>
    private void ResetForm()
    {
        SelectInternally(null);
        EditingId = null;
        _fillingForm = true;
        try { EfficacyId = null; }
        finally { _fillingForm = false; }
        ExecTimingId = DefaultExecTiming;
        TargetId = DefaultTarget;
        CalcOptionId = DefaultCalcOption;
        SubTargetId = DefaultSubTarget;
        EffectIdText = "";
        TurnText = "1";
        IsOnce = false;
        ProbabilityText = "100";
        EffValue1Text = EffValue2Text = EffValue3Text = "0";
        EfficacyValuesText = "{}";
        ConditionsText = "";
        SetNewConditions([]);
    }

    // ------------------------------------------------------------------ templates

    /// <summary>Saves the form's values as a named template (templates.json, not the patches DB).</summary>
    [RelayCommand]
    private void SaveAsTemplate()
    {
        var input = BuildInput(out var error, out var newConditions);
        if (input == null) { Show("Can't save as a template yet:\n" + error, isError: true); return; }

        var suggested = Efficacy?.Name ?? "";
        var name = _dialogs.AskText("Save as template", "Template name (e.g. \"Guard – whole battle\"):", suggested);
        if (name == null) return;
        if (name.Trim().Length == 0) { Show("Give the template a name.", isError: true); return; }

        try
        {
            var store = _services.Templates;
            if (store.Find(name) is { } existing &&
                !_dialogs.Confirm($"There's already a template called \"{existing.Name}\". Replace it?", "Save as template"))
                return;
            var template = PassiveTemplate.FromForm(name, input, newConditions, ModId, Db.FindCondition, SystemClock.Instance.Timestamp());
            store.Save(template);
            Show($"Saved template \"{template.Name}\".", isError: false);
        }
        catch (Exception ex) when (ex is TemplateException or IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, isError: true);
        }
    }

    /// <summary>Opens the templates list; loading one fills the form.</summary>
    [RelayCommand]
    private void LoadTemplate()
    {
        var list = new TemplatesViewModel(_services, _dialogs);
        if (!_dialogs.ShowTemplates(list) || list.Result is not { } template) return;
        LoadTemplate(template);
    }

    /// <summary>
    /// Fills the form from a template (asking first if the edited row has unsaved changes). Nothing is
    /// written until Add / Save changes. The template's own conditions become this mod's new conditions
    /// (or reuse an identical one the mod already has); built-in ones keep their IDs. Codes no longer in
    /// the codes files still load and show as "not in the codes file".
    /// </summary>
    public void LoadTemplate(PassiveTemplate template)
    {
        if (!ConfirmDiscardRowChanges()) return;

        (string Text, IReadOnlyList<CausalityInput> New) conditions;
        try
        {
            conditions = template.ConditionsFor(Db.GetModConditions(ModId));
        }
        catch (Exception ex) when (ex is TemplateException or ConditionFormatException)
        {
            Show($"Template \"{template.Name}\" has unreadable conditions: {ex.Message}", isError: true);
            return;
        }

        ExecTimingId = template.ExecTimingType;
        _fillingForm = true;
        try { EfficacyId = template.EfficacyType; }       // the template's values stay
        finally { _fillingForm = false; }
        TargetId = template.TargetType;
        CalcOptionId = template.CalcOption;
        SubTargetId = template.SubTargetTypeSetId;
        EffectIdText = EffectIdShown(template.PassiveSkillEffectId);
        TurnText = template.Turn.ToString(CultureInfo.InvariantCulture);
        IsOnce = template.IsOnce;
        ProbabilityText = template.Probability.ToString(CultureInfo.InvariantCulture);
        EffValue1Text = template.EffValue1.ToString(CultureInfo.InvariantCulture);
        EffValue2Text = template.EffValue2.ToString(CultureInfo.InvariantCulture);
        EffValue3Text = template.EffValue3.ToString(CultureInfo.InvariantCulture);
        EfficacyValuesText = string.IsNullOrWhiteSpace(template.EfficacyValues) ? "{}" : template.EfficacyValues;
        _newConditions = [.. conditions.New];          // before the text, so the preview sees both
        ConditionsText = conditions.Text;
        SetNewConditions(conditions.New);

        Show($"Loaded template \"{template.Name}\" – click {(IsEditing ? "Save changes" : "Add")} to write it.", isError: false);
    }

    /// <summary>Stop editing the selected row; the form's values stay so they can be added as a new row.</summary>
    [RelayCommand]
    private void NewFromThis()
    {
        SelectedRow = null;
        EditingId = null;
        Show("Form copied – change what you need and click Add.", isError: false);
    }

    private bool Run(Action action, string success)
    {
        try
        {
            action();
            if (success.Length > 0) Show(success, isError: false);
            return true;
        }
        catch (PatchDbException ex)
        {
            Show(ex.Message, isError: true);
            return false;
        }
    }

    private void Show(string message, bool isError)
    {
        Message = message;
        MessageIsError = isError;
    }

    // ------------------------------------------------------------------ details panel

    [ObservableProperty] public partial string DetailsTitle { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<DetailSection> DetailsSections { get; set; } = [];

    /// <summary>Called by the view when a field gets keyboard focus.</summary>
    public void FocusField(string field)
    {
        _focused = field;
        UpdateDetails();
    }

    private void FieldChanged(string field)
    {
        if (_focused == field || (field == FieldEfficacy && _focused.StartsWith("eff", StringComparison.Ordinal)))
            UpdateDetails();
    }

    /// <summary>
    /// After codes were edited on the Codes screen: names in the table, value labels and the details
    /// panel use the new text. The form and any unsaved edits stay as they are.
    /// </summary>
    public void RefreshCodes()
    {
        foreach (var name in new[]
                 {
                     nameof(ExecTimings), nameof(Efficacies), nameof(Targets), nameof(CalcOptions),
                     nameof(EffValue1Label), nameof(EffValue2Label), nameof(EffValue3Label), nameof(EfficacyValuesLabel),
                     nameof(EffValue1Options), nameof(EffValue2Options), nameof(EffValue3Options),
                     nameof(EffValue1Used), nameof(EffValue2Used), nameof(EffValue3Used), nameof(EfficacyValuesUsed),
                     nameof(ConditionsPreview), nameof(SubTargetText),
                 })
            OnPropertyChanged(name);
        LoadRows();
        UpdateDetails();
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
            FieldEfficacy or "eff_value1" or "eff_value2" or "eff_value3" or "efficacy_values" => EfficacyDetails(_focused),
            _ => FieldHelp(_focused),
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
        if (e.IsObsolete) sections.Add(new DetailSection("⚠ Obsolete", "Marked unused/obsolete in the codes file."));
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        if (sections.Count == 0) sections.Add(new DetailSection("", "No notes for this code."));
        return (e.Display, sections);
    }

    private (string, IReadOnlyList<DetailSection>) EfficacyDetails(string focused)
    {
        if (Efficacies == null) return ("efficacy_type", [new DetailSection("", "The efficacy list couldn't be loaded.")]);
        var e = Efficacy;
        if (e == null) return ("efficacy_type", [new DetailSection("", "Pick an efficacy type: the value fields relabel themselves for it.")]);

        var sections = new List<DetailSection>();
        if (e.IsObsolete) sections.Add(new DetailSection("⚠ Obsolete", "Marked unused/obsolete in the codes file."));
        if (e.Description.Length > 0) sections.Add(new DetailSection("Description", e.Description));
        if (e.Notes.Length > 0) sections.Add(new DetailSection("Notes", e.Notes));
        foreach (var v in e.Values)
        {
            var text = v.IsUsed ? v.Text : "not used";
            if (v.Options.Count > 0)
            {
                text = (v.Label.Length > 0 ? v.Label + "\n" : "") + string.Join("\n", v.Options.Select(o => "  " + o.Display));
                sections.Add(new DetailSection(v.Column, text, v.Column == focused,
                    v.Options.Select(o => new DetailRow(o.Value.ToString(), o.Text)).ToList(), v.Label));
            }
            else sections.Add(new DetailSection(v.Column, text, v.Column == focused));
        }
        if (_services.Codes.BattleParamsFor(e.Id) is { } bp)
            sections.Add(new DetailSection("battle_params",
                string.Join("\n", bp.Groups.Select(g =>
                    (g.EffValue is int ev ? $"eff_value{ev}:\n" : "") + string.Join("\n", g.Params.Select(p => $"  {p.Index} = {p.Description}")))),
                Rows: bp.Groups.SelectMany(g =>
                        (g.EffValue is int ev ? new[] { new DetailRow("", $"eff_value{ev}", IsGroup: true) } : Array.Empty<DetailRow>())
                        .Concat(g.Params.Select(p => new DetailRow(p.Index.ToString(), p.Description))))
                    .ToList()));
        return (e.Display, sections);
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
                "Click Builder… to add conditions: new ones, this mod's, or built-in ones from the game.\n" +
                "Or type here: condition IDs joined with & (AND) or | (OR), brackets for groups, e.g. 2122|(1742&1743). " +
                "new1, new2 … are new conditions made in the builder. Pasting the JSON column value works too."),
        };
        if (string.IsNullOrWhiteSpace(ConditionsText)) return ("Conditions", sections);

        try
        {
            var (node, created) = ReadConditions();
            var predicted = _describer.PredictIds(node);
            var lines = node!.Ids().Distinct().Select(id => _describer.Describe(id, created, predicted).Display);
            sections.Add(new DetailSection("Conditions used", string.Join("\n", lines)));
            sections.Add(new DetailSection("Will be saved as", ConditionsPreview));
        }
        catch (ConditionFormatException ex)
        {
            sections.Add(new DetailSection("⚠ Problem", ex.Message, true));
        }
        return ("Conditions", sections);
    }

    private static (string, IReadOnlyList<DetailSection>) FieldHelp(string field) => field switch
    {
        "passive_skill_effect_id" => (field, [new DetailSection("", "For intros; links to passive_skill_effects. Leave blank for NULL.")]),
        "turn" => (field, [new DetailSection("", "How many turns the passive lasts.")]),
        "is_once" => (field, [new DetailSection("", "Ticked = this passive entry activates only once.")]),
        "probability" => (field, [new DetailSection("", "Chance of activating, 0–100.")]),
        _ => (field, []),
    };
}

/// <summary>One block of the details panel.</summary>
/// <summary>
/// One block in the details panel. Text is the plain version; when Rows is set the panel shows
/// Intro and then Rows as a small two-column table (value | meaning) instead of Text.
/// </summary>
public sealed record DetailSection(string Heading, string Text, bool Highlight = false,
    IReadOnlyList<DetailRow>? Rows = null, string Intro = "")
{
    public bool HasRows => Rows is { Count: > 0 };
}

/// <summary>A row of a details table: Key = the value (e.g. "0"), Text = its meaning; IsGroup = a sub-heading row.</summary>
public sealed record DetailRow(string Key, string Text, bool IsGroup = false);
