using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

// ---------------------------------------------------------------------- tree items

/// <summary>A line in the builder's tree: an AND/OR group (brackets) or one condition.</summary>
public abstract partial class ConditionTreeItem : ObservableObject
{
    public ConditionGroupItem? Parent { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsExpanded { get; set; } = true;
}

/// <summary>An AND or OR group. The root is the whole expression; others are brackets.</summary>
public sealed partial class ConditionGroupItem : ConditionTreeItem
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(OpText), nameof(Hint), nameof(IsOr))]
    public partial ConditionOp Op { get; set; }

    /// <summary>For the tree's coloured pill.</summary>
    public string OpText => Op == ConditionOp.And ? "AND" : "OR";
    public bool IsOr => Op != ConditionOp.And;

    /// <summary>Plain words beside the pill; brackets say so.</summary>
    public string Hint => (IsRoot, Op) switch
    {
        (true, ConditionOp.And) => "all of these",
        (true, _) => "any of these",
        (false, ConditionOp.And) => "( all of these, in brackets )",
        _ => "( any of these, in brackets )",
    };

    public ObservableCollection<ConditionTreeItem> Children { get; } = [];
    public bool IsRoot => Parent == null;

    public string Label => (IsRoot, Op) switch
    {
        (true, ConditionOp.And) => "ALL of these (AND)",
        (true, _) => "ANY of these (OR)",
        (false, ConditionOp.And) => "( ALL of these – AND )",
        _ => "( ANY of these – OR )",
    };

    public void Add(ConditionTreeItem item, int at = -1)
    {
        item.Parent = this;
        if (at < 0 || at > Children.Count) Children.Add(item);
        else Children.Insert(at, item);
    }
}

/// <summary>One condition ID (negative = a new condition, created on save).</summary>
public sealed partial class ConditionLeafItem(long id) : ConditionTreeItem
{
    public long Id { get; } = id;
    [ObservableProperty] public partial ConditionInfo? Info { get; set; }
}

/// <summary>What the builder hands back: the expression (new1 … for new ones) and the new conditions.</summary>
public sealed record ConditionBuilderResult(string Text, IReadOnlyList<CausalityInput> NewConditions);

// ---------------------------------------------------------------------- builder

