using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>
/// V3.3 – the Active Skill tab's Transformation section: which of this mod's forms it transforms into, the turn
/// requirement and the battle params (idx 0–8; the returning card, idx 6, is always this form's awakened card).
/// Saved as the active skill's one efficacy 103 row plus nine own battle_params rows.
/// </summary>
public sealed partial class ActiveSkillEditorViewModel
{
    public const string FieldTransformTarget = "transform_target";
    public const string FieldTransformTurn = "transform_turn";
    public static string FieldBattleParam(int idx) => $"battle_param_{idx}";

    // ------------------------------------------------------------------ pick lists

    /// <summary>This mod's forms (name + ID), and the base when this is a form; never itself.</summary>
    [ObservableProperty] public partial PickItemList? TransformTargets { get; private set; }

    public IPickList? TransformationTypes => _services.Game?.TransformationTypes;
    public IPickList? EffectPacks => _services.Game?.EffectPacks;

    // ------------------------------------------------------------------ the fields

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveTransformationCommand))]
    [NotifyPropertyChangedFor(nameof(TransformationTitle))]
    public partial bool HasTransformation { get; private set; }

    [ObservableProperty] public partial long? TransformTargetId { get; set; }
    [ObservableProperty] public partial string TransformTurnText { get; set; } = "1";
    [ObservableProperty] public partial string MaxTurnsText { get; set; } = "0";
    [ObservableProperty] public partial long? BeginMovieId { get; set; }
    [ObservableProperty] public partial long? EndMovieId { get; set; }
    [ObservableProperty] public partial string EndHpAboveText { get; set; } = "0";
    [ObservableProperty] public partial string EndHpBelowText { get; set; } = "0";
    [ObservableProperty] public partial string EndProbabilityText { get; set; } = "0";
    [ObservableProperty] public partial long? LabelTypeId { get; set; } = 1;
    [ObservableProperty] public partial string BeginBgmText { get; set; } = "0";

    /// <summary>"Returning card 4499661 (this form's awakened card, filled in automatically)".</summary>
    public string ReturningCardText => $"{IdAllocator.AwakenedCardId(ModId)} – this {(IsFormTab ? "form" : "mod")}'s awakened card (filled in automatically)";

    /// <summary>Explains a pre-app transformation (params of another param_no, or missing) that Save turns into own rows.</summary>
    [ObservableProperty] public partial string TransformationNote { get; private set; } = "";

    public string TransformationTitle => HasTransformation ? "Transformation (saved)" : "Transformation (none yet)";
    public string TransformationHint => "Save the active skill first: the transformation is one of its effects.";

    /// <summary>Called after the transformation was saved or removed (the editor refreshes its form switcher).</summary>
    public Action? TransformationChanged { get; set; }

    private bool IsFormTab => _services.Db?.FindOwner(ModId)?.IsForm == true;

    partial void OnTransformTargetIdChanged(long? value) => FieldChanged(FieldTransformTarget);
    partial void OnLabelTypeIdChanged(long? value) => FieldChanged(FieldBattleParam(7));
    partial void OnBeginMovieIdChanged(long? value) => FieldChanged(FieldBattleParam(1));
    partial void OnEndMovieIdChanged(long? value) => FieldChanged(FieldBattleParam(2));

    // ------------------------------------------------------------------ load

    private string? _savedTransformation;

    private void LoadTransformation()
    {
        var db = _services.Db;
        var owner = db?.FindOwner(ModId);
        if (db == null || owner == null) { TransformTargets = null; HasTransformation = false; return; }

        var items = new List<PickItem>();
        if (owner.IsForm) items.Add(new PickItem(owner.Mod.ModId, $"Base – {owner.Mod.DisplayName}"));
        items.AddRange(owner.Mod.FormList.Where(f => f.FormId != ModId).Select(f => new PickItem(f.FormId, $"Form {f.Order} – {f.DisplayName}")));
        TransformTargets = new PickItemList(items, "(not one of this mod's forms)");

        var t = db.GetTransformation(ModId);
        HasTransformation = t != null;
        var p = t?.Params ?? TransformationParams.Defaults;
        TransformTargetId = t?.TargetId;
        TransformTurnText = Text(t?.Turn ?? 1);
        MaxTurnsText = Text(p.MaxTurns);
        BeginMovieId = p.BeginMovie == 0 ? null : p.BeginMovie;
        EndMovieId = p.EndMovie == 0 ? null : p.EndMovie;
        EndHpAboveText = Text(p.EndHpAbove);
        EndHpBelowText = Text(p.EndHpBelow);
        EndProbabilityText = Text(p.EndProbability);
        LabelTypeId = p.LabelType;
        BeginBgmText = Text(p.BeginBgm);
        TransformationNote = t == null || t.OwnParams ? ""
            : t.ParamsFrom.Length == 0
                ? $"Its battle params (param_no {t.ParamNo}) exist in neither DB; the defaults are shown. Save writes this form's own nine rows (param_no {ModId})."
                : $"It uses battle params {t.ParamNo} from the {t.ParamsFrom}. Save writes this form's own nine rows (param_no {ModId}) with these values instead.";
        _savedTransformation = TransformationSnapshot();
        RemoveTransformationCommand.NotifyCanExecuteChanged();
        SaveTransformationCommand.NotifyCanExecuteChanged();
    }

    private string TransformationSnapshot() => string.Join("|", TransformTargetId, TransformTurnText.Trim(), MaxTurnsText.Trim(), BeginMovieId,
        EndMovieId, EndHpAboveText.Trim(), EndHpBelowText.Trim(), EndProbabilityText.Trim(), LabelTypeId, BeginBgmText.Trim());

    /// <summary>The section differs from what's saved (an unsaved new transformation counts once a target is chosen).</summary>
    public bool HasUnsavedTransformationChanges =>
        _savedTransformation != null && _savedTransformation != TransformationSnapshot() && (HasTransformation || TransformTargetId != null);

    // ------------------------------------------------------------------ save / remove

    /// <summary>The section's values, or what's wrong.</summary>
    public (long Target, long Turn, TransformationParams Params)? BuildTransformation(out string error)
    {
        var problems = new List<string>();
        long Number(string text, string name)
        {
            if (long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n;
            problems.Add($"{name} must be a whole number.");
            return 0;
        }
        if (TransformTargetId is not long target) { problems.Add("Choose the form it transforms into."); target = 0; }
        if (LabelTypeId == null) problems.Add("Choose the label type.");
        var p = new TransformationParams
        {
            MaxTurns = Number(MaxTurnsText, "Maximum turns"), BeginMovie = BeginMovieId ?? 0, EndMovie = EndMovieId ?? 0,
            EndHpAbove = Number(EndHpAboveText, "Ends if HP above"), EndHpBelow = Number(EndHpBelowText, "Ends if HP below"),
            EndProbability = Number(EndProbabilityText, "End probability"), LabelType = LabelTypeId ?? 1, BeginBgm = Number(BeginBgmText, "Begin BGM"),
        };
        var turn = Number(TransformTurnText, "Turn requirement");
        error = string.Join("\n", problems);
        return problems.Count == 0 ? (target, turn, p) : null;
    }

    private bool CanSaveTransformation() => HasActive;

    [RelayCommand(CanExecute = nameof(CanSaveTransformation))]
    private void SaveTransformation()
    {
        if (BuildTransformation(out var error) is not var (target, turn, p)) { Show(error, isError: true); return; }
        if (Db.TransformationWarning(ModId, target) is { } warning && !_dialogs.Confirm(warning + "\n\nSave the transformation?", "Transformation"))
            return;
        Transformation? saved = null;
        if (!Run(() => saved = Db.SaveTransformation(ModId, target, turn, p), "")) return;
        LoadTransformation();
        LoadEffects();
        TransformationChanged?.Invoke();
        Show($"Saved the transformation into {target} (active_skills {saved!.Row.Id}, battle_params {ModId} idx 0–8).", isError: false);
    }

    private bool CanRemoveTransformation() => HasTransformation;

    [RelayCommand(CanExecute = nameof(CanRemoveTransformation))]
    private void RemoveTransformation()
    {
        if (!_dialogs.Confirm($"Remove the transformation of {ModId}: its efficacy 103 row and its own nine battle_params rows?\n(A backup is made first.)",
                "Remove transformation"))
            return;
        if (!Run(() => Db.RemoveTransformation(ModId), $"Removed the transformation of {ModId}.")) return;
        var (m, e) = (Message, MessageIsError);
        LoadTransformation();
        LoadEffects();
        Show(m, e);
    }

    // ------------------------------------------------------------------ the 103 row in the effects table

    /// <summary>"Transformation → SSB Gogeta (449966)" for the 103 row.</summary>
    private string TransformationLabel(ActiveSkillRow r)
    {
        var target = r.EffVal1 % 10 == 1 ? r.EffVal1 / 10 : (long?)null;
        var owner = _services.Db?.FindOwner(ModId);
        var name = target is long t && owner != null
            ? t == owner.Mod.ModId ? $"Base – {owner.Mod.DisplayName}" : owner.Mod.FindForm(t)?.DisplayName
            : null;
        return name != null ? $"Transformation → {name} ({target})" : $"Transformation → card {r.EffVal1}";
    }

    // ------------------------------------------------------------------ details panel

    private (string, IReadOnlyList<DetailSection>)? TransformationDetails()
    {
        string? Chosen(IPickList? list, long? id) => id is long v ? list?.FindItem(v)?.Display ?? $"{v} {list?.MissingText}" : null;
        if (_focused == FieldTransformTarget)
            return ("Transforms into (eff_val1)", [
                new DetailSection("", "One of this mod's forms. The 103 row's eff_val1 is that form's awakened card (form ID × 10 + 1). " +
                                      "From a form, the base can be chosen too (a revert-style chain; saving asks first)."),
                new DetailSection("Chosen", Chosen(TransformTargets, TransformTargetId) ?? "(none)", true)]);
        if (_focused == FieldTransformTurn)
            return ("Turn requirement (eff_val2)", Note("Turns before the transformation can be used. Default 1 (100 of 144 official ones; the rest use 0)."));
        for (var i = 0; i < PatchDb.BattleParamCount; i++)
        {
            if (_focused != FieldBattleParam(i)) continue;
            var (title, text) = i switch
            {
                0 => ("Maximum turns (idx 0)", "How many turns the form lasts. 0 = permanent (most official transformations)."),
                1 => ("Begin movie (idx 1)", "effect_packs.id of the movie when it transforms. Empty = 0, none."),
                2 => ("End movie (idx 2)", "effect_packs.id of the movie when it turns back. Empty = 0, none."),
                3 => ("Ends if HP above % (idx 3)", "Turns back when HP is above this %. 0 = off. 0–100."),
                4 => ("Ends if HP below % (idx 4)", "Turns back when HP is below this %. 0 = off. 0–100."),
                5 => ("End probability % (idx 5)", "Chance per turn of turning back. 0 = off. 0–100."),
                6 => ("Returning card (idx 6)", "The card it turns back into: always this form's own awakened card, filled in automatically."),
                7 => ("Label type (idx 7)", "The label shown (transformation_type_names): 1 Transformation, 2 Special Fusion, 3 Fusion …"),
                _ => ("Begin BGM (idx 8)", "Music when it transforms. 0 = none."),
            };
            var sections = new List<DetailSection> { new("", text + $" Saved as battle_params {IdAllocator.IdFor(ModId, i)} (param_no {ModId}).") };
            if (i is 1 or 2) sections.Add(new DetailSection("Chosen", Chosen(EffectPacks, i == 1 ? BeginMovieId : EndMovieId) ?? "0 – none", true));
            if (i == 7) sections.Add(new DetailSection("Chosen", Chosen(TransformationTypes, LabelTypeId) ?? "(none)", true));
            return (title, sections);
        }
        return null;
    }
}
