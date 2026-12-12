using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>2.0.1: passive_skill_effect_id 0 means none and is stored as NULL.</summary>
public sealed partial class PatchDb
{
    /// <summary>
    /// The passive rows of the mods in the app's list (mods.json) whose passive_skill_effect_id is 0.
    /// Rows of mods made before the app are never included.
    /// </summary>
    public IReadOnlyList<long> ZeroEffectIdRows()
    {
        using var conn = Sql.Open(Path, readOnly: true);
        return ZeroEffectIdRows(conn);
    }

    /// <summary>
    /// One-time fix: sets passive_skill_effect_id 0 to NULL in the app's own mods, in one save with a backup.
    /// Does nothing (no save, no backup) when there are none. Returns how many rows were fixed.
    /// </summary>
    public int FixZeroEffectIds()
    {
        if (ZeroEffectIdRows().Count == 0) return 0;
        var fixedRows = 0;
        Save(conn =>
        {
            foreach (var id in ZeroEffectIdRows(conn))
                fixedRows += Sql.Execute(conn, "UPDATE passive_skills SET passive_skill_effect_id = NULL WHERE id = $id", ("$id", id));
        });
        return fixedRows;
    }

    private List<long> ZeroEffectIdRows(SqliteConnection conn)
    {
        var rows = new List<long>();
        foreach (var modId in _mods.AllIds())          // mods and their forms (V3)
        {
            rows.AddRange(Sql.Query(conn,
                "SELECT p.id FROM passive_skill_set_relations r JOIN passive_skills p ON p.id = r.passive_skill_id " +
                "WHERE r.passive_skill_set_id = $m AND CAST(p.passive_skill_effect_id AS TEXT) = '0'",
                r => Sql.Long(r, 0), ("$m", modId))
                .Where(id => IdAllocator.BelongsTo(id, modId)));
        }
        return [.. rows.Distinct().Order()];
    }
}
