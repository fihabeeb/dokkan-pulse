using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>An entry of the form switcher: the base mod or one of its forms.</summary>
public sealed record FormChoice(long Id, string Label, bool IsBase, bool IsCurrent);

/// <summary>How a new form starts (V3.2): the same choices as New mod, with the transforming form first.</summary>
public enum FormStart
{
    /// <summary>The transforming form's two cards and its identity (V3.1).</summary>
    FromTransforming,
    /// <summary>Copy an official card (game DB) into the form's IDs; the leader skill stays the base mod's.</summary>
    CopyOfficial,
    /// <summary>Copy one of my mods / cards (patches DB).</summary>
    CopyMine,
    /// <summary>TUR / LR from scratch, with the default 12-Ki SA started.</summary>
    FromScratch,
}

/// <summary>
/// The "+ Add form…" panel: the form ID (suggested, editable, checked live like a new mod ID), a display
/// name, which form it transforms from (default: the form shown), how it starts (V3.2: from the transforming form,
/// a copy of an official card or one of mine, or from scratch) and the form's passive set name / description
/// (from the transforming form or the copied card, editable). Create writes the form in one save.
/// </summary>
public sealed partial class AddFormViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly PatchDb _db;
    private readonly Func<bool> _confirmLeave;
    private readonly Action<NewModResult> _created;
    private readonly Action _cancel;
    private bool _passiveEdited;
    private bool _filling;

    /// <param name="confirmLeave">Asks about unsaved changes in the editor (the new form opens afterwards); true = go ahead.</param>
    /// <param name="created">Opens the new form (its ID, the Card tab, a summary).</param>
    public AddFormViewModel(AppServices services, long modId, long transformsFrom, Func<bool> confirmLeave, Action<NewModResult> created, Action cancel)
    {
        _services = services;
        var db = services.Db ?? throw new PatchDbException("No patches DB is open.");
        _db = db;
        _confirmLeave = confirmLeave;
        _created = created;
        _cancel = cancel;
        ModId = modId;

        var mod = db.FindOwner(modId)?.Mod ?? throw new PatchDbException($"Mod {modId} isn't in the app's list.");
        var items = new List<PickItem> { new(modId, $"Base – {mod.DisplayName}") };
        items.AddRange(mod.FormList.Select(f => new PickItem(f.FormId, $"Form {f.Order} – {f.DisplayName}")));
        TransformsFromList = new PickItemList(items, "(not this mod or one of its forms)");

        DisplayName = $"Form {mod.FormList.Count + 1}";
        _lastFormOfMod = mod.FormList.LastOrDefault()?.FormId;
        CopyForms = new CopyFormsViewModel(() => _services.Db);
        FormIdText = db.SuggestFormId(modId).ToString();
        TransformsFromId = transformsFrom;
    }

    public long ModId { get; }

    private readonly long? _lastFormOfMod;

    /// <summary>V3.3: "Copy only this card" / "Also copy its forms", when the card to copy transforms.</summary>
    public CopyFormsViewModel CopyForms { get; }

    /// <summary>The base mod and its forms, for "Transforms from".</summary>
    public PickItemList TransformsFromList { get; }

    [ObservableProperty] public partial string FormIdText { get; set; } = "";
    [ObservableProperty] public partial string CheckMessage { get; set; } = "";
    [ObservableProperty] public partial bool IdIsOk { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseSuggestedCommand))]
    public partial long? SuggestedId { get; set; }

    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial long? TransformsFromId { get; set; }
    [ObservableProperty] public partial string PassiveName { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string Error { get; set; } = "";

    partial void OnFormIdTextChanged(string value)
    {
        try
        {
            var check = _db.CheckNewFormId(ModId, value);
            IdIsOk = check.IsOk;
            SuggestedId = check.SuggestedId;
            CheckMessage = check.IsOk ? $"{check.FormId} is free." : check.Error!;
            CopyForms.SetRoot(check.FormId, rootIsForm: true);
        }
        catch (PatchDbException ex)
        {
            IdIsOk = false;
            SuggestedId = null;
            CheckMessage = ex.Message;
        }
    }

    /// <summary>A new transforming form: its passive set's name / description, unless they were typed over.</summary>
    partial void OnTransformsFromIdChanged(long? value)
    {
        if (_passiveEdited || value is not long id) return;
        var set = _db.GetSet(id);
        _filling = true;
        try
        {
            PassiveName = set?.Name ?? "";
            Description = (set?.ItemizedDescription ?? "").Replace("\r\n", "\n");
        }
        finally { _filling = false; }
    }

    partial void OnPassiveNameChanged(string value) { if (!_filling) _passiveEdited = true; }
    partial void OnDescriptionChanged(string value) { if (!_filling) _passiveEdited = true; }

    // ------------------------------------------------------------------ start (V3.2)

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFromTransforming), nameof(IsCopyOfficial), nameof(IsCopyMine), nameof(IsCopy), nameof(IsFromScratch), nameof(CopyList))]
    public partial FormStart Start { get; set; } = FormStart.FromTransforming;

    public bool IsFromTransforming { get => Start == FormStart.FromTransforming; set { if (value) Start = FormStart.FromTransforming; } }
    public bool IsCopyOfficial { get => Start == FormStart.CopyOfficial; set { if (value) Start = FormStart.CopyOfficial; } }
    public bool IsCopyMine { get => Start == FormStart.CopyMine; set { if (value) Start = FormStart.CopyMine; } }
    public bool IsFromScratch { get => Start == FormStart.FromScratch; set { if (value) Start = FormStart.FromScratch; } }
    public bool IsCopy => Start is FormStart.CopyOfficial or FormStart.CopyMine;

    partial void OnStartChanged(FormStart oldValue, FormStart newValue)
    {
        Error = "";
        // The two copy pickers list different cards: a card picked in one isn't in the other.
        if (oldValue != newValue && oldValue is FormStart.CopyOfficial or FormStart.CopyMine) SourceCardId = null;
    }

    private LookupList? _official;
    private LookupList? _mine;

    /// <summary>The cards that can be copied for the chosen start (read when first needed).</summary>
    public IPickList? CopyList => Start switch
    {
        FormStart.CopyOfficial => _services.Game == null ? null : _official ??= _db.CopyableCards(CopySource.Game),
        FormStart.CopyMine => _mine ??= _db.CopyableCards(CopySource.Mine),
        _ => null,
    };

    private CopySource Source => Start == FormStart.CopyMine ? CopySource.Mine : CopySource.Game;

    [ObservableProperty] public partial long? SourceCardId { get; set; }
    [ObservableProperty] public partial string SourceDetail { get; private set; } = "";

    /// <summary>A picked card: its passive set name / description are filled in, unless they were typed over.</summary>
    partial void OnSourceCardIdChanged(long? value)
    {
        CopyForms.SetSource(Source, value);
        SourceDetail = "";
        if (value is not long id || CopyList is not LookupList list) return;
        SourceDetail = list.Find(PatchDb.PairBase(id))?.Detail ?? "";
        if (_passiveEdited) return;
        try
        {
            if (_db.SourcePassiveSet(Source, id) is not { } set) return;
            _filling = true;
            try
            {
                PassiveName = set.Name ?? "";
                Description = (set.ItemizedDescription ?? "").Replace("\r\n", "\n");
            }
            finally { _filling = false; }
        }
        catch (PatchDbException ex) { Error = ex.Message; }
    }

    public IPickList? Characters => _services.Game?.Characters;
    public IPickList? Elements => _services.Codes.Has(CodeKind.Element) ? _services.Codes.Elements : null;

    [ObservableProperty] public partial bool NewIsLr { get; set; }

    public bool NewIsTur
    {
        get => !NewIsLr;
        set => NewIsLr = !value;
    }

    partial void OnNewIsLrChanged(bool value) => OnPropertyChanged(nameof(NewIsTur));

    [ObservableProperty] public partial long? NewElementId { get; set; }
    [ObservableProperty] public partial long? NewCharacterId { get; set; }
    [ObservableProperty] public partial string NewName { get; set; } = "";

    /// <summary>The form's own card identity name; follows the card name unless typed by hand.</summary>
    [ObservableProperty] public partial string NewIdentityName { get; set; } = "";

    partial void OnNewNameChanged(string? oldValue, string newValue)
    {
        if (NewIdentityName.Trim().Length == 0 || NewIdentityName.Trim() == (oldValue ?? "").Trim()) NewIdentityName = newValue;
    }

    [RelayCommand(CanExecute = nameof(CanUseSuggested))]
    private void UseSuggested()
    {
        if (SuggestedId is long id) FormIdText = id.ToString();
    }

    private bool CanUseSuggested() => SuggestedId != null;

    [RelayCommand]
    private void Create()
    {
        Error = "";
        var check = _db.CheckNewFormId(ModId, FormIdText);
        if (!check.IsOk || check.FormId is not long formId) { Error = check.Error ?? "Enter a form ID."; return; }
        if (TransformsFromId is not long from) { Error = "Choose which form it transforms from."; return; }
        if (string.IsNullOrWhiteSpace(PassiveName)) { Error = "Give the form's passive a name."; return; }
        long element = 0, character = 0;
        switch (Start)
        {
            case FormStart.CopyOfficial or FormStart.CopyMine when SourceCardId == null:
                Error = "Choose the card to copy.";
                return;
            case FormStart.CopyOfficial or FormStart.CopyMine when CopyForms.FormIds(out var formsError) is var _ && formsError != null:
                Error = formsError;
                return;
            case FormStart.FromScratch:
                if (NewElementId is not { } el || !CardDefaults.IsValidElement(el)) { Error = "Choose an element (10–14 Super, 20–24 Extreme)."; return; }
                if (NewCharacterId is not { } ch) { Error = "Choose a character."; return; }
                if (NewName.Trim().Length == 0) { Error = "Type the card name."; return; }
                if (NewIdentityName.Trim().Length == 0) { Error = "Type the card identity name."; return; }
                (element, character) = (el, ch);
                break;
        }
        if (!_confirmLeave()) return;

        try
        {
            string Cards(long id) => $"cards {IdAllocator.BaseCardId(id)} and {IdAllocator.AwakenedCardId(id)}";
            switch (Start)
            {
                case FormStart.FromTransforming:
                {
                    var form = _db.AddForm(ModId, formId, DisplayName, from, PassiveName, Description);
                    _created(new NewModResult(form.FormId, ModEditorViewModel.CardTab,
                        $"Created form {form.FormId} \"{form.DisplayName}\": {Cards(form.FormId)} copied from {from}, its own card identity, " +
                        "its own empty passive set, and the default 12-Ki SA started on the Super Attacks tab (fill in its animations and save it).",
                        StartDefaultSa: true));
                    break;
                }
                case FormStart.FromScratch:
                {
                    var form = _db.AddFormFromScratch(ModId, formId, DisplayName, from, PassiveName, Description,
                        NewIsLr ? CardRarity.Lr : CardRarity.Tur, element, character, NewIdentityName, NewName);
                    _created(new NewModResult(form.FormId, ModEditorViewModel.CardTab,
                        $"Created form {form.FormId} \"{form.DisplayName}\": {(NewIsLr ? "LR" : "TUR")} {Cards(form.FormId)} from scratch, its own card identity, " +
                        "its own empty passive set, and the default 12-Ki SA started on the Super Attacks tab.",
                        StartDefaultSa: true));
                    break;
                }
                default:
                {
                    var card = SourceCardId!.Value;
                    var (form, summary) = _db.AddFormFromCopy(ModId, formId, DisplayName, from, PassiveName, Description, Source, card,
                        CopyForms.FormIds(out _));
                    var what = Start == FormStart.CopyOfficial ? "official card" : "card";
                    _created(new NewModResult(form.FormId, ModEditorViewModel.CardTab,
                        $"Created form {form.FormId} \"{form.DisplayName}\" by copying {what} {PatchDb.PairBase(card)}: {summary.Text}"));
                    break;
                }
            }
        }
        catch (PatchDbException ex)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private void Cancel() => _cancel();
}
