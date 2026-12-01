using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>What a cards column holds.</summary>
public enum CardColumnType { Integer, Float, Text }

/// <summary>One column of the cards table.</summary>
public sealed record CardColumn(string Name, CardColumnType Type, bool NotNull);

/// <summary>
/// One cards row: every column by name (null = NULL). Old rows sometimes store '' in integer
/// columns; those read as NULL.
/// </summary>
public sealed class CardRow
{
    /// <summary>All 56 columns of cards, in table order (same in the game DB and the patches DB).</summary>
    public static readonly IReadOnlyList<CardColumn> Columns =
    [
        new("id", CardColumnType.Integer, true),
        new("name", CardColumnType.Text, true),
        new("character_id", CardColumnType.Integer, true),
        new("card_unique_info_id", CardColumnType.Integer, true),
        new("cost", CardColumnType.Integer, true),
        new("rarity", CardColumnType.Integer, true),
        new("hp_init", CardColumnType.Integer, true),
        new("hp_max", CardColumnType.Integer, true),
        new("atk_init", CardColumnType.Integer, true),
        new("atk_max", CardColumnType.Integer, true),
        new("def_init", CardColumnType.Integer, true),
        new("def_max", CardColumnType.Integer, true),
        new("element", CardColumnType.Integer, true),
        new("lv_max", CardColumnType.Integer, true),
        new("skill_lv_max", CardColumnType.Integer, true),
        new("grow_type", CardColumnType.Integer, true),
        new("optimal_awakening_grow_type", CardColumnType.Integer, false),
        new("price", CardColumnType.Integer, true),
        new("exp_type", CardColumnType.Integer, true),
        new("training_exp", CardColumnType.Integer, true),
        new("special_motion", CardColumnType.Integer, true),
        new("passive_skill_set_id", CardColumnType.Integer, false),
        new("leader_skill_set_id", CardColumnType.Integer, false),
        new("link_skill1_id", CardColumnType.Integer, false),
        new("link_skill2_id", CardColumnType.Integer, false),
        new("link_skill3_id", CardColumnType.Integer, false),
        new("link_skill4_id", CardColumnType.Integer, false),
        new("link_skill5_id", CardColumnType.Integer, false),
        new("link_skill6_id", CardColumnType.Integer, false),
        new("link_skill7_id", CardColumnType.Integer, false),
        new("eball_mod_min", CardColumnType.Integer, true),
        new("eball_mod_num100", CardColumnType.Integer, true),
        new("eball_mod_mid", CardColumnType.Integer, true),
        new("eball_mod_mid_num", CardColumnType.Integer, true),
        new("eball_mod_max", CardColumnType.Integer, true),
        new("eball_mod_max_num", CardColumnType.Integer, true),
        new("max_level_reward_id", CardColumnType.Integer, false),
        new("max_level_reward_type", CardColumnType.Text, false),
        new("collectable_type", CardColumnType.Integer, false),
        new("face_x", CardColumnType.Integer, true),
        new("face_y", CardColumnType.Integer, true),
        new("aura_id", CardColumnType.Integer, false),
        new("aura_scale", CardColumnType.Float, false),
        new("aura_offset_x", CardColumnType.Integer, false),
        new("aura_offset_y", CardColumnType.Integer, false),
        new("is_aura_front", CardColumnType.Integer, true),
        new("is_selling_only", CardColumnType.Integer, true),
        new("awakening_number", CardColumnType.Integer, false),
        new("resource_id", CardColumnType.Integer, false),
        new("bg_effect_id", CardColumnType.Integer, false),
        new("selling_exchange_point", CardColumnType.Integer, true),
        new("awakening_element_type", CardColumnType.Integer, false),
        new("potential_board_id", CardColumnType.Integer, false),
        new("open_at", CardColumnType.Text, true),
        new("created_at", CardColumnType.Text, true),
        new("updated_at", CardColumnType.Text, true),
    ];

    public static readonly IReadOnlyList<string> LinkSkillColumns =
        Enumerable.Range(1, 7).Select(i => $"link_skill{i}_id").ToList();

    public static CardColumn Column(string name) =>
        Columns.FirstOrDefault(c => c.Name == name) ?? throw new ArgumentException($"cards has no column {name}.", nameof(name));

    private readonly Dictionary<string, object?> _values;

    public CardRow(IReadOnlyDictionary<string, object?> values)
    {
        _values = Columns.ToDictionary(c => c.Name, c => Normalise(c, values.GetValueOrDefault(c.Name)));
    }

