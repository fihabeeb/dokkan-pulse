using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

public sealed record ModRow(long ModId, string DisplayName, string PassiveName, int PassiveCount, string CreatedAt, bool IsInDb,
    IReadOnlyList<long>? FormIds = null)
{
    public string Status => IsInDb ? "" : "not in this patches DB";

    /// <summary>"1 form" / "2 forms" (V3), or "" when the mod has none.</summary>
    public string FormsText => FormIds is not { Count: > 0 } ids ? "" : ids.Count == 1 ? "1 form" : $"{ids.Count} forms";

    /// <summary>"Form IDs: 449966, 459966" for the tooltip, or null.</summary>
    public string? FormIdsText => FormIds is { Count: > 0 } ids ? $"Form IDs: {string.Join(", ", ids)}" : null;

    /// <summary>Main text of the row: the display name, or the passive name / mod ID when it's blank.</summary>
    public string Title => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName
                         : !string.IsNullOrWhiteSpace(PassiveName) ? PassiveName
                         : $"Mod {ModId}";
    public string PassiveCountText => PassiveCount == 1 ? "1 passive row" : $"{PassiveCount} passive rows";
}

/// <summary>
/// A mod just made by the New mod form: which tab to open it on, a message to show there, and whether the
/// Super Attacks tab should start the default 12-Ki SA (from scratch).
/// </summary>
public sealed record NewModResult(long ModId, int Tab, string? Message = null, bool StartDefaultSa = false);

/// <summary>The app's mods, with search, and the "New mod" panel.</summary>
public sealed partial class ModsListViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action<long> _open;
    private readonly Action<NewModResult>? _openNew;
    private List<ModRow> _all = [];

    /// <param name="open">Opens a mod (on its default tab).</param>
    /// <param name="openNew">Opens a mod just created, on the tab the way it was started calls for; <paramref name="open"/> when not given.</param>
    public ModsListViewModel(AppServices services, IDialogService dialogs, Action<long> open, Action<NewModResult>? openNew = null)
    {
        _services = services;
        _dialogs = dialogs;
        _open = open;
        _openNew = openNew;
        Notice = services.TakeNotice() ?? "";
        Load();
    }

    /// <summary>A one-off message from opening the DB (the 2.0.1 effect-ID fix).</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = "";

    public bool CanUseDb => _services.Db != null;

    public ObservableCollection<ModRow> Mods { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedCommand))]
    public partial ModRow? SelectedMod { get; set; }

    [ObservableProperty]
    public partial NewModViewModel? NewMod { get; set; }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public void Load()
    {
        _all = [];
        if (_services.Db is { } db)
        {
            try
            {
                foreach (var m in db.Mods)
                {
                    var set = db.GetSet(m.ModId);
                    _all.Add(new ModRow(m.ModId, m.DisplayName, set?.Name ?? "", set == null ? 0 : db.GetPassives(m.ModId).Count,
                        m.CreatedAt, set != null, [.. m.FormList.Select(f => f.FormId)]));
                }
            }
            catch (PatchDbException ex)
            {
                _dialogs.Error(ex.Message);
            }
        }
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = SearchText.Trim();
        Mods.Clear();
        foreach (var m in _all.Where(m => q.Length == 0
                     || m.ModId.ToString().Contains(q, StringComparison.Ordinal)
                     || (m.FormIds ?? []).Any(f => f.ToString().Contains(q, StringComparison.Ordinal))      // a form ID finds its mod
                     || m.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || m.PassiveName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            Mods.Add(m);
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelected))]
    private void OpenSelected()
    {
        if (SelectedMod is { IsInDb: true } m) _open(m.ModId);
        else if (SelectedMod != null) _dialogs.Error($"Mod {SelectedMod.ModId} has no passive_skill_sets row in this patches DB. Is the right DB open?");
    }

    private bool CanOpenSelected() => SelectedMod != null;

    [RelayCommand]
    private void StartNewMod()
    {
        if (_services.Db == null) return;
        NewMod = new NewModViewModel(_services, created =>
        {
            NewMod = null;
            Load();
            if (_openNew != null) _openNew(created);
            else _open(created.ModId);
        }, () => NewMod = null);
    }
}

/// <summary>How a new mod starts (V2.7).</summary>
public enum NewModStart
{
    /// <summary>Copy an official card (game DB).</summary>
    CopyOfficial,
    /// <summary>Copy one of my mods / cards (patches DB).</summary>
    CopyMine,
    /// <summary>TUR / LR from scratch: both cards (V2.2) and the default 12-Ki SA to fill in (V2.5).</summary>
    FromScratch,
    /// <summary>Just the mod and its passive set (V1).</summary>
    PassiveOnly,
}

