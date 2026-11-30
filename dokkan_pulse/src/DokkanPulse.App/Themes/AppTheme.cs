using System.Windows;
using Microsoft.Win32;

namespace DokkanPulse.App.Themes;

/// <summary>
/// Keeps the app's own colours (Themes/Colors.xaml) in step with the Windows
/// light / dark setting. Fluent itself follows Windows through ThemeMode="System"
/// in App.xaml; this copies the matching palette into the app's resources.
/// </summary>
internal static class AppTheme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static void FollowWindows(Application app)
    {
        Apply(app);

        UserPreferenceChangedEventHandler onChange = (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
                app.Dispatcher.BeginInvoke(() => Apply(app));
        };
        SystemEvents.UserPreferenceChanged += onChange;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= onChange;
    }

    public static bool WindowsUsesDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void Apply(Application app)
    {
        var name = WindowsUsesDarkMode() ? "DarkPalette" : "LightPalette";
        if (app.TryFindResource(name) is not ResourceDictionary palette) return;
        foreach (var key in palette.Keys)
            app.Resources[key] = palette[key];
    }
}
