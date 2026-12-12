using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>
/// One plain cards column in the form. Shared columns use <see cref="Base"/> only and are written
/// to both cards; per-card columns show the base card (0) and the awakened card (1) side by side.
/// </summary>
public sealed partial class CardField(CardColumn column, string label, string help, bool perCard) : ObservableObject
{
    public CardColumn Column { get; } = column;
    public string Name => Column.Name;
    public string Label { get; } = label;
    public string Help { get; } = help;
    public bool PerCard { get; } = perCard;
    public bool CanBeEmpty => !Column.NotNull;

    [ObservableProperty] public partial string Base { get; set; } = "";
    [ObservableProperty] public partial string Awakened { get; set; } = "";

    public static string Show(object? value) => value switch
    {
        null => "",
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>The typed text as a column value, or an error.</summary>
    public (object? Value, string? Error) Parse(string text, string which)
    {
        var t = text.Trim();
        if (t.Length == 0)
            return CanBeEmpty ? (null, null) : (null, $"{Label}{which} can't be empty.");
        switch (Column.Type)
        {
            case CardColumnType.Integer:
                return long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                    ? (n, null) : (null, $"{Label}{which} must be a whole number.");
            case CardColumnType.Float:
                return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    ? (d, null) : (null, $"{Label}{which} must be a number.");
            default:
                return (t, null);
        }
    }
}

/// <summary>A group of fields in the form ("Card", "Per card", "Ki", "Visuals").</summary>
public sealed record CardFieldGroup(string Title, string Note, IReadOnlyList<CardField> Fields, bool PerCard, bool StartsCollapsed);

/// <summary>One of the seven link skill slots.</summary>
public sealed partial class LinkSlot(int number) : ObservableObject
{
    public int Number { get; } = number;
    public string Column => $"link_skill{Number}_id";
    public string Label => $"Link {Number}";
    [ObservableProperty] public partial long? SelectedId { get; set; }
}

/// <summary>
/// The Card tab: both cards of the mod (modID×10 base, modID×10+1 awakened). Without cards it offers
/// "Create cards" (TUR or LR from scratch, with element, character and card identity). Shared fields
/// are entered once and written to both cards; per-card fields side by side.
/// </summary>
public sealed partial class CardEditorViewModel : ObservableObject
{
    public const string FieldName = "name";
    public const string FieldCharacter = "character_id";
    public const string FieldUniqueInfo = "card_unique_info_id";
    public const string FieldElement = "element";
    public const string FieldIdentityName = "identity_name";
    public const string FieldIdentityKana = "identity_kana";

    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private CardRow? _loaded0;
    private CardRow? _loaded1;
    private bool _loading;

    public CardEditorViewModel(AppServices services, IDialogService dialogs, long modId)
    {
        _services = services;
        _dialogs = dialogs;
        ModId = modId;
        BaseCardId = IdAllocator.BaseCardId(modId);
        AwakenedCardId = IdAllocator.AwakenedCardId(modId);
        Groups = BuildGroups();
        LinkSlots = new ObservableCollection<LinkSlot>(Enumerable.Range(1, 7).Select(i => new LinkSlot(i)));
        Load();
    }

    private PatchDb Db => _services.Db ?? throw new PatchDbException("No patches DB is open.");

    public long ModId { get; }
    public long BaseCardId { get; }
    public long AwakenedCardId { get; }
    public string CardIdsText => $"Cards {BaseCardId} (base) and {AwakenedCardId} (awakened)";

    // ------------------------------------------------------------------ pick lists

    public IPickList? Characters => _services.Game?.Characters;
    public IPickList? CardUniqueInfos => _services.Game?.CardUniqueInfos;
    public IPickList? LinkSkills => _services.Game?.LinkSkills;
    public IPickList? Elements => _services.Codes.Has(CodeKind.Element) ? _services.Codes.Elements : null;

    // ------------------------------------------------------------------ state

    /// <summary>Both cards exist: the edit form shows. Otherwise "Create cards".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCards))]
    public partial bool HasCards { get; private set; }

    public bool HasNoCards => !HasCards;

    /// <summary>Only one of the two cards exists (made outside the app): explained, and Remove is offered.</summary>
    [ObservableProperty] public partial string PartialCardsText { get; private set; } = "";

