using System.Globalization;

namespace DokkanPulse.Core.Data;

/// <summary>A character a copied card transforms into (directly or further down the chain), for the confirmation.</summary>
public sealed record ChainCharacter(long CardId, string Name, CopySource Source);

/// <summary>
/// V3.3 – Copying a character that transforms "with its forms": the source's 103 row is followed (eff_val1 = the
/// target's awakened card) to every character of the chain; each becomes a form of the new mod (or of the mod the
/// form is added to), copied with CharacterCopier, and every transformation is re-written to point to the new forms,
/// with its battle params copied from the source's param_no (defaults when it exists in neither DB).
/// </summary>
public sealed partial class PatchDb
{
    /// <summary>How many forms a copied chain may have.</summary>
    public const int MaxChainForms = 10;

    /// <summary>One character of a chain while planning: its card, where it's read from, its 103 row and target (index in the chain).</summary>
    private sealed record ChainNode(long CardId, string Name, CopySource Source, IReadOnlyDictionary<string, object?>? Transform, int? TargetIndex);

    /// <summary>True when the card's active skill has a transformation (efficacy 103): New mod / Add form then ask.</summary>
    public bool SourceTransforms(CopySource source, long cardId)
    {
        using var reader = new SourceReader(this, source);
        return Source103(reader, cardId) != null;
    }

    /// <summary>
    /// The characters the card transforms into, in chain order (not the card itself): each target once; a target
    /// that's already in the chain (e.g. back to the card) isn't listed again. Refuses past <see cref="MaxChainForms"/>.
    /// </summary>
    public IReadOnlyList<ChainCharacter> TransformChain(CopySource source, long cardId) =>
        [.. FollowChain(source, cardId, out _).Skip(1).Select(n => new ChainCharacter(n.CardId, n.Name, n.Source))];

    /// <summary>
    /// Suggested form IDs for a copied chain of <paramref name="count"/> forms: after the root (a new mod: its first form
    /// suggestion; a form being added: that form +10,000), each next free ID, skipping <paramref name="alsoTaken"/>.
    /// </summary>
    public IReadOnlyList<long> SuggestChainFormIds(long rootId, bool rootIsForm, int count, long? lastFormOfMod = null)
    {
        var blocked = BlockedModIds().ToHashSet();
        blocked.Add(rootId);
        var start = rootIsForm ? rootId + IdAllocator.FormStep : IdAllocator.FirstFormSuggestion(rootId, lastFormOfMod);
        if (!IdAllocator.IsValidFormId(start)) start = IdAllocator.MinFormId;
        var ids = new List<long>();
        foreach (var id in IdAllocator.FormCandidates(start))
        {
            if (ids.Count == count) break;
            if (blocked.Add(id)) ids.Add(id);
        }
        if (ids.Count < count) throw new PatchDbException("Not enough free form IDs (6 digits starting with 4) left.");
        return ids;
    }

    /// <summary>
    /// Why a typed chain form ID can't be used (format, the root's ID, used twice, already a mod / form, or its rows
    /// would overwrite rows in either DB), or null.
    /// </summary>
    public string? ChainFormIdProblem(long rootId, string? text, IEnumerable<long> otherChosen)
    {
        if (IdAllocator.ValidateFormId(text, out var id) is { } formatError) return formatError;
        if (id == rootId) return $"{id} is the copy's own ID.";
        if (otherChosen.Contains(id)) return $"{id} is chosen for another form of the copy.";
        var check = CheckNewModId(id.ToString(CultureInfo.InvariantCulture));
        return check.IsOk ? null : check.Error!.Replace($"{id} can't be used", $"Form ID {id} can't be used");
    }

    // ------------------------------------------------------------------ the chain

    /// <summary>The source's 103 row (the first), read from its awakened card's active skill, or null.</summary>
    private static IReadOnlyDictionary<string, object?>? Source103(SourceReader reader, long cardId)
    {
        var (c0, c1) = reader.Pair(cardId);
        var link = (c1 != null ? CardRows(reader, "card_active_skills", c1).FirstOrDefault() : null)
                   ?? (c0 != null ? CardRows(reader, "card_active_skills", c0).FirstOrDefault() : null);
        if (link == null || reader.Find("active_skill_sets", Id(link.Row, "active_skill_set_id") ?? 0) is not { } set) return null;
        return reader.RowsIn(set.Db, "active_skills", "active_skill_set_id", set.Id)
            .Where(r => Id(r.Row, "efficacy_type") == Transformation)
            .OrderBy(r => r.Id).Select(r => r.Row).FirstOrDefault();
    }

