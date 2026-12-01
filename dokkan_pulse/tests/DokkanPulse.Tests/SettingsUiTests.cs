using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;

namespace DokkanPulse.Tests;

/// <summary>Theme and window size / position in settings.json (UI polish step 9).</summary>
public class ThemeAndWindowSettingsTests
{
    private static SettingsStore StoreIn(TempFolder tmp) => new(new AppPaths(tmp.Path));

    [Fact]
    public void New_settings_follow_windows_and_have_no_saved_window()
    {
        using var tmp = new TempFolder();
        var s = StoreIn(tmp).LoadOrCreate();
        Assert.Equal(Themes.System, s.Theme);
        Assert.Null(s.Window);
        Assert.Contains("\"theme\": \"system\"", File.ReadAllText(StoreIn(tmp).FilePath));
    }

    [Fact]
    public void Theme_and_window_are_saved_and_loaded()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        var s = store.LoadOrCreate();
        s.Theme = Themes.Dark;
        s.Window = new WindowPlacement { Left = 100, Top = 50, Width = 1200, Height = 800, Maximized = true };
        store.Save(s);

        Assert.DoesNotContain("hasSize", File.ReadAllText(store.FilePath));
        var back = StoreIn(tmp).LoadOrCreate();
        Assert.Equal(Themes.Dark, back.Theme);
        Assert.NotNull(back.Window);
        Assert.Equal((100d, 50d, 1200d, 800d, true),
            (back.Window!.Left, back.Window.Top, back.Window.Width, back.Window.Height, back.Window.Maximized));
    }

    [Fact]
    public void Older_files_without_the_new_settings_still_load()
    {
        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """{ "patchDbPath": "mine 2.sqlite", "backupCount": 5 }""");

        var s = store.LoadOrCreate();
        Assert.Equal(Themes.System, s.Theme);
        Assert.Null(s.Window);
        Assert.Equal(5, s.BackupCount);
        Assert.False(File.Exists(store.FilePath + ".bad"));
    }

    [Theory]
    [InlineData("light", "light")]
    [InlineData("Dark", "dark")]
    [InlineData(" LIGHT ", "light")]
    [InlineData("system", "system")]
    [InlineData("", "system")]
    [InlineData("purple", "system")]
    [InlineData(null, "system")]
    public void Unknown_theme_values_mean_follow_windows(string? stored, string expected)
    {
        Assert.Equal(expected, Themes.Normalize(stored));

        using var tmp = new TempFolder();
        var store = StoreIn(tmp);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        var json = stored == null ? """{ "theme": null }""" : $$"""{ "theme": "{{stored}}" }""";
        File.WriteAllText(store.FilePath, json);
        Assert.Equal(expected, store.LoadOrCreate().Theme);
    }

    private static readonly ScreenArea Main = new(0, 0, 1920, 1040);
    private static readonly ScreenArea RightMonitor = new(1920, 0, 2560, 1400);

    private static WindowPlacement At(double left, double top, double width = 1200, double height = 800) =>
        new() { Left = left, Top = top, Width = width, Height = height };

    [Fact]
    public void Saved_position_is_used_when_it_is_on_a_screen()
    {
        Assert.True(At(100, 50).IsOnScreen([Main]));
        Assert.True(At(2200, 100).IsOnScreen([Main, RightMonitor]));
        // partly off the right edge, but the title bar can still be grabbed
        Assert.True(At(1700, 100).IsOnScreen([Main]));
    }

    [Fact]
    public void Saved_position_is_ignored_when_the_monitor_is_gone_or_the_title_bar_is_hidden()
    {
        // was on the second monitor, which has been unplugged
        Assert.False(At(2200, 100).IsOnScreen([Main]));
        // only a sliver left on screen
        Assert.False(At(1900, 100).IsOnScreen([Main]));
        // title bar above the top of the screen, or below the bottom
        Assert.False(At(100, -200).IsOnScreen([Main]));
        Assert.False(At(100, 1030).IsOnScreen([Main]));
        // nonsense sizes or positions
        Assert.False(At(100, 50, 0, 800).IsOnScreen([Main]));
        Assert.False(At(double.NaN, 50).IsOnScreen([Main]));
        Assert.False(At(100, 50, double.PositiveInfinity).IsOnScreen([Main]));
        Assert.False(At(100, 50).IsOnScreen([]));
    }
}

/// <summary>Theme and window settings through the app's services, in a sandbox folder (real settings untouched).</summary>
[Collection(GameDbCollection.Name)]
public sealed class ThemeSettingServiceTests(GameDbFixture game) : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly string _realSettingsBefore =
        File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";

    private string? _copy;

    /// <summary>A fresh start of the app on the same copy and sandbox (like closing and reopening it).</summary>
    private AppServices Services() =>
        new(new StartupOptions(PatchDb: _copy ??= TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);

    public void Dispose()
    {
        var after = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        Assert.Equal(_realSettingsBefore, after);
        _tmp.Dispose();
    }

    [Fact]
    public void Choosing_a_theme_saves_it_and_tells_the_app_straight_away()
    {
        var services = Services();
        var main = new MainViewModel(services, new FakeDialogs());
        main.ShowSettingsCommand.Execute(null);
        var settings = Assert.IsType<SettingsViewModel>(main.CurrentPage);
        Assert.True(settings.IsThemeSystem);

        var applied = new List<string>();
        services.ThemeChanged += applied.Add;
        settings.IsThemeDark = true;                         // the Dark radio button

        Assert.Equal(["dark"], applied);
        Assert.True(settings.IsThemeDark);
        Assert.False(settings.IsThemeSystem);
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(_tmp.Combine("sandbox", "settings.json")));

        // the same choice again changes nothing; it's remembered on the next start
        settings.IsThemeDark = true;
        Assert.Single(applied);
        Assert.Equal(Themes.Dark, Services().Theme);
    }

    [Fact]
    public void Window_placement_is_remembered_for_the_next_start()
    {
        Services().SaveWindowPlacement(new WindowPlacement { Left = 10, Top = 20, Width = 1300, Height = 900, Maximized = true });
        var again = Services().Settings.Window;
        Assert.NotNull(again);
        Assert.Equal((10d, 20d, 1300d, 900d, true), (again!.Left, again.Top, again.Width, again.Height, again.Maximized));

        // an unusable size (e.g. closed while minimised oddly) isn't saved over the good one
        Services().SaveWindowPlacement(new WindowPlacement { Width = 0, Height = 0 });
        Assert.Equal(1300, Services().Settings.Window!.Width);
    }
}
