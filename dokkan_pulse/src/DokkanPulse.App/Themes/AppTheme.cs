using System.Windows;
using Microsoft.Win32;

namespace DokkanPulse.App.Themes;

/// <summary>
/// Applies the theme chosen in Settings: Fluent's ThemeMode plus the matching palette from
/// Themes/Colors.xaml copied into the app's resources. "Follow Windows" keeps both in step with
/// the Windows light / dark setting.
/// </summary>
internal static class AppTheme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static string _theme = DokkanPulse.Core.Themes.System;

    /// <summary>
    /// Applies the theme ("system", "light" or "dark") now and, for "system", keeps following
    /// Windows when its light / dark setting changes.
    /// </summary>
    public static void Start(Application app, string theme)
    {
        _theme = theme;
        Apply(app);

        UserPreferenceChangedEventHandler onChange = (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
                app.Dispatcher.BeginInvoke(() => Apply(app));
        };
        SystemEvents.UserPreferenceChanged += onChange;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= onChange;
    }

    /// <summary>Switches theme straight away (no restart): Fluent's colours and the app's palette.</summary>
    public static void Set(Application app, string theme)
    {
        _theme = theme;
        Apply(app);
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
        var dark = _theme switch
        {
            DokkanPulse.Core.Themes.Dark => true,
            DokkanPulse.Core.Themes.Light => false,
            _ => WindowsUsesDarkMode(),
        };
        var mode = _theme switch
        {
            DokkanPulse.Core.Themes.Dark => ThemeMode.Dark,
            DokkanPulse.Core.Themes.Light => ThemeMode.Light,
            _ => ThemeMode.System,
        };
        if (app.ThemeMode != mode) app.ThemeMode = mode;

        if (app.TryFindResource(dark ? "DarkPalette" : "LightPalette") is not ResourceDictionary palette) return;
        foreach (var key in palette.Keys)
            app.Resources[key] = palette[key];
    }
}
