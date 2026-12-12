using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>A card_unique_infos row (a card's name / identity) and the DB it was found in.</summary>
public sealed record CardIdentity(long Id, string Name, string? Kana, string Database);

/// <summary>
/// V3.2 – Identities: every new mod and form gets its own card_unique_infos row (id = the mod / form ID) that both of
/// its cards use, plus copies of the source identity's card_unique_info_set_relations (ids in the mod's prefix scheme:
/// ID, 1ID, 2ID …). Official identities and other mods' identities are never changed.
/// </summary>
public sealed partial class PatchDb
{
    public const string IdentityTable = "card_unique_infos";
    public const string IdentitySetTable = "card_unique_info_set_relations";

    /// <summary>An identity from the patches DB, else the game DB (or the other way round with <paramref name="gameFirst"/>), or null.</summary>
    public CardIdentity? FindIdentity(long id, bool gameFirst = false)
    {
        CardIdentity? From(string path, string label)
        {
            using var conn = Sql.Open(path, readOnly: true);
            if (!Sql.TableExists(conn, IdentityTable)) return null;
            return Sql.Query(conn, $"SELECT id, name, kana FROM {IdentityTable} WHERE id = $id",
                r => new CardIdentity(Sql.Long(r, 0), Sql.Text(r, 1), Sql.TextOrNull(r, 2), label), ("$id", id)).FirstOrDefault();
        }
        return gameFirst
            ? From(_game.Path, GameReference.Label) ?? From(Path, Label)
            : From(Path, Label) ?? From(_game.Path, GameReference.Label);
    }

    /// <summary>The mod's / form's own identity row (card_unique_infos id = its ID, in the patches DB), or null.</summary>
    public CardIdentity? GetOwnIdentity(long modId)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        if (!Sql.TableExists(conn, IdentityTable)) return null;
        return Sql.Query(conn, $"SELECT id, name, kana FROM {IdentityTable} WHERE id = $id",
            r => new CardIdentity(Sql.Long(r, 0), Sql.Text(r, 1), Sql.TextOrNull(r, 2), Label), ("$id", modId)).FirstOrDefault();
    }

    /// <summary>True when the mod / form has its own identity row and both of its cards use it.</summary>
    public bool UsesOwnIdentity(long modId)
    {
        var (c0, c1) = GetCards(modId);
        return c0 != null && c1 != null && c0.Long("card_unique_info_id") == modId && c1.Long("card_unique_info_id") == modId &&
               GetOwnIdentity(modId) != null;
    }

    /// <summary>The set relations of an identity in the DB it was found in, as (set ID) in ID order.</summary>
    private List<long> IdentitySets(CardIdentity identity)
    {
        using var conn = Sql.Open(identity.Database == GameReference.Label ? _game.Path : Path, readOnly: true);
        if (!Sql.TableExists(conn, IdentitySetTable)) return [];
        return Sql.Query(conn, $"SELECT card_unique_info_set_id FROM {IdentitySetTable} WHERE card_unique_info_id = $id ORDER BY id",
            r => Sql.Long(r, 0), ("$id", identity.Id));
    }

    /// <summary>
    /// The rows of a new own identity for <paramref name="targetId"/>: the card_unique_infos row (name, kana) and copies
    /// of <paramref name="copyFrom"/>'s set relations (prefix IDs, card_unique_info_id = the new ID). With
    /// <paramref name="existing"/> (the target already has its own row) only the relations it doesn't have yet are added.
    /// </summary>
    private List<(string Table, Dictionary<string, object?> Row)> PlanIdentity(long targetId, string name, string? kana,
        CardIdentity? copyFrom, string now, bool existing = false)
    {
        var rows = new List<(string, Dictionary<string, object?>)>();
        if (!existing)
            rows.Add((IdentityTable, new Dictionary<string, object?>
            {
                ["id"] = targetId, ["name"] = RequireIdentityName(name), ["kana"] = string.IsNullOrWhiteSpace(kana) ? null : kana.Trim(),
                ["created_at"] = now, ["updated_at"] = now,
            }));
        if (copyFrom == null || copyFrom.Id == targetId) return rows;

        using var conn = Sql.Open(Path, readOnly: true);
        var mine = Sql.TableExists(conn, IdentitySetTable)
            ? Sql.Query(conn, $"SELECT id, card_unique_info_set_id FROM {IdentitySetTable} WHERE card_unique_info_id = $id",
                r => (Id: Sql.Long(r, 0), Set: Sql.Long(r, 1)), ("$id", targetId))
            : [];
        var have = mine.Select(r => r.Set).ToHashSet();
        var next = IdAllocator.NextIndex(mine.Select(r => r.Id), targetId);
        foreach (var set in IdentitySets(copyFrom).Distinct().Where(s => !have.Contains(s)))
            rows.Add((IdentitySetTable, new Dictionary<string, object?>
            {
                ["id"] = IdAllocator.IdFor(targetId, next++), ["card_unique_info_id"] = targetId, ["card_unique_info_set_id"] = set,
                ["created_at"] = now, ["updated_at"] = now,
            }));
        return rows;
    }

    /// <summary>"official identity 594 "Goku" (game DB)" for the Card tab's note.</summary>
    private static string IdentityNote(CardIdentity source, int sets) =>
        $"Copied from {(source.Database == GameReference.Label ? "official identity" : "identity")} {source.Id} \"{source.Name}\" ({source.Database})" +
        (sets > 0 ? $", with its {(sets == 1 ? "1 set" : $"{sets} sets")}." : ".");

    private static string RequireIdentityName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw new PatchDbException("The card identity name can't be empty.") : name.Trim();

    /// <summary>Refuses when any of the rows' IDs already exists in either DB (nothing is written).</summary>
    private void RequireRowsFree(IEnumerable<(string Table, Dictionary<string, object?> Row)> rows)
    {
        using var conn = Sql.Open(Path, readOnly: true);
        foreach (var (table, row) in rows)
        {
            var id = Convert.ToInt64(row["id"], CultureInfo.InvariantCulture);
            if (_game.IdsIn(table).Contains(id))
                throw new PatchDbException($"{table} {id} already exists in the game DB; refusing to overwrite it. Nothing was written.");
            if (!Sql.TableExists(conn, table)) throw new PatchDbException($"The patches DB has no {table} table. Nothing was written.");
            if (Sql.Scalar<long>(conn, $"SELECT count(*) FROM \"{table}\" WHERE id = $id", ("$id", id)) > 0)
                throw new PatchDbException($"{table} {id} already exists in the patches DB; refusing to overwrite it. Nothing was written.");
        }
    }

    /// <summary>
    /// "Give this mod its own identity…": duplicates the identity its cards use now (name + kana, from whichever DB has
    /// it; the card name and no kana when neither has it) into a row with the mod's / form's ID, copies its set
    /// relations, and points both cards at it. One save, backup first. Returns where it came from.
    /// </summary>
    public string GiveOwnIdentity(long modId)
    {
        RequireMod(modId);
        var (c0, c1) = GetCards(modId);
        if (c0 == null || c1 == null) throw new PatchDbException("Create the cards first.");
        if (UsesOwnIdentity(modId)) throw new PatchDbException($"{modId} already has its own identity.");

        var current = c1.Long("card_unique_info_id") ?? c0.Long("card_unique_info_id");
        var source = current is { } uid && uid != modId ? FindIdentity(uid) : null;
        var own = GetOwnIdentity(modId);
        var now = _clock.Timestamp();
        var rows = PlanIdentity(modId, own?.Name ?? source?.Name ?? c1.Name, own != null ? own.Kana : source?.Kana, source, now, existing: own != null);
        RequireRowsFree(rows);

        Save(conn =>
        {
            foreach (var (table, row) in rows) InsertRow(conn, table, row);
            foreach (var card in new[] { c0.Id, c1.Id })
                Sql.Execute(conn, "UPDATE cards SET card_unique_info_id = $u, updated_at = $now WHERE id = $id",
                    ("$u", modId), ("$now", now), ("$id", card));
        });

        var note = source != null ? IdentityNote(source, rows.Count(r => r.Table == IdentitySetTable))
            : own != null ? $"Its own identity row {modId} already existed; the cards now use it."
            : $"Identity {current} exists in neither DB, so the card name was used (no kana).";
        _mods.SetIdentityFrom(modId, note);
        return note;
    }

    /// <summary>Writes the own identity's name / kana inside a save (Save card changes). True when it changed.</summary>
    private static bool UpdateIdentity(SqliteConnection conn, long modId, string name, string? kana, string now)
    {
        name = RequireIdentityName(name);
        var k = string.IsNullOrWhiteSpace(kana) ? null : kana.Trim();
        return Sql.Execute(conn,
            $"UPDATE {IdentityTable} SET name = $n, kana = $k, updated_at = $now WHERE id = $id AND (name IS NOT $n OR kana IS NOT $k)",
            ("$id", modId), ("$n", name), ("$k", k), ("$now", now)) > 0;
    }
}
