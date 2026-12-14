namespace DokkanPulse.Core.Data;

/// <summary>
/// Side quest 3.0.2: the game DB's card_categories as a picker list for category values in conditions
/// ("1 – Fusion"). A number that isn't an official category can still be typed; it's shown as "not an official category".
/// </summary>
public sealed class CategoryPickList(LookupList categories) : IPickList
{
    public LookupList Categories { get; } = categories;

    public IPickItem? FindItem(long id) => Categories.Find(id);
    public IReadOnlyList<IPickItem> SearchItems(string? query) => Categories.Search(query, limit: 1000);
    public string MissingText => $"({GameReference.NotOfficialCategory})";

    /// <summary>Game DB lists don't change while the app runs.</summary>
    public event EventHandler? Changed { add { } remove { } }

    /// <summary>""Fusion"" for an official category, "not an official category" otherwise.</summary>
    public string Describe(long id) => Categories.Find(id) is { } c ? $"\"{c.Name}\"" : GameReference.NotOfficialCategory;
}
