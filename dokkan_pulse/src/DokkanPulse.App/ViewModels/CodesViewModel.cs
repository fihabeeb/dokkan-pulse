using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.App.ViewModels;

/// <summary>One list on the Codes screen: a code file, or battle params (view only).</summary>
public sealed record CodeListChoice(string Title, string FileName, CodeKind? Kind, bool IsCategories = false)
{
    public bool IsBattleParams => Kind == null && !IsCategories;
    public override string ToString() => Title;
}

/// <summary>One value field being edited, e.g. eff_value1 = "Damage reduction (%)".</summary>
public sealed partial class ValueFieldEdit(string column, string text) : ObservableObject
{
    public string Column { get; } = column;
    [ObservableProperty] public partial string Text { get; set; } = text;
}

/// <summary>
/// The Codes screen: browse and edit the lists in the codes folder. Saving rewrites only the code's
/// own line in its .txt file (re-read just before saving, written via a temp file), and the
/// dropdowns and details panel pick the change up straight away.
/// </summary>
public sealed partial class CodesViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private readonly Action _back;

    /// <summary>The code as it was when loaded into the form (null for a new code).</summary>
    private CodeEntry? _loaded;
    private bool _loadingForm;

    public CodesViewModel(AppServices services, IDialogService dialogs, Action back)
    {
        _services = services;
        _dialogs = dialogs;
        _back = back;
        Lists =
        [
            new("Exec timing types", CodeLibrary.FileNames[CodeKind.ExecTiming], CodeKind.ExecTiming),
            new("Efficacy types", CodeLibrary.FileNames[CodeKind.Efficacy], CodeKind.Efficacy),
            new("Target types", CodeLibrary.FileNames[CodeKind.Target], CodeKind.Target),
            new("Calc options", CodeLibrary.FileNames[CodeKind.CalcOption], CodeKind.CalcOption),
            new("Causality conditions", CodeLibrary.FileNames[CodeKind.Causality], CodeKind.Causality),
            new("Elements", CodeLibrary.FileNames[CodeKind.Element], CodeKind.Element),
            new("Battle params (view only)", CodeLibrary.BattleParamsFileName, null),
            new("Categories (game DB, view only)", "card_categories", null, IsCategories: true),
        ];
        SelectedList = Lists[1];
    }

    private CodeLibrary Codes => _services.Codes;

    /// <summary>True after a code was saved, so the screen we go back to refreshes its names.</summary>
    public bool CodesChanged { get; private set; }

    public IReadOnlyList<CodeListChoice> Lists { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBattleParams), nameof(IsCategories), nameof(IsCodeList), nameof(FilePath), nameof(ListProblem),
        nameof(HasNotes), nameof(HasDescription), nameof(HasIdentifier), nameof(NameLabel), nameof(NotesLabel), nameof(DescriptionLabel))]
    public partial CodeListChoice SelectedList { get; set; }

    partial void OnSelectedListChanged(CodeListChoice value)
    {
        Query = "";
        RefreshItems();
        if (value.IsBattleParams) LoadBattleParams();
        else if (List != null) LoadForm(List.Entries.FirstOrDefault(e => !e.IsSynthetic) ?? List.Entries.FirstOrDefault());
    }

    public bool IsBattleParams => SelectedList.IsBattleParams;

    /// <summary>3.0.2: the game DB's categories, read-only (the same list as the condition builder's Categories…).</summary>
    public bool IsCategories => SelectedList.IsCategories;

    public CategoryListViewModel CategoryList => _categoryList ??= new CategoryListViewModel(
        _services.Game?.CardCategories, use: null, copy: System.Windows.Clipboard.SetText);
    private CategoryListViewModel? _categoryList;
    public bool IsCodeList => !IsBattleParams && !IsCategories && List != null;
    private CodeKind? Kind => SelectedList.Kind;
    private CodeList? List => Kind is { } k && Codes.Has(k) ? Codes[k] : null;
    public string FilePath => IsCategories ? $"{_services.GameDbPath} → card_categories" : Path.Combine(Codes.Folder, SelectedList.FileName);

    /// <summary>Why the selected list can't be shown (file missing or broken), else "".</summary>
    public string ListProblem => Kind is { } k && !Codes.Has(k)
        ? $"\"{SelectedList.FileName}\" couldn't be loaded – see the red bar."
        : "";

    // ------------------------------------------------------------------ list + search

    public ObservableCollection<CodeEntry> Items { get; } = [];

    [ObservableProperty] public partial string Query { get; set; } = "";

    partial void OnQueryChanged(string value) => RefreshItems();

    public string CountText => Query.Trim().Length == 0 || List == null
        ? $"{Items.Count} codes"
        : $"{Items.Count} of {List.Entries.Count} codes";

    private void RefreshItems()
    {
        var keep = SelectedEntry?.Id;
        Items.Clear();
        if (List != null)
            foreach (var e in List.Search(Query)) Items.Add(e);
        _loadingForm = true;
        try { SelectedEntry = keep is long id ? Items.FirstOrDefault(e => e.Id == id) : null; }
        finally { _loadingForm = false; }
        OnPropertyChanged(nameof(CountText));
    }

    [ObservableProperty] public partial CodeEntry? SelectedEntry { get; set; }

    partial void OnSelectedEntryChanged(CodeEntry? oldValue, CodeEntry? newValue)
    {
        if (_loadingForm || newValue == null || (IsEditingExisting && newValue.Id == _loaded?.Id && !IsNew)) return;
        if (!ConfirmDiscard())
        {
            _loadingForm = true;
            try { SelectedEntry = oldValue; }
            finally { _loadingForm = false; }
            return;
        }
        LoadForm(newValue);
    }

    // ------------------------------------------------------------------ the form

    /// <summary>Fields shown for the selected list (the files have different columns).</summary>
    public bool HasNotes => Kind is CodeKind.ExecTiming or CodeKind.Target or CodeKind.Efficacy or CodeKind.Element;
    public bool HasDescription => Kind is CodeKind.CalcOption or CodeKind.Efficacy;
    public bool HasIdentifier => Kind is CodeKind.Causality;
    public string NameLabel => Kind == CodeKind.Causality ? "Description (shown as the name)" : "Name";
    public string NotesLabel => Kind == CodeKind.Efficacy ? "Notes" : "Description / notes";
    public string DescriptionLabel => "Description";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(IsEditingExisting))]
    [NotifyCanExecuteChangedFor(nameof(MarkObsoleteCommand))]
    public partial bool IsNew { get; set; }

    public bool IsEditingExisting => _loaded != null && !IsNew;

    [ObservableProperty] public partial string IdText { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FormIsObsolete))] public partial string Name { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FormIsObsolete))] public partial string Description { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FormIsObsolete))] public partial string Notes { get; set; } = "";
    [ObservableProperty] public partial string Identifier { get; set; } = "";

    /// <summary>What each value field means (efficacy: eff_value1–3 and efficacy_values; causality: cau_val1–3).</summary>
    public ObservableCollection<ValueFieldEdit> ValueFields { get; } = [];
    public bool HasValueFields => ValueFields.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    public partial bool IsSynthetic { get; set; }

    public string FormTitle => IsNew ? $"New {SingularName}"
        : IsSynthetic ? $"{IdText} – {Name} (added by the app, not in the file)"
        : $"{SingularName} {IdText}";

    private string SingularName => Kind switch
    {
        CodeKind.ExecTiming => "exec timing type",
        CodeKind.Efficacy => "efficacy type",
        CodeKind.Target => "target type",
        CodeKind.CalcOption => "calc option",
        CodeKind.Causality => "causality type",
        CodeKind.Element => "element",
        _ => "code",
    };

    /// <summary>The form's text marks the code obsolete (shown greyed in the dropdowns).</summary>
    public bool FormIsObsolete => FormEntry(0) is { } e && e.IsObsolete;

    private void LoadForm(CodeEntry? entry)
    {
        _loadingForm = true;
        try
        {
            _loaded = entry;
            IsNew = false;
            IsSynthetic = entry?.IsSynthetic ?? false;
            IdText = entry?.Id.ToString(CultureInfo.InvariantCulture) ?? "";
            Name = entry?.Name ?? "";
            Description = entry?.Description ?? "";
            Notes = entry?.Notes ?? "";
            Identifier = entry?.Identifier ?? "";
            ValueFields.Clear();
            foreach (var column in Columns()) ValueFields.Add(new ValueFieldEdit(column, entry?.Value(column)?.Text ?? ""));
            OnPropertyChanged(nameof(HasValueFields));
            SelectedEntry = entry == null ? null : Items.FirstOrDefault(e => e.Id == entry.Id);
        }
        finally { _loadingForm = false; }
        OnPropertyChanged(nameof(IsEditingExisting));
        OnPropertyChanged(nameof(FormTitle));
        MarkObsoleteCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    private IReadOnlyList<string> Columns() => Kind switch
    {
        CodeKind.Efficacy => CodeList.EfficacyColumns,
        CodeKind.Causality => CodeList.CausalityColumns,
        _ => [],
    };

    /// <summary>The form as a code (with <paramref name="fallbackId"/> when the ID box isn't a number).</summary>
    private CodeEntry? FormEntry(long fallbackId)
    {
        if (Kind is not { } kind) return null;
        var id = long.TryParse(IdText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : fallbackId;
        return new CodeEntry
        {
            Kind = kind, Id = id, Name = Name.Trim(), Description = HasDescription ? Description.Trim() : "",
            Notes = HasNotes ? Notes.Trim() : "", Identifier = HasIdentifier ? Identifier.Trim() : "",
            Values = ValueFields.Select(v => new ValueField(v.Column, v.Text.Trim())).ToList(),
        };
    }

    /// <summary>True when the form differs from the code it was loaded from (or is a new code with text in it).</summary>
    public bool HasUnsavedChanges =>
        IsNew ? Name.Trim().Length > 0 : _loaded is { IsSynthetic: false } && FormEntry(_loaded.Id) is { } e && !e.SameContent(Normalised(_loaded));

    /// <summary>The loaded code with only the fields this list stores (what a save would write).</summary>
    private CodeEntry Normalised(CodeEntry e) => e with
    {
        Description = HasDescription ? e.Description : "",
        Notes = HasNotes ? e.Notes : "",
        Identifier = HasIdentifier ? e.Identifier : "",
        Values = Columns().Select(c => new ValueField(c, e.Value(c)?.Text ?? "")).ToList(),
    };

    private bool ConfirmDiscard() =>
        !HasUnsavedChanges || _dialogs.Confirm("This code has unsaved changes. Discard them?", "Unsaved changes");

    // ------------------------------------------------------------------ actions

    /// <summary>A blank form for a new code, with the next free ID suggested.</summary>
    [RelayCommand]
    private void NewCode()
    {
        if (List == null || !ConfirmDiscard()) return;
        LoadForm(null);
        _loadingForm = true;
        try
        {
            IsNew = true;
            IdText = List.NextFreeId().ToString(CultureInfo.InvariantCulture);
            SelectedEntry = null;
        }
        finally { _loadingForm = false; }
        Show("Type the new code's ID and name, then Save.", isError: false);
    }

    /// <summary>Adds "Obsolete" to the code's notes (description for calc options, name for causality); Save writes it.</summary>
    [RelayCommand(CanExecute = nameof(CanMarkObsolete))]
    private void MarkObsolete()
    {
        switch (CodeList.ObsoleteField(Kind!.Value))
        {
            case nameof(CodeEntry.Notes): Notes = Append(Notes, "Obsolete."); break;
            case nameof(CodeEntry.Description): Description = Append(Description, "Obsolete."); break;
            default: Name = Append(Name, "(obsolete)"); break;
        }
        Show("Marked obsolete – click Save to write it. To undo, remove the word from the text.", isError: false);

        static string Append(string text, string marker) => text.Trim().Length == 0 ? marker : $"{text.TrimEnd()} {marker}";
    }

    private bool CanMarkObsolete() => Kind != null && !IsSynthetic && !FormIsObsolete;

    partial void OnNameChanged(string value) => MarkObsoleteCommand.NotifyCanExecuteChanged();
    partial void OnNotesChanged(string value) => MarkObsoleteCommand.NotifyCanExecuteChanged();
    partial void OnDescriptionChanged(string value) => MarkObsoleteCommand.NotifyCanExecuteChanged();

    private bool CanSave() => List != null && !IsSynthetic;

    /// <summary>
    /// Writes the code to its .txt file: only its own line changes (a new code is added after the last
    /// one). The file is re-read first; if this code was changed outside the app since it was loaded,
    /// asks before overwriting it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (List is not { } list) return;
        if (!long.TryParse(IdText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            Show("The ID must be a whole number (0 or more).", isError: true);
            return;
        }
        if (Name.Trim().Length == 0)
        {
            Show($"{NameLabel} can't be empty.", isError: true);
            return;
        }

        try
        {
            list.Reload();                                   // pick up edits made in Notepad
            var onDisk = list.Find(id);
            if (IsNew && onDisk is { IsSynthetic: false })
            {
                Show($"{SingularName} {id} already exists ({onDisk.Name}). Pick another ID, or edit {id} instead.", isError: true);
                return;
            }
            if (!IsNew && _loaded != null && onDisk != null && !onDisk.SameContent(_loaded) &&
                !_dialogs.Confirm($"{SingularName} {id} was changed outside the app since you opened it. Overwrite it with your version?", "Changed outside the app"))
                return;

            var entry = FormEntry(id)!;
            if (!IsNew && onDisk != null && entry.SameContent(Normalised(onDisk)))
            {
                LoadForm(onDisk);
                Show("No changes to save.", isError: false);
                return;
            }

            list.Save(entry);                                // only this line changes; temp file, then replace
            CodesChanged = true;
            var wasNew = IsNew;
            RefreshItems();
            LoadForm(list.Find(id));
            Show(wasNew ? $"Added {SingularName} {id}." : $"Saved {SingularName} {id}.", isError: false);
        }
        catch (Exception ex) when (ex is CodeFileException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Show($"Couldn't save: {ex.Message}", isError: true);
        }
    }

    /// <summary>Puts the form back to the saved code.</summary>
    [RelayCommand]
    private void Revert()
    {
        if (IsNew) LoadForm(List?.Entries.FirstOrDefault());
        else LoadForm(_loaded is { } e ? List?.Find(e.Id) ?? e : null);
        Message = "";
    }

    [RelayCommand]
    private void Back()
    {
        if (!ConfirmDiscard()) return;
        _back();
    }

    /// <summary>Switches list (asking first about unsaved changes). Used by the view's list picker.</summary>
    public bool TrySelectList(CodeListChoice choice)
    {
        if (choice == SelectedList) return true;
        if (!ConfirmDiscard()) return false;
        _loaded = null;
        IsNew = false;
        SelectedList = choice;
        return true;
    }

    // ------------------------------------------------------------------ battle params (view only)

    [ObservableProperty] public partial string BattleParamsText { get; set; } = "";

    private void LoadBattleParams()
    {
        _loaded = null;
        SaveCommand.NotifyCanExecuteChanged();
        MarkObsoleteCommand.NotifyCanExecuteChanged();
        try { BattleParamsText = File.ReadAllText(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BattleParamsText = $"Couldn't read {SelectedList.FileName}: {ex.Message}"; }
    }

    // ------------------------------------------------------------------ messages

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    private void Show(string message, bool isError)
    {
        MessageIsError = isError;
        Message = message;
    }
}
