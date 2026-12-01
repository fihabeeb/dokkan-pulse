using System.Runtime.InteropServices;
using System.Windows;
using DokkanPulse.Core;

namespace DokkanPulse.App.Services;

/// <summary>
/// Remembers the main window's size, position and maximised state between runs (settings.json).
/// If the saved position isn't on any screen any more (e.g. a monitor was unplugged), the window
/// is centred on the main screen instead.
/// </summary>
internal static class WindowPlacements
{
    /// <summary>Sets the window up from the saved placement before it's shown. Null = first run: keep the defaults.</summary>
    public static void Restore(Window window, WindowPlacement? saved)
    {
        if (saved is null || !saved.HasSize) return;

        var workArea = SystemParameters.WorkArea;   // main screen, without the taskbar
        if (saved.IsOnScreen(Screens()))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = saved.Left;
            window.Top = saved.Top;
            window.Width = saved.Width;
            window.Height = saved.Height;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Width = Math.Min(saved.Width, workArea.Width);
            window.Height = Math.Min(saved.Height, workArea.Height);
        }
        window.WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
    }

    /// <summary>The window's normal bounds (even while maximised) and whether it's maximised.</summary>
    public static WindowPlacement Capture(Window window)
    {
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        return new WindowPlacement
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = window.WindowState == WindowState.Maximized,
        };
    }

    /// <summary>Every monitor's work area, in WPF units (scaled by the main screen's DPI, like Left / Top).</summary>
    public static List<ScreenArea> Screens()
    {
        var pixels = new List<Rect>();
        var primary = Rect.Empty;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var r = new Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
                    pixels.Add(r);
                    if ((info.Flags & MonitorInfoPrimary) != 0) primary = r;
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }

        var main = SystemParameters.WorkArea;
        if (pixels.Count == 0 || primary.IsEmpty) return [new ScreenArea(main.Left, main.Top, main.Width, main.Height)];

        // WPF units = pixels / scale; the main screen's work area gives the scale.
        var scale = main.Width > 0 ? primary.Width / main.Width : 1;
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        return pixels.Select(r => new ScreenArea(r.Left / scale, r.Top / scale, r.Width / scale, r.Height / scale)).ToList();
    }

    private const int MonitorInfoPrimary = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
