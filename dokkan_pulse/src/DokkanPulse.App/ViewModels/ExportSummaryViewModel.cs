using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Export;

namespace DokkanPulse.App.ViewModels;

/// <summary>One line of the export summary: a table and its rows.</summary>
public sealed record ExportedTableLine(string Table, string Rows);

/// <summary>
/// 3.1.0: after an export – rows per table (only tables with rows), the total, the file size and path, with
/// Open folder and Copy path.
/// </summary>
public sealed partial class ExportSummaryViewModel(ExportSummary summary, IDialogService dialogs) : ObservableObject
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public ExportSummary Summary { get; } = summary;

    public IReadOnlyList<ExportedTableLine> Tables { get; } =
        summary.Tables.Select(t => new ExportedTableLine(t.Table, t.Rows.ToString("N0", Culture))).ToList();

    public string Path => Summary.Path;

    /// <summary>"19,666 rows in 40 tables".</summary>
    public string TotalText =>
        $"{Summary.TotalRows.ToString("N0", Culture)} {(Summary.TotalRows == 1 ? "row" : "rows")} in " +
        $"{Summary.Tables.Count} {(Summary.Tables.Count == 1 ? "table" : "tables")}";

    /// <summary>"5.7 MB (6,014,367 bytes)".</summary>
    public string SizeText => $"{Size(Summary.Bytes)} ({Summary.Bytes.ToString("N0", Culture)} bytes)";

    public static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => (bytes / 1024d / 1024d).ToString("0.0", Culture) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0.0", Culture) + " KB",
        _ => bytes.ToString(Culture) + " bytes",
    };

    /// <summary>"Path copied." etc., under the buttons.</summary>
    [ObservableProperty] public partial string Message { get; set; } = "";

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            dialogs.ShowInFolder(Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Message = $"Couldn't open Explorer: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CopyPath() =>
        Message = dialogs.CopyText(Path) ? "Path copied." : "Couldn't copy – another program is using the clipboard. Try again.";
}