    public long Id => Long("id") ?? 0;
    public string Name => Text("name") ?? "";
    public long Element => Long("element") ?? 0;

    public object? this[string column] => _values.TryGetValue(column, out var v) ? v : throw new ArgumentException($"cards has no column {column}.");

    public long? Long(string column) => this[column] is { } v ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : null;
    public double? Double(string column) => this[column] is { } v ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : null;
    public string? Text(string column) => this[column] is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    /// <summary>A copy with some columns changed.</summary>
    public CardRow With(params (string Column, object? Value)[] changes)
    {
        var values = new Dictionary<string, object?>(_values);
        foreach (var (column, value) in changes)
        {
            Column(column);
            values[column] = value;
        }
        return new CardRow(values);
    }

    public IReadOnlyDictionary<string, object?> Values => _values;

    /// <summary>Same values in every column except the ones listed (e.g. updated_at).</summary>
    public bool SameAs(CardRow other, params string[] except) =>
        Columns.Where(c => !except.Contains(c.Name)).All(c => Equals(_values[c.Name], other._values[c.Name]));

    /// <summary>Integer columns as long (''/blank → NULL), float as double, text as string.</summary>
    private static object? Normalise(CardColumn column, object? value)
    {
        if (value is null or DBNull) return null;
        switch (column.Type)
        {
            case CardColumnType.Integer:
                if (value is string s)
                {
                    s = s.Trim();
                    if (s.Length == 0) return null;
                    return long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                        ? n
                        : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)d : null;
                }
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            case CardColumnType.Float:
                if (value is string f)
                {
                    f = f.Trim();
                    return f.Length == 0 ? null
                        : double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
                }
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }

    internal static CardRow Read(SqliteDataReader r)
    {
        var values = new Dictionary<string, object?>();
        for (var i = 0; i < r.FieldCount; i++) values[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
        return new CardRow(values);
    }
}

/// <summary>Card rarity when starting from scratch.</summary>
public enum CardRarity
{
    /// <summary>rarity 4</summary>
    Tur = 4,
    /// <summary>rarity 5</summary>
    Lr = 5,
}

/// <summary>
/// The from-scratch defaults (Concept.md → "Defaults from scratch") and the element rules.
/// </summary>
public static class CardDefaults
{
    /// <summary>Elements a card can have: 10–14 Super, 20–24 Extreme (AGL, TEQ, INT, STR, PHY).</summary>
    public static bool IsValidElement(long element) => element is >= 10 and <= 14 or >= 20 and <= 24;

    /// <summary>1 for Super (10–14), 2 for Extreme (20–24).</summary>
    public static long AwakeningElementType(long element) =>
        IsValidElement(element) ? element / 10 : throw new ArgumentOutOfRangeException(nameof(element), $"{element} isn't an element (10–14, 20–24).");

    /// <summary>20 + type (AGL 20 … PHY 24) on the awakened card; NULL on the base card.</summary>
    public static long? PotentialBoardId(long element, bool awakened) =>
        !IsValidElement(element) ? throw new ArgumentOutOfRangeException(nameof(element), $"{element} isn't an element (10–14, 20–24).")
        : awakened ? 20 + element % 10 : null;

    /// <summary>The columns that differ between the two cards (shown side by side).</summary>
    public static readonly IReadOnlyList<string> PerCardColumns =
    [
        "lv_max", "skill_lv_max", "grow_type", "potential_board_id",
        "hp_init", "hp_max", "atk_init", "atk_max", "def_init", "def_max",
    ];

    /// <summary>Columns the app always sets itself.</summary>
    public static readonly IReadOnlyList<string> AppColumns =
        ["id", "passive_skill_set_id", "leader_skill_set_id", "optimal_awakening_grow_type", "created_at", "updated_at"];

