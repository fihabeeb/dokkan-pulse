namespace DokkanPulse.Core;

/// <summary>One entry of a searchable dropdown: a code ("78 – Guard …") or a game DB lookup ("594 – Goku …").</summary>
public interface IPickItem
{
    long Id { get; }
    string Name { get; }

    /// <summary>"78 – Guard Against All Attacks".</summary>
    string Display { get; }

    /// <summary>Second line in the dropdown (description), or "".</summary>
    string Summary { get; }

    /// <summary>Greyed out in the dropdown.</summary>
    bool IsObsolete { get; }

    /// <summary>Not in the source list; added by the app (e.g. target type 0).</summary>
    bool IsSynthetic { get; }
}

/// <summary>A list a dropdown can search: a code list (codes folder) or a game DB lookup.</summary>
public interface IPickList
{
    IPickItem? FindItem(long id);

    /// <summary>Entries matching the typed text, best first; everything for "".</summary>
    IReadOnlyList<IPickItem> SearchItems(string? query);

    /// <summary>Shown after a number that isn't in the list, e.g. "(not in the codes file)".</summary>
    string MissingText { get; }

    /// <summary>Raised when the list's contents change (code edited on the Codes screen).</summary>
    event EventHandler? Changed;
}