    /// <summary>"Leader skill not made yet – …" when leader_skill_sets has no row for the mod.</summary>
    [ObservableProperty] public partial string LeaderSkillNote { get; private set; } = "";

    /// <summary>Shows or hides the "leader skill not made yet" note (after the Leader Skill tab creates or removes it).</summary>
    public void RefreshLeaderSkillNote() =>
        LeaderSkillNote = Db.HasLeaderSkillSet(Db.LeaderSetIdFor(ModId)) ? ""
            : $"Leader skill not made yet – comes in the Leader Skill tab. The cards already point to leader_skill_set_id {Db.LeaderSetIdFor(ModId)}.";

    public void Load()
    {
        var (c0, c1) = Db.GetCards(ModId);
        _loaded0 = c0;
        _loaded1 = c1;
        HasCards = c0 != null && c1 != null;
        PartialCardsText = (c0 == null) == (c1 == null) ? ""
            : $"Only card {(c0 != null ? BaseCardId : AwakenedCardId)} exists; the other is missing. Remove it, then create both cards.";
        RefreshLeaderSkillNote();
        LoadIdentity();
        if (HasCards) FillForm(c0!, c1!);
        else UpdateDetails();
        RemoveCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        GiveOwnIdentityCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ own card identity (V3.2)

    private CardIdentity? _ownIdentity;

    /// <summary>Both cards use the mod's own identity row: its name / kana are edited here, saved with the cards.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GiveOwnIdentityCommand))]
    public partial bool HasOwnIdentity { get; private set; }

    [ObservableProperty] public partial string IdentityName { get; set; } = "";
    [ObservableProperty] public partial string IdentityKana { get; set; } = "";

    /// <summary>Where the own identity was copied from (mods.json), e.g. "Copied from official identity 594 …".</summary>
    [ObservableProperty] public partial string IdentityNote { get; private set; } = "";

    partial void OnIdentityNameChanged(string value) { if (_focused == FieldIdentityName) UpdateDetails(); }
    partial void OnIdentityKanaChanged(string value) { if (_focused == FieldIdentityKana) UpdateDetails(); }

    private void LoadIdentity()
    {
        HasOwnIdentity = Db.UsesOwnIdentity(ModId);
        _ownIdentity = HasOwnIdentity ? Db.GetOwnIdentity(ModId) : null;
        IdentityName = _ownIdentity?.Name ?? "";
        IdentityKana = _ownIdentity?.Kana ?? "";
        var owner = Db.FindOwner(ModId);
        IdentityNote = HasOwnIdentity ? $"Its own identity {ModId}. {owner?.Form?.IdentityFrom ?? owner?.Mod.IdentityFrom ?? ""}".Trim() : "";
    }

    private bool IdentityChanged => _ownIdentity != null &&
        (IdentityName.Trim() != _ownIdentity.Name || (IdentityKana.Trim().Length == 0 ? null : IdentityKana.Trim()) != _ownIdentity.Kana);

    private bool CanGiveOwnIdentity() => HasCards && !HasOwnIdentity;

    /// <summary>Duplicates the identity the cards use into the mod's own row (+ its set relations) and re-points both cards.</summary>
    [RelayCommand(CanExecute = nameof(CanGiveOwnIdentity))]
    private void GiveOwnIdentity()
    {
        if (HasUnsavedChanges && !_dialogs.Confirm("The cards have unsaved changes; they'll be put back to the saved cards. Go on?", "Unsaved changes"))
            return;
        if (!_dialogs.Confirm(
                $"Give {(Db.FindOwner(ModId)?.IsForm == true ? "this form" : "this mod")} its own card identity?\n" +
                $"Identity {CardUniqueInfoId} (name, kana and set relations) is copied into card_unique_infos {ModId}, and both cards are pointed at it. " +
                "The original identity isn't changed.\n(A backup is made first.)", "Own identity"))
            return;
        string note = "";
        if (!Run(() => note = Db.GiveOwnIdentity(ModId))) return;
        Load();
        Show($"Cards {BaseCardId} and {AwakenedCardId} now use their own identity {ModId}. {note}", isError: false);
    }

    // ------------------------------------------------------------------ create from scratch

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

    /// <summary>The own card identity's name (V3.2); follows the card name unless typed by hand.</summary>
    [ObservableProperty] public partial string NewIdentityName { get; set; } = "";

    partial void OnNewNameChanged(string? oldValue, string newValue)
    {
        if (NewIdentityName.Trim().Length == 0 || NewIdentityName.Trim() == (oldValue ?? "").Trim()) NewIdentityName = newValue;
    }

    /// <summary>Creates both cards from scratch in one save (backup first). Refuses if a card ID exists.</summary>
    [RelayCommand]
    private void CreateCards()
    {
        if (NewElementId is not { } element || !CardDefaults.IsValidElement(element))
        {
            Show("Choose an element (10–14 Super, 20–24 Extreme).", isError: true);
            return;
        }
        if (NewCharacterId is not { } character) { Show("Choose a character.", isError: true); return; }
        if (NewName.Trim().Length == 0) { Show("Type the card name.", isError: true); return; }
        if (NewIdentityName.Trim().Length == 0) { Show("Type the card identity name.", isError: true); return; }

        if (!Run(() => Db.CreateCards(ModId, NewIsLr ? CardRarity.Lr : CardRarity.Tur, element, character, NewIdentityName, NewName)))
            return;
        Load();
        Show($"Created {(NewIsLr ? "LR" : "TUR")} cards {BaseCardId} and {AwakenedCardId}.", isError: false);
    }

    // ------------------------------------------------------------------ the form

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial long? CharacterId { get; set; }
    [ObservableProperty] public partial long? CardUniqueInfoId { get; set; }
    [ObservableProperty] public partial long? ElementId { get; set; }

    public ObservableCollection<LinkSlot> LinkSlots { get; }
    public IReadOnlyList<CardFieldGroup> Groups { get; }

    private IEnumerable<CardField> AllFields => Groups.SelectMany(g => g.Fields);
    private CardField Field(string column) => AllFields.First(f => f.Name == column);

    partial void OnCardUniqueInfoIdChanged(long? oldValue, long? newValue)
    {
        if (!_loading) Name = FollowName(Name, oldValue, newValue);
        if (_focused == FieldUniqueInfo) UpdateDetails();
    }

    partial void OnCharacterIdChanged(long? value) { if (_focused == FieldCharacter) UpdateDetails(); }

    /// <summary>
    /// A new element updates awakening_element_type and the awakened card's potential_board_id,
    /// unless they were changed by hand (no longer the old element's values).
    /// </summary>
    partial void OnElementIdChanged(long? oldValue, long? newValue)
    {
        if (_loading || newValue is not { } element || !CardDefaults.IsValidElement(element)) return;
        var aet = Field("awakening_element_type");
        var board = Field("potential_board_id");
        bool Follows(string text, long? derived) =>
            text.Trim().Length == 0 || oldValue is not { } old || !CardDefaults.IsValidElement(old) || text.Trim() == CardField.Show(derived);

        if (Follows(aet.Base, oldValue is { } o1 && CardDefaults.IsValidElement(o1) ? CardDefaults.AwakeningElementType(o1) : null))
            aet.Base = CardField.Show(CardDefaults.AwakeningElementType(element));
        if (Follows(board.Awakened, oldValue is { } o2 && CardDefaults.IsValidElement(o2) ? CardDefaults.PotentialBoardId(o2, true) : null))
            board.Awakened = CardField.Show(CardDefaults.PotentialBoardId(element, true));
        if (board.Base.Trim().Length > 0 && oldValue is { } o3 && CardDefaults.IsValidElement(o3) && board.Base.Trim() == CardField.Show(CardDefaults.PotentialBoardId(o3, false)))
            board.Base = "";
        if (_focused == FieldElement) UpdateDetails();
    }

    /// <summary>The name follows the card identity's name unless it was typed by hand.</summary>
    private string FollowName(string current, long? oldId, long? newId)
    {
        var list = _services.Game?.CardUniqueInfos;
        if (list == null || newId is not { } id || list.Find(id) is not { } item) return current;
        var oldName = oldId is { } o ? list.NameOf(o) : "";
        return current.Trim().Length == 0 || current.Trim() == oldName ? item.Name : current;
    }

    private void FillForm(CardRow c0, CardRow c1)
    {
        _loading = true;
        try
        {
            Name = c0.Name;
            CharacterId = c0.Long("character_id");
            CardUniqueInfoId = c0.Long("card_unique_info_id");
            ElementId = c0.Long("element");
            foreach (var slot in LinkSlots) slot.SelectedId = c0.Long(slot.Column);
            foreach (var f in AllFields)
            {
                f.Base = CardField.Show(c0[f.Name]);
                f.Awakened = f.PerCard ? CardField.Show(c1[f.Name]) : "";
            }
        }
        finally { _loading = false; }
        UpdateDetails();
    }

    /// <summary>The form as the two cards (starting from the loaded rows), or the first problem.</summary>
    public (CardRow Base, CardRow Awakened)? BuildRows(out string? error)
    {
        error = null;
        if (_loaded0 == null || _loaded1 == null) { error = "The mod has no cards."; return null; }
        if (Name.Trim().Length == 0) { error = "The card name can't be empty."; return null; }
        if (HasOwnIdentity && IdentityName.Trim().Length == 0) { error = "The card identity name can't be empty."; return null; }
        if (CharacterId is not { } character) { error = "Choose a character."; return null; }
        if (CardUniqueInfoId is not { } unique) { error = "Choose the card identity (card_unique_info)."; return null; }
        if (ElementId is not { } element || !CardDefaults.IsValidElement(element)) { error = "Choose an element (10–14 Super, 20–24 Extreme)."; return null; }
        var twice = LinkSlots.Where(s => s.SelectedId != null).GroupBy(s => s.SelectedId).FirstOrDefault(g => g.Count() > 1);
        if (twice != null)
        {
            error = $"Link skill {twice.Key} ({_services.Game?.LinkSkills.NameOf(twice.Key!.Value)}) is chosen more than once.";
            return null;
        }

        var shared = new List<(string, object?)>
        {
            ("name", Name.Trim()), ("character_id", character), ("card_unique_info_id", unique), ("element", element),
        };
        shared.AddRange(LinkSlots.Select(s => (s.Column, (object?)s.SelectedId)));
        var only0 = new List<(string, object?)>();
        var only1 = new List<(string, object?)>();
        foreach (var f in AllFields)
        {
            var (v0, e0) = f.Parse(f.Base, f.PerCard ? " (0 card)" : "");
            if (e0 != null) { error = e0; return null; }
            if (!f.PerCard) { shared.Add((f.Name, v0)); continue; }
            var (v1, e1) = f.Parse(f.Awakened, " (1 card)");
            if (e1 != null) { error = e1; return null; }
            only0.Add((f.Name, v0));
            only1.Add((f.Name, v1));
        }
        return (_loaded0.With([.. shared, .. only0]), _loaded1.With([.. shared, .. only1]));
    }

    /// <summary>The form differs from the saved cards (or can't be read).</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            if (!HasCards || _loaded0 == null || _loaded1 == null) return false;
            var rows = BuildRows(out _);
            return rows is not { } r || !r.Base.SameAs(_loaded0) || !r.Awakened.SameAs(_loaded1) || IdentityChanged;
        }
    }