/// <summary>
/// The condition builder (opened from the passive form). Conditions are added three ways – a new
/// one (causality type + values), one of this mod's existing ones, or a built-in one from the game
/// DB – into AND/OR groups with brackets. Live preview of what will be saved. A text mode takes
/// an expression or pasted JSON for anything quicker to type.
/// </summary>
public sealed partial class ConditionBuilderViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ConditionDescriber _describer;
    private readonly List<CausalityInput> _pending;
    private bool _switchingMode;

    public ConditionBuilderViewModel(AppServices services, long modId, string text, IReadOnlyList<CausalityInput> pending)
    {
        _services = services;
        ModId = modId;
        _describer = new ConditionDescriber(services, modId);
        _pending = [.. pending];
        Root = new ConditionGroupItem { Op = ConditionOp.And };

        try
        {
            Load(ConditionExpression.ParseEditable(text));
            CheckPlaceholders(ToNode());
        }
        catch (Exception ex) when (ex is ConditionFormatException or BuilderException)
        {
            // The builder can't show it as a tree: start in text mode so nothing is lost.
            _switchingMode = true;
            IsTextMode = true;
            _switchingMode = false;
            Text = text;
            Show("This text can't be shown as a tree yet: " + ex.Message, isError: true);
        }

        OnBuiltInQueryChanged(BuiltInQuery);      // fill the built-in list
        RefreshAll();
    }

    public long ModId { get; }
    public string Title => $"Conditions – mod {ModId}";
    public CodeList? CausalityTypes => _services.Codes.Has(CodeKind.Causality) ? _services.Codes.Causalities : null;

    /// <summary>Raised with true (use the conditions) or false (cancel) to close the window.</summary>
    public event Action<bool>? CloseRequested;

    public ConditionBuilderResult? Result { get; private set; }

    // ================================================================== tree

    public ConditionGroupItem Root { get; private set; }
    public IReadOnlyList<ConditionGroupItem> Roots => [Root];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetText))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(UpdateNewCommand))]
    public partial ConditionTreeItem? Selected { get; set; }

    partial void OnSelectedChanged(ConditionTreeItem? value)
    {
        // Selecting a new condition loads it into the New tab so it can be changed.
        if (value is ConditionLeafItem { Id: < 0 } leaf && (int)-leaf.Id - 1 < _pending.Count)
        {
            var c = _pending[(int)-leaf.Id - 1];
            NewTypeId = c.CausalityType;
            NewValue1Text = c.CauVal1.ToString(CultureInfo.InvariantCulture);
            NewValue2Text = c.CauVal2.ToString(CultureInfo.InvariantCulture);
            NewValue3Text = c.CauVal3.ToString(CultureInfo.InvariantCulture);
        }
        OnPropertyChanged(nameof(UpdateNewText));
    }

    /// <summary>Called by the view when the tree's selection changes.</summary>
    public void Select(ConditionTreeItem? item)
    {
        if (Selected == item) return;
        if (Selected != null) Selected.IsSelected = false;
        Selected = item;
        if (item != null) item.IsSelected = true;
    }

    /// <summary>Where added conditions go: the selected group, the group of the selected condition, or the top.</summary>
    private ConditionGroupItem Target => Selected switch
    {
        ConditionGroupItem g => g,
        ConditionLeafItem { Parent: { } p } => p,
        _ => Root,
    };

    public string TargetText => $"Added conditions go into: {Target.Label}" +
                                (Selected is ConditionLeafItem ? " (after the selected one)" : "");

    private void AddLeaf(long id)
    {
        var target = Target;
        var at = Selected is ConditionLeafItem leaf ? target.Children.IndexOf(leaf) + 1 : -1;
        var item = new ConditionLeafItem(id);
        target.Add(item, at);
        Select(item);
        RefreshAll();
    }

    [RelayCommand] private void SetAnd() => SetOp(ConditionOp.And);
    [RelayCommand] private void SetOr() => SetOp(ConditionOp.Or);

    private void SetOp(ConditionOp op)
    {
        Target.Op = op;
        OnPropertyChanged(nameof(TargetText));
        RefreshAll();
    }

    /// <summary>Adds brackets (a group using the other operator) and selects them, so the next conditions go inside.</summary>
    [RelayCommand]
    private void AddBrackets()
    {
        var target = Target;
        var group = new ConditionGroupItem { Op = target.Op == ConditionOp.And ? ConditionOp.Or : ConditionOp.And };
        var at = Selected is ConditionLeafItem leaf ? target.Children.IndexOf(leaf) + 1 : -1;
        target.Add(group, at);
        Select(group);
        RefreshAll();
    }

    private bool CanChangeSelected() => Selected is { Parent: not null };

    [RelayCommand(CanExecute = nameof(CanChangeSelected))]
    private void Remove()
    {
        if (Selected is not { Parent: { } parent } item) return;
        var index = parent.Children.IndexOf(item);
        parent.Children.Remove(item);
        Select(parent.Children.Count == 0 ? parent : parent.Children[Math.Min(index, parent.Children.Count - 1)]);
        RefreshAll();
    }

    [RelayCommand(CanExecute = nameof(CanChangeSelected))] private void MoveUp() => Move(-1);
    [RelayCommand(CanExecute = nameof(CanChangeSelected))] private void MoveDown() => Move(1);

    private void Move(int step)
    {
        if (Selected is not { Parent: { } parent } item) return;
        var from = parent.Children.IndexOf(item);
        var to = from + step;
        if (to < 0 || to >= parent.Children.Count) return;
        parent.Children.Move(from, to);
        item.IsSelected = true;
        RefreshAll();
    }

    [RelayCommand]
    private void ClearAll()
    {
        Root.Children.Clear();
        Select(Root);
        RefreshAll();
    }

    private void Load(ConditionNode? node)
    {
        Root = new ConditionGroupItem { Op = node is ConditionGroup g ? g.Op : ConditionOp.And };
        if (node is ConditionGroup group) foreach (var child in group.Items) Root.Add(ToItem(child));
        else if (node is ConditionRef r) Root.Add(new ConditionLeafItem(r.Id));
        OnPropertyChanged(nameof(Roots));
        Selected = null;
        Select(Root);

        static ConditionTreeItem ToItem(ConditionNode n)
        {
            if (n is ConditionRef r) return new ConditionLeafItem(r.Id);
            var g = (ConditionGroup)n;
            var item = new ConditionGroupItem { Op = g.Op };
            foreach (var child in g.Items) item.Add(ToItem(child));
            return item;
        }
    }

    /// <summary>The tree as an expression. Empty brackets are left out; a group of one is just that one.</summary>
    public ConditionNode? ToNode() => Convert(Root);

    private static ConditionNode? Convert(ConditionTreeItem item)
    {
        if (item is ConditionLeafItem leaf) return new ConditionRef(leaf.Id);
        var g = (ConditionGroupItem)item;
        var items = g.Children.Select(Convert).OfType<ConditionNode>().ToList();
        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => new ConditionGroup(g.Op, items),
        };
    }

    private bool HasEmptyBrackets(ConditionGroupItem g) =>
        g.Children.OfType<ConditionGroupItem>().Any(c => c.Children.Count == 0 || HasEmptyBrackets(c));

    // ================================================================== New

    [ObservableProperty] public partial int SelectedTab { get; set; }

    [ObservableProperty] public partial long? NewTypeId { get; set; }
    [ObservableProperty] public partial string NewValue1Text { get; set; } = "0";
    [ObservableProperty] public partial string NewValue2Text { get; set; } = "0";
    [ObservableProperty] public partial string NewValue3Text { get; set; } = "0";

    partial void OnNewTypeIdChanged(long? value)
    {
        foreach (var name in new[]
                 {
                     nameof(NewValue1Label), nameof(NewValue2Label), nameof(NewValue3Label),
                     nameof(NewValue1Used), nameof(NewValue2Used), nameof(NewValue3Used),
                     nameof(NewValue1Options), nameof(NewValue2Options), nameof(NewValue3Options),
                     nameof(NewTypeTitle), nameof(NewTypeDetails),
                 })
            OnPropertyChanged(name);
        RefreshCategoryFields();
    }

    // 67 switches between a category picker and a plain number as cau_val1 changes; names follow the typed number.
    partial void OnNewValue1TextChanged(string value) => RefreshCategoryFields();
    partial void OnNewValue2TextChanged(string value) => RefreshCategoryFields();
    partial void OnNewValue3TextChanged(string value) => RefreshCategoryFields();

    // ------------------------------------------------------------------ category values (3.0.2)

    /// <summary>The game DB's categories for the pickers and the Categories… list; null without a game DB.</summary>
    public CategoryPickList? Categories => _categories ??= _services.Game is { } g ? new CategoryPickList(g.CardCategories) : null;
    private CategoryPickList? _categories;

    private static long ParseValue(string text) =>
        long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>True when value <paramref name="n"/> (1–3) of the chosen type, with the values typed, is a category (see CausalityValueKinds).</summary>
    public bool IsCategoryValue(int n) => NewTypeId is long t &&
        CausalityValueKinds.KindOf(t, n, ParseValue(NewValue1Text), ParseValue(NewValue2Text), ParseValue(NewValue3Text)) == CausalityValueKind.Category;

    public bool NewValue1IsCategory => IsCategoryValue(1);
    public bool NewValue2IsCategory => IsCategoryValue(2);
    public bool NewValue3IsCategory => IsCategoryValue(3);

    /// <summary>True when the chosen type has a category value right now.</summary>
    public bool HasCategoryValue => NewValue1IsCategory || NewValue2IsCategory || NewValue3IsCategory;

    private long? CategoryId(string text) =>
        long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    // The pickers' value: the same number as the text field (the picker writes it back as text, so it saves as cau_valN).
    public long? NewValue1CategoryId { get => CategoryId(NewValue1Text); set => NewValue1Text = Format(value); }
    public long? NewValue2CategoryId { get => CategoryId(NewValue2Text); set => NewValue2Text = Format(value); }
    public long? NewValue3CategoryId { get => CategoryId(NewValue3Text); set => NewValue3Text = Format(value); }

    private static string Format(long? value) => (value ?? 0).ToString(CultureInfo.InvariantCulture);

    /// <summary>The category's name under the picker: ""Fusion"", "not an official category".</summary>
    public string CategoryText(int n) =>
        CategoryId(n switch { 1 => NewValue1Text, 2 => NewValue2Text, _ => NewValue3Text }) is not long id ? "Type a category ID"
        : Categories?.Describe(id) ?? "(no game DB – category names unknown)";

    public string NewValue1CategoryText => CategoryText(1);
    public string NewValue2CategoryText => CategoryText(2);
    public string NewValue3CategoryText => CategoryText(3);

    /// <summary>The category field last focused (1–3); the Categories list fills it.</summary>
    public int FocusedCategoryField { get; set; }

    private void RefreshCategoryFields()
    {
        foreach (var name in new[]
                 {
                     nameof(NewValue1IsCategory), nameof(NewValue2IsCategory), nameof(NewValue3IsCategory), nameof(HasCategoryValue),
                     nameof(NewValue1CategoryId), nameof(NewValue2CategoryId), nameof(NewValue3CategoryId),
                     nameof(NewValue1CategoryText), nameof(NewValue2CategoryText), nameof(NewValue3CategoryText),
                     nameof(NewTypeDetails),
                 })
            OnPropertyChanged(name);
    }

    /// <summary>
    /// The Categories list's Use: puts the category ID in the focused category field (or the type's first one).
    /// False (with a message) when the chosen type has no category value.
    /// </summary>
    public bool UseCategory(long id)
    {
        var field = FocusedCategoryField is >= 1 and <= 3 && IsCategoryValue(FocusedCategoryField)
            ? FocusedCategoryField
            : Enumerable.Range(1, 3).FirstOrDefault(IsCategoryValue);
        if (field == 0)
        {
            Show("The chosen causality type has no category value. Pick type 34, 45 or 67 (with 0 = category) on the New tab first.", isError: true);
            return false;
        }
        var text = id.ToString(CultureInfo.InvariantCulture);
        switch (field)
        {
            case 1: NewValue1Text = text; break;
            case 2: NewValue2Text = text; break;
            default: NewValue3Text = text; break;
        }
        SelectedTab = 0;
        Show($"Category {id} ({CategoryText(field)}) put in {NewLabel(field)}.", isError: false);
        return true;
    }

    private CodeEntry? NewType => NewTypeId is long id ? CausalityTypes?.Find(id) : null;
    private ValueField? NewField(int n) => NewType?.Value(CodeList.CausalityColumns[n - 1]);

    private string NewLabel(int n) =>
        NewType == null ? $"cau_val{n}" : NewField(n)?.Label is { } l ? (l.Length == 0 ? "Option" : l) : $"cau_val{n}";

    public string NewValue1Label => NewLabel(1);
    public string NewValue2Label => NewLabel(2);
    public string NewValue3Label => NewLabel(3);
    public bool NewValue1Used => NewField(1)?.IsUsed ?? true;
    public bool NewValue2Used => NewField(2)?.IsUsed ?? true;
    public bool NewValue3Used => NewField(3)?.IsUsed ?? true;
    public IReadOnlyList<CodeOption> NewValue1Options => NewField(1)?.Options ?? [];
    public IReadOnlyList<CodeOption> NewValue2Options => NewField(2)?.Options ?? [];
    public IReadOnlyList<CodeOption> NewValue3Options => NewField(3)?.Options ?? [];

    [RelayCommand] private void PickNewValue1(CodeOption? o) { if (o != null) NewValue1Text = o.Value.ToString(CultureInfo.InvariantCulture); }
    [RelayCommand] private void PickNewValue2(CodeOption? o) { if (o != null) NewValue2Text = o.Value.ToString(CultureInfo.InvariantCulture); }
    [RelayCommand] private void PickNewValue3(CodeOption? o) { if (o != null) NewValue3Text = o.Value.ToString(CultureInfo.InvariantCulture); }

    public string NewTypeTitle => NewType?.Display ?? (NewTypeId is long id ? $"{id} – not in the codes file" : "Pick a causality type");

    public string NewTypeDetails
    {
        get
        {
            var t = NewType;
            if (t == null) return "The value fields relabel themselves for the chosen type.";
            var lines = new List<string>();
            if (t.IsObsolete) lines.Add("⚠ Marked unused/obsolete in the codes file.");
            if (t.Description.Length > 0) lines.Add(t.Description);
            if (t.Notes.Length > 0) lines.Add("Notes: " + t.Notes);
            foreach (var v in t.Values.Where(v => v.IsUsed))
                lines.Add($"{v.Column}: {v.Text}");
            for (var n = 1; n <= 3; n++)
                if (IsCategoryValue(n))
                    lines.Add($"{CodeList.CausalityColumns[n - 1]}: {CausalityValueKinds.Explain(CausalityValueKind.Category)}.\n" +
                              $"Chosen: {CategoryId(n switch { 1 => NewValue1Text, 2 => NewValue2Text, _ => NewValue3Text })} – {CategoryText(n)}");
            return string.Join("\n\n", lines);
        }
    }

    private CausalityInput? ReadNew()
    {
        var problems = new List<string>();
        if (NewTypeId == null) problems.Add("Choose a causality type.");

        long Number(string text, string name)
        {
            if (long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n;
            problems.Add($"{name} must be a whole number.");
            return 0;
        }

        var c = new CausalityInput(NewTypeId ?? 0, Number(NewValue1Text, NewValue1Label),
            Number(NewValue2Text, NewValue2Label), Number(NewValue3Text, NewValue3Label));
        if (problems.Count > 0) { Show(string.Join("\n", problems), isError: true); return null; }
        return c;
    }

    /// <summary>Adds a new condition (a skill_causalities row created when the passive is saved).</summary>
    [RelayCommand]
    private void AddNew()
    {
        if (ReadNew() is not { } c) return;
        _pending.Add(c);
        AddLeaf(-_pending.Count);
        Show($"Added {ConditionExpression.NewToken(-_pending.Count)}. It's created when the passive is saved.", isError: false);
    }

    private bool CanUpdateNew() => Selected is ConditionLeafItem { Id: < 0 };
    public string UpdateNewText => Selected is ConditionLeafItem { Id: < 0 } leaf ? $"Update {ConditionExpression.NewToken(leaf.Id)}" : "Update";

    /// <summary>Changes the selected new condition to the values in the New tab.</summary>
    [RelayCommand(CanExecute = nameof(CanUpdateNew))]
    private void UpdateNew()
    {
        if (Selected is not ConditionLeafItem { Id: < 0 } leaf || ReadNew() is not { } c) return;
        var index = (int)-leaf.Id - 1;
        if (index >= _pending.Count) return;
        _pending[index] = c;
        RefreshAll();
        Show($"Updated {ConditionExpression.NewToken(leaf.Id)}.", isError: false);
    }

    // ================================================================== This mod's

    public ObservableCollection<ConditionInfo> ModConditions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddModConditionCommand))]
    public partial ConditionInfo? SelectedModCondition { get; set; }

    private bool CanAddModCondition() => SelectedModCondition != null;

    [RelayCommand(CanExecute = nameof(CanAddModCondition))]
    private void AddModCondition()
    {
        if (SelectedModCondition is { } c) AddLeaf(c.Id);
    }

    /// <summary>
    /// The own conditions of the base and every form of the mod (3.0.2), grouped by owner with the one being edited first
    /// (its new ones too), each with where it's used. Another owner's is only referenced by ID; it stays that owner's.
    /// </summary>
    private void RefreshModConditions(IReadOnlyDictionary<long, long> predicted)
    {
        var keep = SelectedModCondition?.Id;
        ModConditions.Clear();
        var owners = _describer.Owners.Count > 0 ? _describer.Owners : [new ConditionOwner(ModId, $"Mod {ModId}", false)];
        var own = owners.Select(o => (Owner: o, Conditions: Db.GetModConditions(o.Id)
                .Where(c => _services.Game?.HasCausality(c.Id) != true).ToList()))
            .ToList();
        var uses = Db.ConditionUses(own.SelectMany(o => o.Conditions).Select(c => c.Id));
        foreach (var (owner, conditions) in own)
        {
            var group = owner.Id == ModId ? $"{owner.Label} (this one)" : owner.Label;
            foreach (var c in conditions)
            {
                var used = uses.GetValueOrDefault(c.Id) ?? [];
                ModConditions.Add(_describer.Describe(c.Id, _pending) with
                {
                    Group = group,
                    Uses = used.Count == 0 ? "Not used yet" : "Used by " + Db.DescribeUses(ModId, used),
                });
            }
            if (owner.Id != ModId) continue;
            for (var i = 0; i < _pending.Count; i++)
                ModConditions.Add(_describer.Describe(-(i + 1), _pending, predicted) with { Group = group, Uses = "New – created when saved" });
        }
        SelectedModCondition = ModConditions.FirstOrDefault(c => c.Id == keep);
    }

    // ================================================================== Built-in

    [ObservableProperty] public partial string BuiltInQuery { get; set; } = "";
    [ObservableProperty] public partial string BuiltInNote { get; set; } = "";
    public ObservableCollection<ConditionInfo> BuiltInResults { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddBuiltInCommand))]
    public partial ConditionInfo? SelectedBuiltIn { get; set; }

    partial void OnBuiltInQueryChanged(string value)
    {
        BuiltInResults.Clear();
        var q = value.Trim();
        var game = _services.Game;

        if (long.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            // A typed ID: say what it is, or warn that it doesn't exist anywhere.
            var info = _describer.Describe(id, _pending);
            if (info.Origin == ConditionOrigin.Missing)
                BuiltInNote = $"⚠ {id} doesn't exist in the patches DB or the game DB.";
            else
            {
                BuiltInNote = info.Display;
                BuiltInResults.Add(info);
            }
        }
        else
        {
            BuiltInNote = q.Length == 0 ? $"{game?.Causalities.Count ?? 0} built-in conditions. Type words (e.g. \"slot\", \"hp above\") or an ID." : "";
        }

        if (game != null)
            foreach (var c in game.SearchCausalities(q, 200).Where(c => c.Id != id))
                BuiltInResults.Add(_describer.Describe(c.Id, _pending));

        if (q.Length > 0 && BuiltInResults.Count == 0 && BuiltInNote.Length == 0)
            BuiltInNote = "No built-in condition matches.";
        SelectedBuiltIn = BuiltInResults.FirstOrDefault();
    }

    private bool CanAddBuiltIn() => SelectedBuiltIn is { Origin: not ConditionOrigin.Missing };

    [RelayCommand(CanExecute = nameof(CanAddBuiltIn))]
    private void AddBuiltIn()
    {
        if (SelectedBuiltIn is { } c) AddLeaf(c.Id);
    }

    // ================================================================== text mode

    /// <summary>Edit the conditions as text (an expression, or pasted JSON) instead of the tree.</summary>
    [ObservableProperty] public partial bool IsTextMode { get; set; }
    [ObservableProperty] public partial string Text { get; set; } = "";

    partial void OnIsTextModeChanged(bool value)
    {
        if (_switchingMode) return;
        if (value)
        {
            Text = Expression;
            Show("", isError: false);
            return;
        }

        // Back to the tree: only if the text can be read.
        try
        {
            var node = ConditionExpression.ParseEditable(Text);
            CheckPlaceholders(node);
            Load(node);
            Show("", isError: false);
            RefreshAll();
        }
        catch (Exception ex) when (ex is ConditionFormatException or BuilderException)
        {
            Show("Can't show this as a tree: " + ex.Message, isError: true);
            _switchingMode = true;
            IsTextMode = true;
            _switchingMode = false;
        }
    }

    partial void OnTextChanged(string value)
    {
        if (IsTextMode) RefreshPreview();
    }

    // ================================================================== preview + result

    /// <summary>The expression as it goes into the passive form (new ones as new1, new2 …).</summary>
    [ObservableProperty] public partial string Expression { get; set; } = "";
    [ObservableProperty] public partial string SourcePreview { get; set; } = "";
    [ObservableProperty] public partial string CompiledPreview { get; set; } = "";
    [ObservableProperty] public partial string SavedAsPreview { get; set; } = "";
    [ObservableProperty] public partial string PreviewProblem { get; set; } = "";

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    private void Show(string message, bool isError)
    {
        Message = message;
        MessageIsError = isError;
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");

    private sealed class BuilderException(string message) : Exception(message);

    private void CheckPlaceholders(ConditionNode? node)
    {
        foreach (var id in node?.Ids().Where(i => i < 0).Distinct() ?? [])
            if ((int)-id > _pending.Count)
                throw new BuilderException($"{ConditionExpression.NewToken(id)} isn't one of the new conditions " +
                                           (_pending.Count == 0 ? "(there are none)." : $"(new1–new{_pending.Count})."));
    }

    /// <summary>The current conditions: from the text in text mode, else from the tree.</summary>
    private ConditionNode? Current() =>
        IsTextMode ? ConditionExpression.ParseEditable(Text) : ToNode();

    private void RefreshAll()
    {
        RefreshPreview();
        var node = SafeCurrent();
        var predicted = _describer.PredictIds(node);
        foreach (var leaf in Leaves(Root)) leaf.Info = _describer.Describe(leaf.Id, _pending, predicted);
        RefreshModConditions(predicted);
        OnPropertyChanged(nameof(TargetText));
    }

    private ConditionNode? SafeCurrent()
    {
        try { return Current(); }
        catch (ConditionFormatException) { return null; }
    }

    private static IEnumerable<ConditionLeafItem> Leaves(ConditionGroupItem g) =>
        g.Children.SelectMany(c => c is ConditionGroupItem sub ? Leaves(sub) : [(ConditionLeafItem)c]);

    private void RefreshPreview()
    {
        PreviewProblem = "";
        try
        {
            var node = Current();
            CheckPlaceholders(node);
            if (!IsTextMode) Expression = node == null ? "" : ConditionExpression.ToSource(node);

            if (node == null)
            {
                SourcePreview = CompiledPreview = "";
                SavedAsPreview = "NULL (no conditions)";
            }
            else
            {
                var predicted = _describer.PredictIds(node);
                var real = node.MapIds(id => id < 0 ? predicted[id] : id);
                SourcePreview = ConditionExpression.ToSource(real);
                CompiledPreview = ConditionExpression.ToCompiled(real);
                SavedAsPreview = ConditionExpression.ToColumnValue(real)!;
            }

            var notes = new List<string>();
            if (!IsTextMode && HasEmptyBrackets(Root)) notes.Add("Empty brackets are left out.");
            var missing = node?.Ids().Where(id => id > 0).Distinct()
                              .Where(id => Db.FindCondition(id) == null).ToList() ?? [];
            if (missing.Count > 0) notes.Add($"⚠ {string.Join(", ", missing)} doesn't exist in the patches DB or the game DB – saving will be refused.");
            PreviewProblem = string.Join("\n", notes);
        }
        catch (Exception ex) when (ex is ConditionFormatException or BuilderException)
        {
            SourcePreview = CompiledPreview = SavedAsPreview = "";
            PreviewProblem = "⚠ " + ex.Message;
        }
    }

    /// <summary>
    /// Finishes: the expression for the form and the new conditions it uses, renumbered
    /// new1, new2 … in the order they appear (unused new ones are dropped).
    /// </summary>
    [RelayCommand]
    private void Ok()
    {
        ConditionNode? node;
        try
        {
            node = Current();
            CheckPlaceholders(node);
        }
        catch (Exception ex) when (ex is ConditionFormatException or BuilderException)
        {
            Show(ex.Message, isError: true);
            return;
        }

        var order = node?.Ids().Where(id => id < 0).Distinct().ToList() ?? [];
        var renumber = order.Select((old, i) => (old, now: -(long)(i + 1))).ToDictionary(p => p.old, p => p.now);
        var final = node?.MapIds(id => id < 0 ? renumber[id] : id);
        var newConditions = order.Select(old => _pending[(int)-old - 1]).ToList();

        Result = new ConditionBuilderResult(final == null ? "" : ConditionExpression.ToSource(final), newConditions);
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        CloseRequested?.Invoke(false);
    }
}