    /// <summary>
    /// Both cards of a new mod from scratch: <c>modID×10</c> (base) and <c>modID×10+1</c> (awakened).
    /// Stats start at 0; visuals at their defaults; resource_id NULL; open_at = now.
    /// </summary>
    public static (CardRow Base, CardRow Awakened) Create(long modId, CardRarity rarity, long element,
        long characterId, long cardUniqueInfoId, string name, string now)
    {
        if (!IsValidElement(element)) throw new ArgumentOutOfRangeException(nameof(element), $"{element} isn't an element (10–14, 20–24).");
        var lr = rarity == CardRarity.Lr;

        CardRow Make(bool awakened) => new(new Dictionary<string, object?>
        {
            ["id"] = IdAllocator.CardId(modId, awakened),
            ["name"] = name,
            ["character_id"] = characterId,
            ["card_unique_info_id"] = cardUniqueInfoId,
            ["cost"] = lr ? 77L : 58L,
            ["rarity"] = (long)rarity,
            ["hp_init"] = 0L, ["hp_max"] = 0L,
            ["atk_init"] = 0L, ["atk_max"] = 0L,
            ["def_init"] = 0L, ["def_max"] = 0L,
            ["element"] = element,
            ["lv_max"] = lr ? 150L : awakened ? 120L : 100L,
            ["skill_lv_max"] = lr ? 20L : 10L,
            ["grow_type"] = lr ? 50L : awakened ? 41L : 40L,
            ["optimal_awakening_grow_type"] = null,
            ["price"] = lr ? 50176L : 29466L,
            ["exp_type"] = lr ? 25L : 15L,
            ["training_exp"] = lr ? 7980L : 6045L,
            ["special_motion"] = 1L,
            ["passive_skill_set_id"] = modId,
            ["leader_skill_set_id"] = modId,
            ["eball_mod_min"] = 40L,
            ["eball_mod_num100"] = lr ? 3L : 4L,
            ["eball_mod_mid"] = lr ? 150L : 0L,
            ["eball_mod_mid_num"] = lr ? 12L : 0L,
            ["eball_mod_max"] = lr ? 200L : 140L,
            ["eball_mod_max_num"] = lr ? 24L : 12L,
            ["max_level_reward_id"] = 1L,
            ["max_level_reward_type"] = "1",
            ["collectable_type"] = 1L,
            ["face_x"] = 0L, ["face_y"] = 0L,
            ["is_aura_front"] = 0L,
            ["is_selling_only"] = 0L,
            ["awakening_number"] = null,
            ["resource_id"] = null,
            ["selling_exchange_point"] = 15000L,
            ["awakening_element_type"] = AwakeningElementType(element),
            ["potential_board_id"] = PotentialBoardId(element, awakened),
            ["open_at"] = now,
            ["created_at"] = now,
            ["updated_at"] = now,
        });

        return (Make(false), Make(true));
    }
}

public sealed partial class PatchDb
{
    private const string CardsTable = "cards";

