using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>An entry of the form switcher: the base mod or one of its forms.</summary>
public sealed record FormChoice(long Id, string Label, bool IsBase, bool IsCurrent);

/// <summary>
/// The "+ Add form…" panel (V3.1): the form ID (suggested, editable, checked live like a new mod ID), a display
/// name, which form it transforms from (default: the form shown), and the form's passive set name / description
/// (from the transforming form, editable). Create copies the transforming form's two cards into the form's IDs.
/// </summary>
public sealed partial class AddFormViewModel : ObservableObject
{
    private readonly PatchDb _db;
    private readonly Func<bool> _confirmLeave;
    private readonly Action<FormInfo> _created;
    private readonly Action _cancel;
    private bool _passiveEdited;
    private bool _filling;

    /// <param name="confirmLeave">Asks about unsaved changes in the editor (the new form opens afterwards); true = go ahead.</param>
    public AddFormViewModel(PatchDb db, long modId, long transformsFrom, Func<bool> confirmLeave, Action<FormInfo> created, Action cancel)
    {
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
        FormIdText = db.SuggestFormId(modId).ToString();
        TransformsFromId = transformsFrom;
    }

    public long ModId { get; }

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
        if (!_confirmLeave()) return;

        try
        {
            _created(_db.AddForm(ModId, formId, DisplayName, from, PassiveName, Description));
        }
        catch (PatchDbException ex)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private void Cancel() => _cancel();
}
