using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>One category in the mod's ordered list.</summary>
public sealed partial class CategoryEntry(long id, string name, bool official) : ObservableObject
{
    public long Id { get; } = id;
    public string Name { get; } = name;
    public bool IsOfficial { get; } = official;
    public string Display => IsOfficial ? $"{Id} – {Name}" : $"{Id} – (not an official category; kept from before)";

    /// <summary>Position in the list, 1…n (the num written to both cards).</summary>
    [ObservableProperty] public partial int Num { get; set; }
}

/// <summary>
/// The Categories tab: one ordered list of official categories, written to both cards
/// (card_card_categories, num = position, prefix IDs across both cards).
/// </summary>
public sealed partial class CategoriesEditorViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Action _goToCardTab;
    private List<long> _saved = [];

    public CategoriesEditorViewModel(AppServices services, long modId, Action goToCardTab)
    {
        _services = services;
        _goToCardTab = goToCardTab;
        ModId = modId;
        Items.CollectionChanged += (_, _) => Renumber();
        Load();
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");

    public long ModId { get; }

    /// <summary>Official categories from the game DB (picker).</summary>
    public IPickList? Categories => _services.Game?.CardCategories;

    public ObservableCollection<CategoryEntry> Items { get; } = [];

    [ObservableProperty] public partial bool HasCards { get; private set; }
    public bool HasNoCards => !HasCards;
    partial void OnHasCardsChanged(bool value) => OnPropertyChanged(nameof(HasNoCards));

    /// <summary>Shown when the two cards' stored lists differ (older mods): saving writes this one list to both.</summary>
    [ObservableProperty] public partial string DifferNote { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(RemoveCommand))]
    public partial CategoryEntry? SelectedItem { get; set; }

    /// <summary>The category chosen in the picker, to add.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial long? NewCategoryId { get; set; }

    public string CountText => Items.Count == 1 ? "1 category" : $"{Items.Count} categories";

    public bool HasUnsavedChanges => HasCards && !Items.Select(x => x.Id).SequenceEqual(_saved);

    // ------------------------------------------------------------------ load

    /// <summary>Reads both cards' categories (the 0 card's list is shown). Drops unsaved edits.</summary>
    public void Load()
    {
        Message = "";
        if (_services.Db == null) { HasCards = false; Items.Clear(); return; }
        var (c0, c1) = Db.GetCards(ModId);
        HasCards = c0 != null && c1 != null;
        var stored = HasCards ? Db.GetCategories(ModId) : null;
        _saved = stored?.Base.ToList() ?? [];
        DifferNote = stored is { Same: false }
            ? $"The two cards have different categories (0 card: {stored.Base.Count}, 1 card: {stored.Awakened.Count}). This list is the 0 card's; saving writes it to both."
            : "";
        Items.Clear();
        foreach (var id in _saved) Items.Add(Entry(id));
        SelectedItem = null;
        Changed();
    }

    /// <summary>Reloads unless there are unsaved changes (e.g. after the Card tab created or removed the cards).</summary>
    public void Refresh()
    {
        if (!HasUnsavedChanges) Load();
    }

    private CategoryEntry Entry(long id)
    {
        var item = _services.Game?.CardCategories.Find(id);
        return new CategoryEntry(id, item?.Name ?? "", item != null);
    }

    private void Renumber()
    {
        for (var i = 0; i < Items.Count; i++) Items[i].Num = i + 1;
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        SaveCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ editing the list

    private bool CanAdd() => NewCategoryId != null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        if (NewCategoryId is not { } id) return;
        if (Categories?.FindItem(id) == null)
        {
            Show($"{id} isn't an official category (game DB card_categories).", isError: true);
            return;
        }
        if (Items.Any(x => x.Id == id))
        {
            Show($"{id} is already in the list.", isError: true);
            return;
        }
        var entry = Entry(id);
        Items.Add(entry);
        SelectedItem = entry;
        NewCategoryId = null;
        Message = "";
        Changed();
    }

    private bool HasSelection(CategoryEntry? item) => (item ?? SelectedItem) != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Remove(CategoryEntry? item)
    {
        item ??= SelectedItem;
        if (item == null) return;
        var index = Items.IndexOf(item);
        Items.Remove(item);
        SelectedItem = Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)];
        Changed();
    }

    private bool CanMoveUp(CategoryEntry? item) => (item ?? SelectedItem) is { } x && Items.IndexOf(x) > 0;
    private bool CanMoveDown(CategoryEntry? item) => (item ?? SelectedItem) is { } x && Items.IndexOf(x) is var i && i >= 0 && i < Items.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp(CategoryEntry? item) => Move(item ?? SelectedItem, -1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown(CategoryEntry? item) => Move(item ?? SelectedItem, +1);

    /// <summary>Moves an entry to another position (also used by drag and drop).</summary>
    public void MoveTo(CategoryEntry item, int newIndex)
    {
        var old = Items.IndexOf(item);
        if (old < 0) return;
        newIndex = Math.Clamp(newIndex, 0, Items.Count - 1);
        if (newIndex == old) return;
        Items.Move(old, newIndex);
        SelectedItem = item;
        Changed();
    }

    private void Move(CategoryEntry? item, int by)
    {
        if (item != null) MoveTo(item, Items.IndexOf(item) + by);
    }

    // ------------------------------------------------------------------ save / revert

    private bool CanSave() => HasCards;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var ids = Items.Select(x => x.Id).ToList();
        var written = false;
        if (!Run(() => written = Db.SetCategories(ModId, ids))) return;
        Load();
        Show(written ? $"Saved {CountText} to both cards." : "No changes to save.", isError: false);
    }

    private bool CanRevert() => HasUnsavedChanges;

    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void Revert() => Load();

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

    private bool Run(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is PatchDbException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Show(ex.Message, isError: true);
            return false;
        }
    }
}
