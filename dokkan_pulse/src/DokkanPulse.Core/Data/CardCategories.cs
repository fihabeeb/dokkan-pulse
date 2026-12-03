using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>One category row of a card: card_card_categories.</summary>
public sealed record CardCategoryRow(long Id, long CardId, long CategoryId, long Num);

/// <summary>A mod's category list as stored: the 0 card's and the 1 card's lists (category IDs in num order).</summary>
public sealed record ModCategories(IReadOnlyList<long> Base, IReadOnlyList<long> Awakened, IReadOnlyList<CardCategoryRow> Rows)
{
    /// <summary>True if both cards have the same categories in the same order.</summary>
    public bool Same => Base.SequenceEqual(Awakened);
}

/// <summary>
/// V2.3: card_card_categories. Both cards get the same ordered list; rows use the prefix scheme
/// counted across both cards (0 card: modID … (n-1)modID, 1 card: n·modID … (2n-1)modID), num = 1…n.
/// </summary>
public sealed partial class PatchDb
{
    public const string CardCategoriesTable = "card_card_categories";

    /// <summary>The categories of both cards of the mod, in num order.</summary>
    public ModCategories GetCategories(long modId)
    {
        var c0 = IdAllocator.BaseCardId(modId);
        var c1 = IdAllocator.AwakenedCardId(modId);
        var rows = new List<CardCategoryRow>();
        using var conn = Sql.Open(Path, readOnly: true);
        if (Sql.TableExists(conn, CardCategoriesTable))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, card_id, card_category_id, num FROM card_card_categories WHERE card_id IN ($a, $b) ORDER BY card_id, num, id";
            cmd.Parameters.AddWithValue("$a", c0);
            cmd.Parameters.AddWithValue("$b", c1);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                rows.Add(new CardCategoryRow(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3) ? 0 : r.GetInt64(3)));
        }
        return new ModCategories(
            rows.Where(x => x.CardId == c0).Select(x => x.CategoryId).ToList(),
            rows.Where(x => x.CardId == c1).Select(x => x.CategoryId).ToList(),
            rows);
    }

    /// <summary>The row IDs a list of <paramref name="count"/> categories gets: 0 card first, then the 1 card.</summary>
    public static IReadOnlyList<long> CategoryRowIds(long modId, int count) =>
        Enumerable.Range(0, count * 2).Select(i => IdAllocator.IdFor(modId, i)).ToList();

    /// <summary>
    /// Why the list can't be written, or null. Categories must be official (game DB) unless the cards
    /// already have them; no duplicates; every new row ID must be free in both DBs (this mod's own
    /// current rows are replaced, so they don't count).
    /// </summary>
    public string? CategoriesProblem(long modId, IReadOnlyList<long> categoryIds)
    {
        var dup = categoryIds.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dup.Count > 0) return $"Category {string.Join(", ", dup)} is in the list more than once.";

        var current = GetCategories(modId);
        var kept = current.Base.Concat(current.Awakened).ToHashSet();
        var unofficial = categoryIds.Where(id => _game.CardCategories.Find(id) == null && !kept.Contains(id)).ToList();
        if (unofficial.Count > 0) return $"Category {string.Join(", ", unofficial)} isn't an official category (game DB card_categories).";

        var ownRows = current.Rows.Select(x => x.Id).ToHashSet();
        var newIds = CategoryRowIds(modId, categoryIds.Count);
        var game = _game.IdsIn(CardCategoriesTable).ToHashSet();
        HashSet<long> mine;
        using (var conn = Sql.Open(Path, readOnly: true))
        {
            if (!Sql.TableExists(conn, CardCategoriesTable)) return "The patches DB has no card_card_categories table.";
            mine = Sql.Ids(conn, CardCategoriesTable).ToHashSet();
        }
        var clashes = new List<string>();
        foreach (var id in newIds)
        {
            if (game.Contains(id)) clashes.Add($"{id} (game DB)");
            if (mine.Contains(id) && !ownRows.Contains(id)) clashes.Add($"{id} (patches DB)");
        }
        if (clashes.Count == 0) return null;
        var more = clashes.Count > 5 ? $" and {clashes.Count - 5} more" : "";
        return $"Can't save the categories: card_card_categories row {string.Join(", ", clashes.Take(5))}{more} already exists. Nothing was changed.";
    }

    /// <summary>
    /// Writes the ordered list to both cards in one save (backup first, one transaction): the mod's old
    /// category rows are deleted and the new ones written with num 1…n and prefix IDs. Returns false
    /// (nothing written) if both cards already have exactly this list.
    /// </summary>
    public bool SetCategories(long modId, IReadOnlyList<long> categoryIds)
    {
        RequireMod(modId);
        var (c0, c1) = GetCards(modId);
        if (c0 == null || c1 == null) throw new PatchDbException("Create the cards first: categories belong to both cards.");

        var current = GetCategories(modId);
        if (current.Base.SequenceEqual(categoryIds) && current.Awakened.SequenceEqual(categoryIds)) return false;

        if (CategoriesProblem(modId, categoryIds) is { } problem) throw new PatchDbException(problem);

        var now = _clock.Timestamp();
        var ids = CategoryRowIds(modId, categoryIds.Count);
        Save(conn =>
        {
            Sql.Execute(conn, "DELETE FROM card_card_categories WHERE card_id IN ($a, $b)", ("$a", c0.Id), ("$b", c1.Id));
            for (var card = 0; card < 2; card++)
            for (var i = 0; i < categoryIds.Count; i++)
                Sql.Execute(conn,
                    "INSERT INTO card_card_categories (id, card_id, card_category_id, num, created_at, updated_at) VALUES ($id, $card, $cat, $num, $now, $now)",
                    ("$id", ids[card * categoryIds.Count + i]), ("$card", card == 0 ? c0.Id : c1.Id),
                    ("$cat", categoryIds[i]), ("$num", i + 1L), ("$now", now));
        });
        return true;
    }
}