    /// <summary>
    /// The chain from the card: node 0 is the card itself, then each target in order. A target card is looked up in the
    /// source's DB, and for my cards also in the game DB. <paramref name="notes"/> names a target found in neither.
    /// </summary>
    private List<ChainNode> FollowChain(CopySource source, long cardId, out List<string> notes)
    {
        notes = [];
        var nodes = new List<ChainNode>();
        var index = new Dictionary<long, int>();
        using var mine = new SourceReader(this, source);
        using var game = source == CopySource.Mine ? new SourceReader(this, CopySource.Game) : null;

        int Add(long card)
        {
            var key = PairBase(card);
            foreach (var (reader, from) in new[] { (mine, source), (game, CopySource.Game) })
            {
                if (reader == null) continue;
                var (b, a) = reader.Pair(key);
                if (b == null && a == null) continue;
                index[key] = nodes.Count;
                nodes.Add(new ChainNode(key, Str(a ?? b!, "name") ?? $"Card {key}", from, Source103(reader, key), null));
                return nodes.Count - 1;
            }
            return -1;
        }

        if (Add(cardId) < 0)
            throw new PatchDbException($"Card {cardId} wasn't found in the {(source == CopySource.Game ? GameReference.Label : Label)}.");
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Transform is not { } t || Id(t, "eff_val1") is not { } target) continue;
            if (!index.TryGetValue(PairBase(target), out var ti))
            {
                if (nodes.Count - 1 >= MaxChainForms)
                    throw new PatchDbException($"Card {cardId}'s transformations go on past {MaxChainForms} forms; stopping. Nothing was written.");
                ti = Add(target);
                if (ti < 0)
                {
                    notes.Add($"Card {nodes[i].CardId} transforms into card {target}, which exists in neither DB; that transformation was left out.");
                    continue;
                }
            }
            nodes[i] = nodes[i] with { TargetIndex = ti };
        }
        return nodes;
    }

    // ------------------------------------------------------------------ the plan

    /// <summary>
    /// The rows of a copy with its forms: the root (<paramref name="rootId"/>: the new mod, or with
    /// <paramref name="baseModId"/> a form added to that mod) and one form per chain character with
    /// <paramref name="formIds"/>, each a full CharacterCopier copy (forms' cards use the base's leader skill), plus every
    /// transformation re-written: the 103 row in the copy's active skill pointing to the new form's awakened card, and
    /// nine own battle_params rows with the source's values (idx 6 = the new returning card).
    /// </summary>
    private CopyPlan PlanCopyWithForms(long rootId, long? baseModId, string passiveName, string description, CopySource source,
        long cardId, IReadOnlyList<long> formIds, string now, out List<(long Id, string Name, int Index, string IdentityNote)> forms,
        out Dictionary<long, long> transformsFrom)
    {
        var nodes = FollowChain(source, cardId, out var chainNotes);
        if (formIds.Count != nodes.Count - 1)
            throw new PatchDbException($"The copy has {nodes.Count - 1} form(s), so it needs {nodes.Count - 1} form ID(s) (got {formIds.Count}).");
        var ids = new List<long> { rootId };
        foreach (var id in formIds)
        {
            if (ChainFormIdProblem(rootId, id.ToString(CultureInfo.InvariantCulture), ids.Skip(1)) is { } problem)
                throw new PatchDbException(problem + " Nothing was written.");
            ids.Add(id);
        }
        var leaderBase = baseModId ?? rootId;

        // 3.0.2: a character's row using another copied character's own condition points to that character's copy.
        var conditions = new CopyConditions();
        for (var i = 0; i < nodes.Count; i++) conditions.Owners.TryAdd(nodes[i].CardId / 10, ids[i]);

        var plans = new List<CopyPlan>();
        for (var i = 0; i < nodes.Count; i++)
        {
            if (i == 0)
            {
                plans.Add(PlanCopy(rootId, passiveName, description, source, cardId, now, sharedLeaderSetId: baseModId, withForms: true,
                    conditions: conditions));
                continue;
            }
            var set = SourcePassiveSet(nodes[i].Source, nodes[i].CardId);
            plans.Add(PlanCopy(ids[i], string.IsNullOrWhiteSpace(set?.Name) ? nodes[i].Name : set!.Name!, set?.ItemizedDescription ?? "",
                nodes[i].Source, nodes[i].CardId, now, sharedLeaderSetId: leaderBase, withForms: true, conditions: conditions));
        }

        var rows = new List<(string Table, Dictionary<string, object?> Row)>();
        var lines = new List<string>();
        var notes = new List<string>(chainNotes);
        forms = [];
        transformsFrom = [];
        for (var i = 0; i < nodes.Count; i++)
        {
            var plan = plans[i];
            rows.AddRange(plan.Rows);
            if (i > 0)
            {
                forms.Add((ids[i], nodes[i].Name, i, plan.Summary.IdentityNote));
                lines.Add($"Form {ids[i]}: copied from card {nodes[i].CardId} \"{nodes[i].Name}\" ({(nodes[i].Source == CopySource.Game ? "official" : "mine")}) – {plan.Summary.Text}");
            }
            if (nodes[i].TargetIndex is not { } ti || plan.Transformation is not { } t) continue;

            var activeIds = plan.Rows.Where(r => r.Table == "active_skills").Select(r => (long)Id(r.Row, "id")!).ToList();
            var icons = plan.Rows.Where(r => r.Table == "active_skills").Select(r => r.Row).ToList();
            long? thumb = icons.Select(r => Id(r, "thumb_effect_id")).FirstOrDefault(v => v != null);
            long? se = icons.Select(r => Id(r, "effect_se_id")).FirstOrDefault(v => v != null);
            var turn = Id(t, "eff_val2") ?? 1;
            var paramNo = Id(t, "eff_val3") ?? 0;
            var (values, from) = FindBattleParams(paramNo, gameFirst: nodes[i].Source == CopySource.Game);
            var p = TransformationParams.From(values);
            rows.Add(("active_skills", TransformationActiveRow(IdAllocator.NextId(activeIds, ids[i]), ids[i], ids[ti], turn, thumb, se, now)));
            rows.AddRange(BattleParamRows(ids[i], p, now).Select(r => (BattleParamsTable, r)));
            transformsFrom.TryAdd(ids[ti], ids[i]);
            lines.Add($"Transformation {ids[i]} → {ids[ti]}{(ti == 0 ? " (back to the start)" : "")}: turn {turn}, battle params " +
                      (from.Length > 0 ? $"copied from param {paramNo} ({from})." : $"defaults (param {paramNo} exists in neither DB)."));
        }

        var summary = plans[0].Summary with
        {
            Notes = [.. plans[0].Summary.Notes, .. notes],
            FormLines = lines,
        };
        return new CopyPlan(rows, summary);
    }
}
