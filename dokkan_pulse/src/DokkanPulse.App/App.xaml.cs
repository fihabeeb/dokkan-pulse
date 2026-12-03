using System.Globalization;
using System.Windows;
using System.Windows.Data;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppServices services;
        try
        {
            services = new AppServices(StartupOptions.Parse(e.Args));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dokkan Pulse couldn't start:\n\n{ex.Message}", "Dokkan Pulse", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        Themes.AppTheme.Start(this, services.Theme);
        services.ThemeChanged += theme => Themes.AppTheme.Set(this, theme);

        var window = new MainWindow { DataContext = new MainViewModel(services, new WpfDialogService()) };
        WindowPlacements.Restore(window, services.Settings.Window);
        Controls.TableSplit.Store = services;
        window.Closing += (_, _) => services.SaveWindowPlacement(WindowPlacements.Capture(window));
        MainWindow = window;
        window.Show();
    }
}

public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value == null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Collapsed for null, "" or an empty list.</summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null => Visibility.Collapsed,
        string s => s.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
        System.Collections.ICollection c => c.Count == 0 ? Visibility.Collapsed : Visibility.Visible,
        _ => Visibility.Visible,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>1 when the value is used, dimmed (0.45) when it isn't.</summary>
public sealed class UsedToOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is false ? 0.45 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when all the bound values are equal (e.g. a row's ID and the ID being edited).</summary>
public sealed class AllEqualConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length > 1 && values[0] != null && values.Skip(1).All(v => Equals(v, values[0]));

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True ↔ false (e.g. read-only unless it's a new code).</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Visible for false, collapsed for true.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