/// <summary>One category of the card being copied from, in its order.</summary>
public sealed record SourceCategory(long Id, string Name, bool IsOfficial)
{
    public string Display => IsOfficial ? $"{Id} – {Name}" : $"{Id} – not an official category (skipped)";
}

/// <summary>
/// 2.0.2: a card's categories to copy into the Categories tab (from the game DB or the patches DB).
/// <see cref="Categories"/> is in the source's order (num), custom IDs included and marked.
/// </summary>
public sealed record CategorySource(long CardId, IReadOnlyList<SourceCategory> Categories, string Note)
{
    public IReadOnlyList<long> Official => Categories.Where(c => c.IsOfficial).Select(c => c.Id).ToList();
    public IReadOnlyList<long> Skipped => Categories.Where(c => !c.IsOfficial).Select(c => c.Id).ToList();
}

/// <summary>How copied categories are put into the list.</summary>
public enum CategoryCopyMode
{
    /// <summary>The list becomes the source's official categories.</summary>
    Replace,
    /// <summary>The source's official categories not in the list yet are appended, in the source's order.</summary>
    AddMissing,
}

/// <summary>2.0.2: merging another card's categories into a list (nothing is written here).</summary>
public static class CategoryCopy
{
    /// <summary>
    /// The new list: only official categories are taken from <paramref name="source"/> (custom IDs such as
    /// 7777 are left out); never a duplicate. <see cref="CategoryCopyMode.AddMissing"/> keeps
    /// <paramref name="current"/> as it is and appends what's missing.
    /// </summary>
    public static List<long> Merge(IReadOnlyList<long> current, CategorySource source, CategoryCopyMode mode)
    {
        var result = mode == CategoryCopyMode.Replace ? [] : current.ToList();
        var seen = result.ToHashSet();
        foreach (var id in source.Official)
            if (seen.Add(id)) result.Add(id);
        return result;
    }
}

public sealed partial class PatchDb
{
    /// <summary>
    /// The categories of a card (either card of a pair) in the game DB or the patches DB, in num order.
    /// The pair's 0 card's list is used; the 1 card's when the 0 card has none (or doesn't exist).
    /// Names and "official" come from the game DB's card_categories.
    /// </summary>
    public CategorySource SourceCategories(CopySource source, long cardId)
    {
        var b = PairBase(cardId);
        long[] cards = b % 10 == 0 ? [b, b + 1] : [b];
        using var conn = Sql.Open(source == CopySource.Game ? _game.Path : Path, readOnly: true);
        var lists = cards.ToDictionary(c => c, _ => new List<long>());
        if (Sql.TableExists(conn, CardCategoriesTable))
        {
            foreach (var card in cards)
                lists[card] = Sql.Query(conn,
                    "SELECT card_category_id FROM card_card_categories WHERE card_id = $c ORDER BY num, id",
                    r => Sql.Long(r, 0), ("$c", card)).ToList();
        }

        var from = cards.FirstOrDefault(c => lists[c].Count > 0, cards[0]);
        var note = "";
        if (cards.Length == 2 && lists[cards[0]].Count > 0 && lists[cards[1]].Count > 0 && !lists[cards[0]].SequenceEqual(lists[cards[1]]))
            note = $"Cards {cards[0]} and {cards[1]} have different categories; these are {cards[0]}'s.";

        var categories = lists[from].Distinct().Select(id =>
        {
            var item = _game.CardCategories.Find(id);
            return new SourceCategory(id, item?.Name ?? "", item != null);
        }).ToList();
        return new CategorySource(from, categories, note);
    }
}
