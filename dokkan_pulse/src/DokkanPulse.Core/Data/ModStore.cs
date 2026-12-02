using System.Text.Json;

namespace DokkanPulse.Core.Data;

/// <summary>The app's own list of mods: app_data\mods.json. Not stored in the patches DB, so it never reaches the patcher.</summary>
public sealed class ModStore(string filePath)
{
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

    public void Add(ModInfo mod)
    {
        var mods = Load().ToList();
        if (mods.Any(m => m.ModId == mod.ModId)) throw new PatchDbException($"Mod {mod.ModId} is already in the app's list.");
        mods.Add(mod);
        Save(mods);
    }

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
