using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Core.Data;

/// <summary>Result of checking a typed form ID (V3): like <see cref="ModIdCheck"/>.</summary>
public sealed record FormIdCheck(long? FormId, string? Error, IReadOnlyList<IdClash> Clashes, long? SuggestedId)
{
    public bool IsOk => Error == null;
}

/// <summary>
/// V3.1: forms inside a mod. A form is a second character the mod transforms into, with its own 6-digit form mod ID
/// (starts with 4); all its rows use the normal mod-ID scheme with that ID, and its cards use the base mod's
/// leader skill. Forms are listed under their mod in mods.json.
/// </summary>
public sealed partial class PatchDb
{
    /// <summary>The mod an ID belongs to (a mod's own ID or one of its forms), or null.</summary>
    public ModOwner? FindOwner(long id) => _mods.FindOwner(id);

    /// <summary>The leader_skill_set_id a mod's or form's cards use: always the base mod's ID.</summary>
    public long LeaderSetIdFor(long id) => _mods.FindOwner(id)?.Mod.ModId ?? id;

    /// <summary>
    /// The suggested ID for the mod's next form: after its last form +10,000, or for Form 1 the mod ID with its first
    /// digit changed to 4 (149966 → 449966; +10,000 when the mod ID already starts with 4). IDs that aren't free
    /// (a mod or form already, or any of its rows would overwrite a row in either DB) are skipped.
    /// </summary>
    public long SuggestFormId(long modId, long? startAt = null)
    {
        var mod = RequireBaseMod(modId);
        var start = startAt ?? IdAllocator.FirstFormSuggestion(modId, mod.FormList.LastOrDefault()?.FormId);
        var blocked = BlockedModIds();
        foreach (var id in IdAllocator.FormCandidates(start))
            if (!blocked.Contains(id)) return id;
        throw new PatchDbException("No free form IDs (6 digits starting with 4) left.");
    }

    /// <summary>
    /// Checks a typed form ID for mod <paramref name="modId"/>: 6 digits starting with 4, not already a mod or form in
    /// the app, and – exactly like a new mod ID – none of its rows exists in either DB (V1, V2 and V3 tables, incl.
    /// battle_params ids and param_no, card_unique_infos and card_unique_info_set_relations).
    /// When refused, suggests the next free form ID.
    /// </summary>
    public FormIdCheck CheckNewFormId(long modId, string? text)
    {
        RequireBaseMod(modId);
        if (IdAllocator.ValidateFormId(text, out var formId) is { } formatError)
            return new FormIdCheck(null, formatError, [], SuggestFormId(modId));

        var check = CheckNewModId(formId.ToString(CultureInfo.InvariantCulture));
        if (!check.IsOk)
            return new FormIdCheck(formId, check.Error!.Replace($"{formId} can't be used", $"Form ID {formId} can't be used"),
                check.Clashes, SuggestFormId(modId, formId + IdAllocator.FormStep));
        return new FormIdCheck(formId, null, [], null);
    }

    /// <summary>
    /// V3.1 "Add form", from the transforming form (the base mod or one of its forms): copies its two cards with
    /// the form's card IDs (formID×10 / +1), passive_skill_set_id = form ID, leader_skill_set_id = the base mod ID
    /// (everything else, card_unique_info_id included, as the source); creates the form's own empty passive set
    /// (<paramref name="passiveName"/> / <paramref name="description"/>). One save, backup first; then the form is
    /// added to the mod's entry in mods.json (if that fails, the rows are taken out again). The base's rows are
    /// never changed.
    /// </summary>
    public FormInfo AddForm(long modId, long formId, string displayName, long transformsFrom, string passiveName, string description)
    {
        var mod = RequireBaseMod(modId);
        if (transformsFrom != modId && mod.FindForm(transformsFrom) == null)
            throw new PatchDbException($"{transformsFrom} isn't mod {modId} or one of its forms.");
        var check = CheckNewFormId(modId, formId.ToString(CultureInfo.InvariantCulture));
        if (!check.IsOk) throw new PatchDbException(check.Error!);
        passiveName = RequireName(passiveName);

        var (src0, src1) = GetCards(transformsFrom);
        if (src0 == null || src1 == null)
            throw new PatchDbException($"{FormName(mod, transformsFrom)} has no cards yet, so there's nothing to start the form from. Create its cards first (Card tab).");

        var now = _clock.Timestamp();
        CardRow FormCard(CardRow source, bool awakened) => source.With(
            ("id", IdAllocator.CardId(formId, awakened)),
            ("passive_skill_set_id", formId),
            ("leader_skill_set_id", modId),
            ("created_at", now),
            ("updated_at", now));
        var c0 = FormCard(src0, false);
        var c1 = FormCard(src1, true);

        Save(conn =>
        {
            Sql.Execute(conn,
                "INSERT INTO passive_skill_sets (id, name, itemized_description, sougou_only_itemized_description, " +
                "kobetu_only_itemized_description, created_at, updated_at) VALUES ($id, $name, $desc, NULL, NULL, $now, $now)",
                ("$id", formId), ("$name", passiveName), ("$desc", NormalizeDescription(description)), ("$now", now));
            InsertCard(conn, c0);
            InsertCard(conn, c1);
        });

        var order = mod.FormList.Select(f => f.Order).DefaultIfEmpty(0).Max() + 1;
        var form = new FormInfo(formId, string.IsNullOrWhiteSpace(displayName) ? $"Form {order}" : displayName.Trim(), order, transformsFrom, now);
        try
        {
            _mods.AddForm(modId, form);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            try
            {
                using var conn = Sql.Open(Path, readOnly: false);
                Sql.Execute(conn, "BEGIN IMMEDIATE");
                Sql.Execute(conn, "DELETE FROM cards WHERE id IN ($a, $b)", ("$a", c0.Id), ("$b", c1.Id));
                Sql.Execute(conn, "DELETE FROM passive_skill_sets WHERE id = $id", ("$id", formId));
                Sql.Execute(conn, "COMMIT");
            }
            catch (Exception undo) when (undo is SqliteException or PatchDbException)
            {
                throw new PatchDbException(
                    $"Couldn't save mods.json ({ex.Message}), and couldn't remove the form's rows it had just added ({undo.Message}). " +
                    $"Restore the backup {LastBackupPath}.");
            }
            throw new PatchDbException($"Couldn't save mods.json ({ex.Message}). The form was not created; nothing was left in the DB.");
        }
        return form;
    }

    private static string FormName(ModInfo mod, long id) =>
        id == mod.ModId ? $"The base mod ({id})" : mod.FindForm(id) is { } f ? $"Form \"{f.DisplayName}\" ({id})" : id.ToString(CultureInfo.InvariantCulture);
}
