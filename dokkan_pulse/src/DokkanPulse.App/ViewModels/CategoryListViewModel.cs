using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>
/// Side quest 3.0.2: the list of all categories (game DB card_categories: ID, name), searchable by number or name and
/// sortable by ID or name (the table's headers). From the condition builder (non-modal) double-click / Use puts the ID in
/// the focused category field; on the Codes screen it's read-only. Copy ID copies the ID.
/// </summary>
public sealed partial class CategoryListViewModel : ObservableObject
{
    private readonly LookupList? _categories;
    private readonly Func<long, bool>? _use;
    private readonly Action<string> _copy;

    /// <param name="categories">The game DB's categories; null without a game DB.</param>
    /// <param name="use">What Use does with the chosen ID (true = done); null for the read-only view.</param>
    /// <param name="copy">Puts text on the clipboard (throws if it can't).</param>
    public CategoryListViewModel(LookupList? categories, Func<long, bool>? use, Action<string> copy)
    {
        _categories = categories;
        _use = use;
        _copy = copy;
        Refresh();
    }

    public string Title => "Categories (game DB)";

    /// <summary>True when Use is offered (opened from the builder).</summary>
    public bool CanUse => _use != null;

    public ObservableCollection<LookupItem> Items { get; } = [];

    [ObservableProperty] public partial string Query { get; set; } = "";

    partial void OnQueryChanged(string value) => Refresh();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseCommand), nameof(CopyIdCommand))]
    public partial LookupItem? Selected { get; set; }

    public string CountText => _categories == null
        ? "No game DB – the categories can't be listed."
        : Query.Trim().Length == 0 ? $"{Items.Count} categories" : $"{Items.Count} of {_categories.Items.Count} categories";

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    private void Refresh()
    {
        var keep = Selected?.Id;
        Items.Clear();
        foreach (var c in _categories?.Search(Query, limit: 1000) ?? []) Items.Add(c);
        Selected = Items.FirstOrDefault(c => c.Id == keep) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(CountText));
    }

    private bool HasSelection() => Selected != null;
    private bool CanUseSelected() => _use != null && Selected != null;

    /// <summary>Puts the chosen category's ID in the builder's category field.</summary>
    [RelayCommand(CanExecute = nameof(CanUseSelected))]
    private void Use()
    {
        if (Selected is not { } c || _use == null) return;
        var done = _use(c.Id);
        Message = done ? $"{c.Label} used." : "Nothing to fill: the chosen causality type has no category value.";
        MessageIsError = !done;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopyId()
    {
        if (Selected is not { } c) return;
        try
        {
            _copy(c.Id.ToString(CultureInfo.InvariantCulture));
            Message = $"Copied {c.Id}.";
            MessageIsError = false;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Message = "Couldn't copy – the clipboard is busy. Try again.";
            MessageIsError = true;
        }
    }
}
