using System.Text.Json;

namespace DokkanPulse.Core.Data;

/// <summary>The app's own list of mods: app_data\mods.json. Not stored in the patches DB, so it never reaches the patcher.</summary>
public sealed class ModStore(string filePath)
{
    /// <summary>A form's "transforms from" after the form it transformed from was deleted (V3.4).</summary>
    public const long NoTransformsFrom = 0;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public string FilePath { get; } = filePath;

    public IReadOnlyList<ModInfo> Load()
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<ModInfo>>(File.ReadAllText(FilePath), JsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            // Never silently replace the list of mods: make the user look at it.
            throw new PatchDbException($"mods.json can't be read ({ex.Message}). Fix or restore it before continuing.");
        }
    }

    public ModInfo? Find(long modId) => Load().FirstOrDefault(m => m.ModId == modId);

    /// <summary>The mod an ID belongs to: a mod's own ID, or one of its forms' IDs (V3). Null when it's neither.</summary>
    public ModOwner? FindOwner(long id) => FindOwner(Load(), id);

    private static ModOwner? FindOwner(IEnumerable<ModInfo> mods, long id)
    {
        foreach (var m in mods)
        {
            if (m.ModId == id) return new ModOwner(m, null);
            if (m.FindForm(id) is { } f) return new ModOwner(m, f);
        }
        return null;
    }

    /// <summary>Every mod ID and form ID in the list.</summary>
    public IReadOnlyList<long> AllIds() =>
        [.. Load().SelectMany(m => m.FormList.Select(f => f.FormId).Prepend(m.ModId))];

    public void Add(ModInfo mod)
    {
        var mods = Load().ToList();
        if (FindOwner(mods, mod.ModId) is { } taken) throw new PatchDbException(TakenText(taken));
        foreach (var f in mod.FormList)
            if (FindOwner(mods, f.FormId) is { } t) throw new PatchDbException(TakenText(t));
        mods.Add(mod);
        Save(mods);
    }

    /// <summary>Adds forms to a mod in one write (a form and the forms copied with it, V3.3).</summary>
    public ModInfo AddForms(long modId, IReadOnlyList<FormInfo> forms)
    {
        var mods = Load().ToList();
        var i = mods.FindIndex(m => m.ModId == modId);
        if (i < 0) throw new PatchDbException($"Mod {modId} isn't in the app's list.");
        foreach (var form in forms)
            if (FindOwner(mods, form.FormId) is { } taken) throw new PatchDbException(TakenText(taken));
        mods[i] = mods[i] with { Forms = [.. mods[i].Forms ?? [], .. forms] };
        Save(mods);
        return mods[i];
    }

    /// <summary>Adds a form to a mod (V3).</summary>
    public ModInfo AddForm(long modId, FormInfo form)
    {
        var mods = Load().ToList();
        var i = mods.FindIndex(m => m.ModId == modId);
        if (i < 0) throw new PatchDbException($"Mod {modId} isn't in the app's list.");
        if (FindOwner(mods, form.FormId) is { } taken) throw new PatchDbException(TakenText(taken));
        mods[i] = mods[i] with { Forms = [.. mods[i].Forms ?? [], form] };
        Save(mods);
        return mods[i];
    }

    /// <summary>Changes a form's entry (e.g. its display name).</summary>
    public void UpdateForm(long modId, FormInfo form)
    {
        var mods = Load().ToList();
        var i = mods.FindIndex(m => m.ModId == modId);
        if (i < 0 || mods[i].FindForm(form.FormId) == null) throw new PatchDbException($"Form {form.FormId} of mod {modId} isn't in the app's list.");
        mods[i] = mods[i] with { Forms = [.. mods[i].Forms!.Select(f => f.FormId == form.FormId ? form : f)] };
        Save(mods);
    }

    /// <summary>Sets where a mod's or form's own card identity came from (V3.2); nothing when the ID isn't in the list.</summary>
    public void SetIdentityFrom(long id, string note)
    {
        var mods = Load().ToList();
        var owner = FindOwner(mods, id);
        if (owner == null) return;
        var i = mods.FindIndex(m => m.ModId == owner.Mod.ModId);
        mods[i] = owner.Form is { } f
            ? mods[i] with { Forms = [.. mods[i].Forms!.Select(x => x.FormId == f.FormId ? x with { IdentityFrom = note } : x)] }
            : mods[i] with { IdentityFrom = note };
        Save(mods);
    }

    /// <summary>Takes a form off its mod's list (undoing a failed Add form).</summary>
    public void RemoveForm(long modId, long formId)
    {
        var mods = Load().ToList();
        var i = mods.FindIndex(m => m.ModId == modId);
        if (i < 0 || mods[i].FindForm(formId) == null) return;
        // Forms that transformed from it are kept, with "transforms from" cleared (0 = none) (V3.4).
        var left = mods[i].Forms!.Where(f => f.FormId != formId)
            .Select(f => f.TransformsFrom == formId ? f with { TransformsFrom = NoTransformsFrom } : f).ToList();
        mods[i] = mods[i] with { Forms = left.Count == 0 ? null : left };
        Save(mods);
    }

    private static string TakenText(ModOwner taken) =>
        taken.Form is { } f ? $"{f.FormId} is already form \"{f.DisplayName}\" of mod {taken.Mod.ModId}." : $"Mod {taken.Mod.ModId} is already in the app's list.";

    public void Update(ModInfo mod)
    {
        var mods = Load().ToList();
        var i = mods.FindIndex(m => m.ModId == mod.ModId);
        if (i < 0) throw new PatchDbException($"Mod {mod.ModId} isn't in the app's list.");
        mods[i] = mod;
        Save(mods);
    }

    /// <summary>Takes a mod off the list (Delete mod).</summary>
    public void Remove(long modId)
    {
        var mods = Load().ToList();
        if (mods.RemoveAll(m => m.ModId == modId) > 0) Save(mods);
    }

    private void Save(List<ModInfo> mods)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(mods.OrderBy(m => m.ModId), JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }
}
