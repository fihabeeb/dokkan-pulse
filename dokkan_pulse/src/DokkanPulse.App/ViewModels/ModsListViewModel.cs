using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

public sealed record ModRow(long ModId, string DisplayName, string PassiveName, int PassiveCount, string CreatedAt, bool IsInDb)
{
    public string Status => IsInDb ? "" : "not in this patches DB";

    /// <summary>Main text of the row: the display name, or the passive name / mod ID when it's blank.</summary>
    public string Title => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName
                         : !string.IsNullOrWhiteSpace(PassiveName) ? PassiveName
                         : $"Mod {ModId}";
    public string PassiveCountText => PassiveCount == 1 ? "1 passive row" : $"{PassiveCount} passive rows";
}

/// <summary>The app's mods, with search, and the "New mod" panel.</summary>
public sealed partial class ModsListViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action<long> _open;
    private List<ModRow> _all = [];

    public ModsListViewModel(AppServices services, IDialogService dialogs, Action<long> open)
    {
        _services = services;
        _dialogs = dialogs;
        _open = open;
        Load();
    }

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
                        m.CreatedAt, set != null));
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
        NewMod = new NewModViewModel(_services.Db, created =>
        {
            NewMod = null;
            Load();
            _open(created);
        }, () => NewMod = null);
    }
}

/// <summary>The "New mod" form: mod ID with a live clash check and a suggested free ID.</summary>
public sealed partial class NewModViewModel : ObservableObject
{
    private readonly PatchDb _db;
    private readonly Action<long> _created;
    private readonly Action _cancel;

    public NewModViewModel(PatchDb db, Action<long> created, Action cancel)
    {
        _db = db;
        _created = created;
        _cancel = cancel;
        ModIdText = db.SuggestFreeModId().ToString();
    }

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
            var check = _db.CheckNewModId(value);
            IdIsOk = check.IsOk;
            SuggestedId = check.SuggestedId;
            CheckMessage = check.IsOk ? $"{check.ModId} is free." : check.Error!;
        }
        catch (PatchDbException ex)
        {
            IdIsOk = false;
            SuggestedId = null;
            CheckMessage = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSuggestion))]
    private void UseSuggested()
    {
        if (SuggestedId is long id) ModIdText = id.ToString();
    }

    private bool HasSuggestion() => SuggestedId != null;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void Create()
    {
        if (IdAllocator.ValidateNewModId(ModIdText, out var modId) != null) return;
        try
        {
            _db.CreateMod(modId, DisplayName, PassiveName, Description);
            _created(modId);
        }
        catch (PatchDbException ex)
        {
            Error = ex.Message;
            OnModIdTextChanged(ModIdText);
        }
    }

    private bool CanCreate() => IdAllocator.ValidateNewModId(ModIdText, out _) == null && !string.IsNullOrWhiteSpace(PassiveName);

    [RelayCommand]
    private void Cancel() => _cancel();
}