/// <summary>
/// The "New mod" form: mod ID with a live clash check and a suggested free ID, the names, then how to start:
/// copy an official card, copy one of my cards, from scratch (TUR / LR), or passive only.
/// </summary>
public sealed partial class NewModViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Action<NewModResult> _created;
    private readonly Action _cancel;

    public NewModViewModel(AppServices services, Action<NewModResult> created, Action cancel)
    {
        _services = services;
        _created = created;
        _cancel = cancel;
        CopyForms = new CopyFormsViewModel(() => _services.Db);
        ModIdText = Db.SuggestFreeModId().ToString();
    }

    /// <summary>V3.3: "Copy only this card" / "Also copy its forms", when the card to copy transforms.</summary>
    public CopyFormsViewModel CopyForms { get; }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string ModIdText { get; set; } = "";

    [ObservableProperty]
    public partial string DisplayName { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string PassiveName { get; set; } = "";

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    [ObservableProperty]
    public partial string CheckMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool IdIsOk { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseSuggestedCommand))]
    public partial long? SuggestedId { get; set; }

    [ObservableProperty]
    public partial string Error { get; set; } = "";

    partial void OnModIdTextChanged(string value)
    {
        try
        {
            var check = Db.CheckNewModId(value);
            IdIsOk = check.IsOk;
            SuggestedId = check.SuggestedId;
            CheckMessage = check.IsOk ? $"{check.ModId} is free." : check.Error!;
            CopyForms.SetRoot(check.ModId, rootIsForm: false);
        }
        catch (PatchDbException ex)
        {
            IdIsOk = false;
            SuggestedId = null;
            CheckMessage = ex.Message;
            CopyForms.SetRoot(null, rootIsForm: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSuggestion))]
    private void UseSuggested()
    {
        if (SuggestedId is long id) ModIdText = id.ToString();
    }

    private bool HasSuggestion() => SuggestedId != null;

    // ------------------------------------------------------------------ how to start

    /// <summary>Passive only by default: the V1 behaviour, as before V2.7.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCopyOfficial), nameof(IsCopyMine), nameof(IsCopy), nameof(IsFromScratch), nameof(IsPassiveOnly), nameof(CopyList))]
    public partial NewModStart Start { get; set; } = NewModStart.PassiveOnly;

    public bool IsCopyOfficial { get => Start == NewModStart.CopyOfficial; set { if (value) Start = NewModStart.CopyOfficial; } }
    public bool IsCopyMine { get => Start == NewModStart.CopyMine; set { if (value) Start = NewModStart.CopyMine; } }
    public bool IsFromScratch { get => Start == NewModStart.FromScratch; set { if (value) Start = NewModStart.FromScratch; } }
    public bool IsPassiveOnly { get => Start == NewModStart.PassiveOnly; set { if (value) Start = NewModStart.PassiveOnly; } }
    public bool IsCopy => Start is NewModStart.CopyOfficial or NewModStart.CopyMine;

    partial void OnStartChanged(NewModStart oldValue, NewModStart newValue)
    {
        Error = "";
        // The two copy pickers list different cards: a card picked in one isn't in the other.
        if (oldValue != newValue && (oldValue is NewModStart.CopyOfficial or NewModStart.CopyMine)) SourceCardId = null;
    }

    // ------------------------------------------------------------------ copy

    private LookupList? _official;
    private LookupList? _mine;

    /// <summary>The cards that can be copied for the chosen start: official ones, or mine (read when first needed).</summary>
    public IPickList? CopyList => Start switch
    {
        NewModStart.CopyOfficial => _services.Game == null ? null : _official ??= Db.CopyableCards(CopySource.Game),
        NewModStart.CopyMine => _mine ??= Db.CopyableCards(CopySource.Mine),
        _ => null,
    };

    private CopySource Source => Start == NewModStart.CopyMine ? CopySource.Mine : CopySource.Game;

    /// <summary>The picked card (either card of a pair means the pair).</summary>
    [ObservableProperty] public partial long? SourceCardId { get; set; }

    /// <summary>"LR · Super PHY · cards 1020310 + 1020311" for the picked card.</summary>
    [ObservableProperty] public partial string SourceDetail { get; private set; } = "";

    private string _filledName = "";
    private string _filledDescription = "";

    /// <summary>The source's passive name and description are filled in, unless they were typed by hand.</summary>
    partial void OnSourceCardIdChanged(long? value)
    {
        CopyForms.SetSource(Source, value);
        SourceDetail = "";
        if (value is not long id || CopyList is not LookupList list) return;
        SourceDetail = list.Find(PatchDb.PairBase(id))?.Detail ?? "";
        try
        {
            if (Db.SourcePassiveSet(Source, id) is not { } set) return;
            var name = set.Name ?? "";
            var description = (set.ItemizedDescription ?? "").Replace("\r\n", "\n");
            if (PassiveName.Trim().Length == 0 || PassiveName == _filledName) PassiveName = name;
            if (Description.Trim().Length == 0 || Description == _filledDescription) Description = description;
            _filledName = name;
            _filledDescription = description;
        }
        catch (PatchDbException ex)
        {
            Error = ex.Message;
        }
    }

    // ------------------------------------------------------------------ from scratch (as on the Card tab)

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

    /// <summary>The mod's own card identity's name (V3.2); follows the card name unless typed by hand.</summary>
    [ObservableProperty] public partial string NewIdentityName { get; set; } = "";

    partial void OnNewNameChanged(string? oldValue, string newValue)
    {
        if (NewIdentityName.Trim().Length == 0 || NewIdentityName.Trim() == (oldValue ?? "").Trim()) NewIdentityName = newValue;
    }

    // ------------------------------------------------------------------ create

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void Create()
    {
        if (IdAllocator.ValidateNewModId(ModIdText, out var modId) != null) return;
        Error = "";
        try
        {
            switch (Start)
            {
                case NewModStart.PassiveOnly:
                    Db.CreateMod(modId, DisplayName, PassiveName, Description);
                    _created(new NewModResult(modId, ModEditorViewModel.PassiveTab));
                    break;

                case NewModStart.FromScratch:
                    CreateFromScratch(modId);
                    break;

                default:
                    if (SourceCardId is not long card) { Error = "Choose the card to copy."; return; }
                    var formIds = CopyForms.FormIds(out var formsError);
                    if (formsError != null) { Error = formsError; return; }
                    var summary = Db.CreateModFromCopy(modId, DisplayName, PassiveName, Description, Source, card, formIds);
                    var what = Start == NewModStart.CopyOfficial ? "official card" : "card";
                    _created(new NewModResult(modId, ModEditorViewModel.CardTab, $"Copied {what} {PatchDb.PairBase(card)}: {summary.Text}"));
                    break;
            }
        }
        catch (PatchDbException ex)
        {
            Error = ex.Message;
            OnModIdTextChanged(ModIdText);
        }
    }

    /// <summary>The mod (V1), then both cards (V2.2); opens on the Card tab with the default 12-Ki SA started.</summary>
    private void CreateFromScratch(long modId)
    {
        if (NewElementId is not { } element || !CardDefaults.IsValidElement(element)) { Error = "Choose an element (10–14 Super, 20–24 Extreme)."; return; }
        if (NewCharacterId is not { } character) { Error = "Choose a character."; return; }
        if (NewName.Trim().Length == 0) { Error = "Type the card name."; return; }
        if (NewIdentityName.Trim().Length == 0) { Error = "Type the card identity name."; return; }
        var rarity = NewIsLr ? CardRarity.Lr : CardRarity.Tur;

        Db.CreateMod(modId, DisplayName, PassiveName, Description);
        string message;
        try
        {
            Db.CreateCards(modId, rarity, element, character, NewIdentityName, NewName);
            message = $"Created {(NewIsLr ? "LR" : "TUR")} cards {IdAllocator.BaseCardId(modId)} and {IdAllocator.AwakenedCardId(modId)}. " +
                      "The default 12-Ki SA is ready to fill in on the Super Attacks tab.";
        }
        catch (PatchDbException ex)
        {
            // The mod itself exists now: open it, and say why the cards weren't made.
            message = $"The mod was created, but not its cards: {ex.Message}";
            _created(new NewModResult(modId, ModEditorViewModel.CardTab, message));
            return;
        }
        _created(new NewModResult(modId, ModEditorViewModel.CardTab, message, StartDefaultSa: true));
    }

    private bool CanCreate() => IdAllocator.ValidateNewModId(ModIdText, out _) == null && !string.IsNullOrWhiteSpace(PassiveName);

    [RelayCommand]
    private void Cancel() => _cancel();
}
