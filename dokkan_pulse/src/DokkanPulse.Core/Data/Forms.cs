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
    /// "Add form" from the transforming form (the base mod or one of its forms): copies its two cards with the form's
    /// card IDs (formID×10 / +1), passive_skill_set_id = form ID, leader_skill_set_id = the base mod ID (everything else
    /// as the source); gives the form its own card identity, copied from the transforming form's (name, kana and set
    /// relations; V3.2); creates the form's own empty passive set (<paramref name="passiveName"/> /
    /// <paramref name="description"/>). One save, backup first; then the form is added to the mod's entry in mods.json
    /// (if that fails, the rows are taken out again). The base's rows are never changed.
    /// </summary>
    public FormInfo AddForm(long modId, long formId, string displayName, long transformsFrom, string passiveName, string description)
    {
        var mod = RequireNewForm(modId, formId, transformsFrom, ref passiveName);
        var (src0, src1) = GetCards(transformsFrom);
        if (src0 == null || src1 == null)
            throw new PatchDbException($"{FormName(mod, transformsFrom)} has no cards yet, so there's nothing to start the form from. Create its cards first (Card tab), or choose another start.");

        var now = _clock.Timestamp();
        var uid = src1.Long("card_unique_info_id") ?? src0.Long("card_unique_info_id");
        var identity = uid is { } u ? FindIdentity(u) : null;
        var rows = new List<(string Table, Dictionary<string, object?> Row)> { PassiveSetRow(formId, passiveName, description, now) };
        rows.AddRange(PlanIdentity(formId, identity?.Name ?? src1.Name, identity?.Kana, identity, now));
        foreach (var (source, awakened) in new[] { (src0, false), (src1, true) })
            rows.Add(("cards", new Dictionary<string, object?>(source.With(
                ("id", IdAllocator.CardId(formId, awakened)),
                ("passive_skill_set_id", formId),
                ("leader_skill_set_id", modId),
                ("card_unique_info_id", formId),
                ("created_at", now),
                ("updated_at", now)).Values)));
        var note = identity != null
            ? IdentityNote(identity, rows.Count(r => r.Table == IdentitySetTable))
            : $"The transforming form's identity {uid} exists in neither DB, so the card name was used (no kana).";
        return WriteNewForm(mod, formId, displayName, transformsFrom, rows, now, note);
    }

    /// <summary>
    /// "Add form" by copying an official card or one of my cards (V3.2): like New mod's copy (CharacterCopier), everything
    /// the character uses goes into the form's IDs, except its leader skill: the form's cards use the base mod's. The form
    /// gets its own identity copied from the source's. One save, backup first; the source is never changed.
    /// </summary>
    /// <remarks>V3.3: with <paramref name="formIds"/> the source's forms are copied too, as further forms of the mod.</remarks>
    public (FormInfo Form, CopySummary Summary) AddFormFromCopy(long modId, long formId, string displayName, long transformsFrom,
        string passiveName, string description, CopySource source, long cardId, IReadOnlyList<long>? formIds = null)
    {
        var mod = RequireNewForm(modId, formId, transformsFrom, ref passiveName);
        var now = _clock.Timestamp();
        List<(long Id, string Name, int Index, string IdentityNote)> chain = [];
        Dictionary<long, long> from = [];
        var plan = formIds == null
            ? PlanCopy(formId, passiveName, description, source, cardId, now, sharedLeaderSetId: modId)
            : PlanCopyWithForms(formId, modId, passiveName, description, source, cardId, formIds, now, out chain, out from);
        if (FirstTakenId(plan) is { } taken) throw new PatchDbException(taken);
        // Copied cards are written as the source has them (like New mod's copy), so they aren't re-validated.
        var extra = chain.Select(f => (f.Id, f.Name, from.GetValueOrDefault(f.Id, formId), f.IdentityNote)).ToList();
        var form = WriteNewForm(mod, formId, displayName, transformsFrom, plan.Rows, now, plan.Summary.IdentityNote, validateCards: false, extra);
        return (form, plan.Summary with { ModId = formId });
    }

    /// <summary>
    /// "Add form" from scratch (V3.2): both cards with the TUR / LR defaults (as New mod from scratch), the form's own
    /// identity named <paramref name="identityName"/> (kana NULL), its own empty passive set. One save, backup first.
    /// </summary>
    public FormInfo AddFormFromScratch(long modId, long formId, string displayName, long transformsFrom, string passiveName,
        string description, CardRarity rarity, long element, long characterId, string identityName, string cardName)
    {
        var mod = RequireNewForm(modId, formId, transformsFrom, ref passiveName);
        cardName = RequireCardName(cardName);
        identityName = RequireIdentityName(identityName);
        if (!CardDefaults.IsValidElement(element)) throw new PatchDbException($"{element} isn't an element (10–14 Super, 20–24 Extreme).");

        var now = _clock.Timestamp();
        var (c0, c1) = CardDefaults.Create(formId, rarity, element, characterId, formId, cardName, now);
        var rows = new List<(string Table, Dictionary<string, object?> Row)> { PassiveSetRow(formId, passiveName, description, now) };
        rows.AddRange(PlanIdentity(formId, identityName, null, null, now));
        rows.Add(("cards", new Dictionary<string, object?>(c0.With(("leader_skill_set_id", modId)).Values)));
        rows.Add(("cards", new Dictionary<string, object?>(c1.With(("leader_skill_set_id", modId)).Values)));
        return WriteNewForm(mod, formId, displayName, transformsFrom, rows, now, "Its own identity, made with the cards from scratch.");
    }

    /// <summary>The checks every Add form start shares: the mod, the transforming form, the form ID, the passive name.</summary>
    private ModInfo RequireNewForm(long modId, long formId, long transformsFrom, ref string passiveName)
    {
        var mod = RequireBaseMod(modId);
        if (transformsFrom != modId && mod.FindForm(transformsFrom) == null)
            throw new PatchDbException($"{transformsFrom} isn't mod {modId} or one of its forms.");
        var check = CheckNewFormId(modId, formId.ToString(CultureInfo.InvariantCulture));
        if (!check.IsOk) throw new PatchDbException(check.Error!);
        passiveName = RequireName(passiveName);
        return mod;
    }

    private static (string, Dictionary<string, object?>) PassiveSetRow(long id, string name, string description, string now) =>
        ("passive_skill_sets", new Dictionary<string, object?>
        {
            ["id"] = id, ["name"] = name, ["itemized_description"] = NormalizeDescription(description),
            ["sougou_only_itemized_description"] = null, ["kobetu_only_itemized_description"] = null,
            ["created_at"] = now, ["updated_at"] = now,
        });

    /// <summary>
    /// Writes a new form's rows in one save (backup first) after checking every ID is free in both DBs, then adds the
    /// form to the mod's entry in mods.json; if that fails, the rows are taken out again.
    /// </summary>
    private FormInfo WriteNewForm(ModInfo mod, long formId, string displayName, long transformsFrom,
        List<(string Table, Dictionary<string, object?> Row)> rows, string now, string identityNote, bool validateCards = true,
        IReadOnlyList<(long Id, string Name, long TransformsFrom, string IdentityNote)>? moreForms = null)
    {
        if (validateCards)
            foreach (var (_, row) in rows.Where(r => r.Table == "cards")) ValidateCard(new CardRow(row));
        RequireRowsFree(rows);
        Save(conn =>
        {
            foreach (var (table, row) in rows) InsertRow(conn, table, row);
        });

        var order = mod.FormList.Select(f => f.Order).DefaultIfEmpty(0).Max() + 1;
        var form = new FormInfo(formId, string.IsNullOrWhiteSpace(displayName) ? $"Form {order}" : displayName.Trim(), order, transformsFrom, now,
            identityNote);
        var all = new List<FormInfo> { form };
        all.AddRange((moreForms ?? []).Select((f, k) => new FormInfo(f.Id, f.Name, order + 1 + k, f.TransformsFrom, now, f.IdentityNote)));
        try
        {
            _mods.AddForms(mod.ModId, all);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PatchDbException)
        {
            try
            {
                using var conn = Sql.Open(Path, readOnly: false);
                Sql.Execute(conn, "BEGIN IMMEDIATE");
                foreach (var (table, row) in rows) Sql.Execute(conn, $"DELETE FROM \"{table}\" WHERE id = $id", ("$id", row["id"]));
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