    private bool CanEdit() => HasCards;

    /// <summary>Writes both cards in one save (backup first). Nothing changed → nothing written.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Save()
    {
        if (BuildRows(out var error) is not { } rows)
        {
            Show(error!, isError: true);
            return;
        }
        var changed = false;
        if (!Run(() => changed = Db.UpdateCards(ModId, rows.Base, rows.Awakened,
                HasOwnIdentity ? IdentityName : null, HasOwnIdentity ? IdentityKana : null))) return;
        Load();
        Show(changed ? $"Saved cards {BaseCardId} and {AwakenedCardId}." : "No changes to save.", isError: false);
    }

    /// <summary>Puts the form back to the saved cards.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Revert()
    {
        Load();
        Message = "";
    }

    private bool CanRemove() => _loaded0 != null || _loaded1 != null;

    /// <summary>Deletes both card rows (nothing else), after asking. Backup first.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        if (!_dialogs.Confirm($"Delete cards {BaseCardId} and {AwakenedCardId}?\nOnly the two cards rows are removed; the passive and everything else stay.\n(A backup is made first.)",
                "Remove cards"))
            return;
        if (!Run(() => Db.DeleteCards(ModId))) return;
        Load();
        Show($"Removed cards {BaseCardId} and {AwakenedCardId}.", isError: false);
    }

    // ------------------------------------------------------------------ details panel

    private string _focused = FieldName;

    [ObservableProperty] public partial string DetailsTitle { get; private set; } = "";
    [ObservableProperty] public partial string DetailsText { get; private set; } = "";
    [ObservableProperty] public partial string DetailsValue { get; private set; } = "";

    /// <summary>Called by the view with the focused field's column name.</summary>
    public void FocusField(string column)
    {
        _focused = column;
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        var game = _services.Game;
        string Named(IPickList? list, long? id) => id is { } v ? list?.FindItem(v)?.Display ?? $"{v} {list?.MissingText}" : "(none chosen)";

        switch (_focused)
        {
            case FieldName:
                Set("Name (name)", "The card's name in the game. Starts as the card identity's name; type to change it.", Name);
                break;
            case FieldCharacter:
                Set("Character (character_id)", "Which character this card is (characters in the game DB). Search by name or ID.",
                    Named(game?.Characters, CharacterId));
                break;
            case FieldUniqueInfo:
                Set("Card identity (card_unique_info_id)",
                    "The card's name/identity (card_unique_infos in the game DB). Choosing one fills in the name unless you typed your own.",
                    Named(game?.CardUniqueInfos, CardUniqueInfoId));
                break;
            case FieldIdentityName:
                Set("Identity name (card_unique_infos.name)",
                    $"The name of this mod's own card identity (card_unique_infos {ModId}), which both cards use. Saved with Save card changes.",
                    HasCards ? IdentityName : NewIdentityName);
                break;
            case FieldIdentityKana:
                Set("Identity kana (card_unique_infos.kana)", "The identity's kana (reading). Empty = NULL. Saved with Save card changes.",
                    IdentityKana.Trim().Length == 0 ? "NULL" : IdentityKana);
                break;
            case FieldElement:
                Set("Element (element)",
                    "The card's type: 10–14 Super, 20–24 Extreme (AGL, TEQ, INT, STR, PHY). Changing it updates awakening_element_type and the 1 card's potential_board_id, unless you changed those by hand.",
                    Named(Elements, ElementId));
                break;
            default:
                if (_focused.StartsWith("link_skill", StringComparison.Ordinal) && LinkSlots.FirstOrDefault(s => s.Column == _focused) is { } slot)
                {
                    var item = slot.SelectedId is { } id ? game?.LinkSkills.Find(id) : null;
                    Set($"{slot.Label} ({slot.Column})",
                        "Link skills 1–7 from the game DB (link_skills). Each can be chosen once; empty slots are saved as NULL." +
                        (item != null && item.Detail.Length > 0 ? $"\n\n{item.Detail}" : ""),
                        Named(game?.LinkSkills, slot.SelectedId));
                }
                else if (AllFields.FirstOrDefault(f => f.Name == _focused) is { } field)
                {
                    Set($"{field.Label} ({field.Name})", field.Help,
                        field.PerCard ? $"0 card: {Blank(field.Base)}   ·   1 card: {Blank(field.Awakened)}" : Blank(field.Base));
                }
                break;
        }

        void Set(string title, string text, string value)
        {
            DetailsTitle = title;
            DetailsText = text;
            DetailsValue = value;
        }

        static string Blank(string s) => s.Trim().Length == 0 ? "NULL" : s.Trim();
    }

    // ------------------------------------------------------------------ messages

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    /// <summary>Shows a message on the Card tab (e.g. what a copy wrote).</summary>
    public void ShowMessage(string message, bool isError = false) => Show(message, isError);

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

    // ------------------------------------------------------------------ field layout

    private static IReadOnlyList<CardFieldGroup> BuildGroups()
    {
        CardField F(string column, string label, string help, bool perCard = false) =>
            new(CardRow.Column(column), label, help, perCard);

        return
        [
            new("Card", "Written to both cards.",
            [
                F("rarity", "Rarity", "4 = TUR, 5 = LR. Set from TUR/LR when the cards are made."),
                F("cost", "Cost", "Team cost. Default TUR 58, LR 77."),
                F("awakening_element_type", "Awakening element type",
                    "1 for Super (10–14), 2 for Extreme (20–24). Follows the element unless changed by hand."),
                F("price", "Price", "Zeni when sold. Default TUR 29466, LR 50176."),
                F("exp_type", "EXP type", "Default TUR 15, LR 25."),
                F("training_exp", "Training EXP", "EXP given when used for training. Default TUR 6045, LR 7980."),
                F("selling_exchange_point", "Selling exchange points", "Default 15000."),
                F("is_selling_only", "Selling only", "0 = no (default), 1 = yes."),
                F("collectable_type", "Collectable type", "Default 1."),
                F("max_level_reward_id", "Max level reward ID", "Default 1."),
                F("max_level_reward_type", "Max level reward type", "Text column. Default \"1\"."),
                F("awakening_number", "Awakening number", "Default empty (NULL)."),
                F("open_at", "Open at", "When the card becomes available (yyyy-MM-dd HH:mm:ss). Set to the time the cards were made; editable."),
            ], PerCard: false, StartsCollapsed: false),
            new("Per card", "0 card (base) | 1 card (awakened).",
            [
                F("lv_max", "Max level", "TUR: 100 on the 0 card, 120 on the 1 card. LR: 150 on both.", true),
                F("skill_lv_max", "Max SA level", "TUR 10, LR 20.", true),
                F("grow_type", "Grow type", "TUR: 40 on the 0 card, 41 on the 1 card. LR: 50 on both.", true),
                F("potential_board_id", "Potential board",
                    "Hidden potential board: 20 + type (AGL 20 … PHY 24) on the 1 card, empty (NULL) on the 0 card. Follows the element unless changed by hand.", true),
                F("hp_init", "HP at level 1", "Base HP. Starts at 0; type the card's stats.", true),
                F("hp_max", "HP at max level", "Starts at 0.", true),
                F("atk_init", "ATK at level 1", "Starts at 0.", true),
                F("atk_max", "ATK at max level", "Starts at 0.", true),
                F("def_init", "DEF at level 1", "Starts at 0.", true),
                F("def_max", "DEF at max level", "Starts at 0.", true),
            ], PerCard: true, StartsCollapsed: false),
            new("Ki multiplier", "Written to both cards.",
            [
                F("eball_mod_min", "eball_mod_min", "Ki multiplier at the lowest Ki (%). Default 40."),
                F("eball_mod_num100", "eball_mod_num100", "Ki needed for 100%. Default TUR 4, LR 3."),
                F("eball_mod_mid", "eball_mod_mid", "Mid Ki multiplier (%). Default TUR 0, LR 150."),
                F("eball_mod_mid_num", "eball_mod_mid_num", "Ki for the mid multiplier. Default TUR 0, LR 12."),
                F("eball_mod_max", "eball_mod_max", "Ki multiplier at max Ki (%). Default TUR 140, LR 200."),
                F("eball_mod_max_num", "eball_mod_max_num", "Max Ki. Default TUR 12, LR 24."),
            ], PerCard: false, StartsCollapsed: false),
            new("Visuals", "Written to both cards. Plain numbers.",
            [
                F("special_motion", "Special motion", "Default 1."),
                F("face_x", "Face X", "Where the face is in the art (thumbnails). Default 0."),
                F("face_y", "Face Y", "Default 0."),
                F("aura_id", "Aura ID", "Empty = none."),
                F("aura_scale", "Aura scale", "A number like 1.5. Empty = none."),
                F("aura_offset_x", "Aura offset X", "Empty = none."),
                F("aura_offset_y", "Aura offset Y", "Empty = none."),
                F("is_aura_front", "Aura in front", "0 = behind (default), 1 = in front."),
                F("bg_effect_id", "Background effect ID", "Empty = none."),
                F("resource_id", "Resource ID", "Card whose artwork to use; empty = this card's own."),
            ], PerCard: false, StartsCollapsed: true),
        ];
    }
}
