using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>One character the copied card transforms into, with the form ID it will get (suggested, editable, checked).</summary>
public sealed partial class ChainFormRow(CopyFormsViewModel owner, ChainCharacter character, long suggested) : ObservableObject
{
    public ChainCharacter Character { get; } = character;
    public string Label => $"Card {Character.CardId} – {Character.Name} ({(Character.Source == CopySource.Game ? "official" : "mine")})";

    /// <summary>The last suggestion: a form ID still equal to it follows new suggestions (e.g. after the mod ID changed).</summary>
    public long Suggested { get; set; } = suggested;

    [ObservableProperty] public partial string FormIdText { get; set; } = suggested.ToString(CultureInfo.InvariantCulture);
    [ObservableProperty] public partial string Problem { get; set; } = "";

    partial void OnFormIdTextChanged(string value) => owner.CheckIds();
}

/// <summary>
/// V3.3 – when the card being copied transforms (efficacy 103), New mod and Add form ask each time:
/// <b>Copy only this card</b> (its transformation is left out) or <b>Also copy its forms</b> (each character of the
/// chain becomes a form, with a form ID shown here before anything is written).
/// </summary>
public sealed partial class CopyFormsViewModel : ObservableObject
{
    private readonly Func<PatchDb?> _db;
    private long? _rootId;
    private bool _rootIsForm;
    private long? _lastFormOfMod;
    private bool _checking;

    public CopyFormsViewModel(Func<PatchDb?> db) => _db = db;

    /// <summary>The picked card transforms: the choice is shown (and needed).</summary>
    [ObservableProperty] public partial bool SourceTransforms { get; private set; }

    /// <summary>Null until chosen; true = also copy its forms.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnlyThisCard), nameof(IsWithForms))]
    public partial bool? AlsoForms { get; set; }

    public bool IsOnlyThisCard { get => AlsoForms == false; set { if (value) AlsoForms = false; } }
    public bool IsWithForms { get => AlsoForms == true; set { if (value) AlsoForms = true; } }

    public ObservableCollection<ChainFormRow> Forms { get; } = [];

    [ObservableProperty] public partial string Error { get; private set; } = "";

    public string Question => $"This card transforms (into {Forms.Count} form{(Forms.Count == 1 ? "" : "s")}). Copy only this card, or also its forms?";

    partial void OnAlsoFormsChanged(bool? value) => Suggest();

    /// <summary>Reads the picked card's chain (or clears the choice when there's no card / it doesn't transform).</summary>
    public void SetSource(CopySource source, long? cardId)
    {
        Forms.Clear();
        AlsoForms = null;
        Error = "";
        SourceTransforms = false;
        var db = _db();
        if (db == null || cardId is not long card) { OnPropertyChanged(nameof(Question)); return; }
        try
        {
            if (!db.SourceTransforms(source, card)) { OnPropertyChanged(nameof(Question)); return; }
            foreach (var c in db.TransformChain(source, card)) Forms.Add(new ChainFormRow(this, c, 0));
            SourceTransforms = true;
        }
        catch (PatchDbException ex) { Error = ex.Message; SourceTransforms = true; }
        OnPropertyChanged(nameof(Question));
        Suggest();
    }

    /// <summary>The ID the copy itself gets (the new mod, or the form being added) – the forms' IDs are suggested after it.</summary>
    public void SetRoot(long? rootId, bool rootIsForm, long? lastFormOfMod = null)
    {
        (_rootId, _rootIsForm, _lastFormOfMod) = (rootId, rootIsForm, lastFormOfMod);
        Suggest();
    }

    /// <summary>Fills in suggested form IDs; one that was typed over (no longer the last suggestion) is kept.</summary>
    private void Suggest()
    {
        var db = _db();
        if (db == null || AlsoForms != true || _rootId is not long root || Forms.Count == 0) { CheckIds(); return; }
        try
        {
            var ids = db.SuggestChainFormIds(root, _rootIsForm, Forms.Count, _lastFormOfMod);
            _checking = true;
            try
            {
                for (var i = 0; i < Forms.Count; i++)
                {
                    var row = Forms[i];
                    if (row.Suggested == 0 || row.FormIdText.Trim() == row.Suggested.ToString(CultureInfo.InvariantCulture))
                        row.FormIdText = ids[i].ToString(CultureInfo.InvariantCulture);
                    row.Suggested = ids[i];
                }
            }
            finally { _checking = false; }
        }
        catch (PatchDbException ex) { Error = ex.Message; }
        CheckIds();
    }

    /// <summary>Checks every typed form ID (live).</summary>
    public void CheckIds()
    {
        if (_checking) return;
        var db = _db();
        if (db == null || _rootId is not long root) return;
        var chosen = new List<long>();
        foreach (var row in Forms)
        {
            row.Problem = AlsoForms == true ? db.ChainFormIdProblem(root, row.FormIdText, chosen) ?? "" : "";
            if (long.TryParse(row.FormIdText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) chosen.Add(id);
        }
    }

    /// <summary>
    /// What Create passes on: null for "only this card" (or a card that doesn't transform), else the form IDs.
    /// <paramref name="error"/> when the choice hasn't been made or an ID isn't usable.
    /// </summary>
    public IReadOnlyList<long>? FormIds(out string? error)
    {
        error = null;
        if (!SourceTransforms) return null;
        if (Error.Length > 0) { error = Error; return null; }
        if (AlsoForms == null) { error = "This card transforms: choose Copy only this card or Also copy its forms."; return null; }
        if (AlsoForms == false) return null;
        CheckIds();
        if (Forms.FirstOrDefault(f => f.Problem.Length > 0) is { } bad) { error = $"{bad.Label}: {bad.Problem}"; return null; }
        return [.. Forms.Select(f => long.Parse(f.FormIdText.Trim(), CultureInfo.InvariantCulture))];
    }
}
