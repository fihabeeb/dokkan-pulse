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
