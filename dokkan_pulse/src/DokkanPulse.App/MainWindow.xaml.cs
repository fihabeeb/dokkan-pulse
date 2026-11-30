using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DokkanPulse.Core;

namespace DokkanPulse.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var store = new SettingsStore(AppPaths.Discover());
        var settings = store.LoadOrCreate();

        AddRow("Dokkan Pulse folder", store.Paths.RootFolder, Directory.Exists(store.Paths.RootFolder));
        AddRow("Settings file", store.FilePath, File.Exists(store.FilePath));
        AddRow("Patches DB", settings.PatchDbPath, File.Exists(settings.PatchDbPath));
        AddRow("Game DB (read-only)", settings.GameDbPath, File.Exists(settings.GameDbPath));
        AddRow("Codes folder", settings.CodesFolder, Directory.Exists(settings.CodesFolder));
        AddRow("Backups folder", settings.BackupsFolder, null);
        AddRow("Backups kept", settings.BackupCount.ToString(), null);
        AddRow("Current time", SystemClock.Instance.Timestamp(), null);
    }

    private void AddRow(string label, string value, bool? exists)
    {
        var row = SettingsGrid.RowDefinitions.Count;
        SettingsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Place(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 16, 4) }, row, 0);
        Place(new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Margin = new Thickness(0, 4, 16, 4) }, row, 1);

        if (exists is bool found)
        {
            Place(new TextBlock
            {
                Text = found ? "found" : "missing",
                Foreground = found ? Brushes.SeaGreen : Brushes.Firebrick,
                Margin = new Thickness(0, 4, 0, 4),
            }, row, 2);
        }
    }

    private void Place(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        SettingsGrid.Children.Add(element);
    }
}