    /// <summary>The mod's two cards (null where missing): modID×10 and modID×10+1.</summary>
    public (CardRow? Base, CardRow? Awakened) GetCards(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, CardsTable)) return (null, null);
        CardRow? Get(long id) => Sql.Query(conn, "SELECT * FROM cards WHERE id = $id", CardRow.Read, ("$id", id)).SingleOrDefault();
        return (Get(IdAllocator.BaseCardId(modId)), Get(IdAllocator.AwakenedCardId(modId)));
    }

    /// <summary>True when leader_skill_sets has a row with the mod ID (the cards point to it).</summary>
    public bool HasLeaderSkillSet(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return Sql.TableExists(conn, "leader_skill_sets") &&
               Sql.Scalar<long>(conn, "SELECT count(*) FROM leader_skill_sets WHERE id = $id", ("$id", modId)) > 0;
    }

    /// <summary>
    /// Why the mod's cards can't be created, or null: a card ID already exists in either DB.
    /// Never overwrites a card.
    /// </summary>
    public string? CardIdProblem(long modId)
    {
        var ids = new[] { IdAllocator.BaseCardId(modId), IdAllocator.AwakenedCardId(modId) };
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, CardsTable)) return "The patches DB has no cards table.";
        var mine = Sql.Ids(conn, CardsTable).ToHashSet();
        var game = _game.IdsIn(CardsTable).ToHashSet();
        var problems = new List<string>();
        foreach (var id in ids)
        {
            if (game.Contains(id)) problems.Add($"card {id} already exists in the game DB");
            if (mine.Contains(id)) problems.Add($"card {id} already exists in the patches DB");
        }
        return problems.Count == 0 ? null : $"Can't create the cards: {string.Join("; ", problems)}. Nothing was changed.";
    }

    /// <summary>
    /// Creates both cards from scratch (TUR or LR defaults, element rules) in one save:
    /// backup first, one transaction. Refuses if either card ID exists in either DB.
    /// </summary>
    public (CardRow Base, CardRow Awakened) CreateCards(long modId, CardRarity rarity, long element,
        long characterId, long cardUniqueInfoId, string name)
    {
        RequireMod(modId);
        name = RequireCardName(name);
        if (!CardDefaults.IsValidElement(element)) throw new PatchDbException($"{element} isn't an element (10–14 Super, 20–24 Extreme).");
        if (CardIdProblem(modId) is { } problem) throw new PatchDbException(problem);

        var (c0, c1) = CardDefaults.Create(modId, rarity, element, characterId, cardUniqueInfoId, name, _clock.Timestamp());
        Save(conn =>
        {
            InsertCard(conn, c0);
            InsertCard(conn, c1);
        });
        return GetCardsOrThrow(modId);
    }

    /// <summary>
    /// Writes both cards in one save (backup first, one transaction). The app's own columns are kept
    /// (id, passive/leader skill set = mod ID, optimal_awakening_grow_type NULL, created_at) and
    /// updated_at becomes now. Returns false, writing nothing, when nothing changed.
    /// </summary>
    public bool UpdateCards(long modId, CardRow newBase, CardRow newAwakened)
    {
        RequireMod(modId);
        var (old0, old1) = GetCards(modId);
        if (old0 == null || old1 == null) throw new PatchDbException($"Mod {modId} has no cards yet.");

        CardRow Prepare(CardRow input, CardRow old, bool awakened)
        {
            var row = input.With(
                ("id", IdAllocator.CardId(modId, awakened)),
                ("passive_skill_set_id", modId),
                ("leader_skill_set_id", modId),
                ("optimal_awakening_grow_type", null),
                ("created_at", old.Text("created_at")),
                ("updated_at", old.Text("updated_at")));
            ValidateCard(row);
            return row;
        }

        var new0 = Prepare(newBase, old0, false);
        var new1 = Prepare(newAwakened, old1, true);
        if (new0.SameAs(old0) && new1.SameAs(old1)) return false;

        var now = _clock.Timestamp();
        Save(conn =>
        {
            UpdateCard(conn, new0.With(("updated_at", now)));
            UpdateCard(conn, new1.With(("updated_at", now)));
        });
        return true;
    }

    /// <summary>Deletes both card rows of the mod (nothing else), backup first.</summary>
    public void DeleteCards(long modId)
    {
        RequireMod(modId);
        Save(conn => Sql.Execute(conn, "DELETE FROM cards WHERE id IN ($a, $b)",
            ("$a", IdAllocator.BaseCardId(modId)), ("$b", IdAllocator.AwakenedCardId(modId))));
    }

    private (CardRow, CardRow) GetCardsOrThrow(long modId)
    {
        var (c0, c1) = GetCards(modId);
        return (c0 ?? throw new PatchDbException("The base card wasn't written."), c1 ?? throw new PatchDbException("The awakened card wasn't written."));
    }

    private static string RequireCardName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw new PatchDbException("The card name can't be empty.") : name.Trim();

    /// <summary>Required columns present, a real element, no link skill twice.</summary>
    private static void ValidateCard(CardRow row)
    {
        RequireCardName(row.Name);
        foreach (var c in CardRow.Columns.Where(c => c.NotNull))
            if (row[c.Name] == null) throw new PatchDbException($"Card {row.Id}: {c.Name} can't be empty.");
        if (!CardDefaults.IsValidElement(row.Element))
            throw new PatchDbException($"Card {row.Id}: {row.Element} isn't an element (10–14 Super, 20–24 Extreme).");
        var links = CardRow.LinkSkillColumns.Select(row.Long).OfType<long>().ToList();
        var twice = links.GroupBy(l => l).FirstOrDefault(g => g.Count() > 1);
        if (twice != null) throw new PatchDbException($"Link skill {twice.Key} is chosen more than once.");
    }

    private static void InsertCard(SqliteConnection conn, CardRow row)
    {
        ValidateCard(row);
        var names = CardRow.Columns.Select(c => c.Name).ToList();
        Sql.Execute(conn,
            $"INSERT INTO cards ({string.Join(", ", names.Select(n => $"\"{n}\""))}) VALUES ({string.Join(", ", names.Select((_, i) => $"$p{i}"))})",
            names.Select((n, i) => ($"$p{i}", row[n])).ToArray());
    }

    private static void UpdateCard(SqliteConnection conn, CardRow row)
    {
        var names = CardRow.Columns.Select(c => c.Name).Where(n => n != "id").ToList();
        var args = names.Select((n, i) => ($"$p{i}", row[n])).Append(("$id", (object?)row.Id)).ToArray();
        var changed = Sql.Execute(conn,
            $"UPDATE cards SET {string.Join(", ", names.Select((n, i) => $"\"{n}\" = $p{i}"))} WHERE id = $id", args);
        if (changed != 1) throw new PatchDbException($"Card {row.Id} wasn't found.");
    }
}
