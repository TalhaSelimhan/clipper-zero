using System.Windows;
using System.Windows.Interop;
using static ClipperZero.App.Interop.NativeMethods;

namespace ClipperZero.App.Interop;

/// <summary>Placement and look of the borderless windows. Works in physical pixels, so it is right on mixed-DPI setups.</summary>
internal static class WindowPlacement
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    public static nint HandleOf(Window window) => new WindowInteropHelper(window).EnsureHandle();

    public static nint MonitorOf(nint hwnd) => MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

    public static nint MonitorUnderCursor()
    {
        GetCursorPos(out var point);
        return MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>Centred, slightly above the middle of the screen, like the macOS panel.</summary>
    public static void PlaceNearCenter(Window window, nint monitor) => Place(window, monitor, (area, width, height, _) =>
        (area.Left + (area.Right - area.Left - width) / 2,
         area.Top + (area.Bottom - area.Top - height) / 2 - (area.Bottom - area.Top) / 10));

    /// <summary>In the corner of the screen that holds the tray.</summary>
    public static void PlaceNearTray(Window window, nint monitor) => Place(window, monitor, (area, width, height, scale) =>
        (area.Right - width - (int)(12 * scale), area.Bottom - height - (int)(12 * scale)));

    private static void Place(Window window, nint monitor, Func<RECT, int, int, double, (int X, int Y)> locate)
    {
        var info = new MONITORINFO { Size = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        var width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        var (x, y) = locate(info.WorkArea, (int)(width * scale), (int)(height * scale), scale);
        y = Math.Max(y, info.WorkArea.Top);

        const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        SetWindowPos(HandleOf(window), 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Rounded corners and, on Windows 11 22H2 and later, a blurred backdrop.
    /// Returns false when there is no backdrop, and the window has to paint a solid background.
    /// </summary>
    public static bool ApplyFlyoutLook(Window window)
    {
        const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
        const int DWMWCP_ROUND = 2, DWMSBT_TRANSIENTWINDOW = 3;
        const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80;

        var hwnd = HandleOf(window);
        // Tool windows are left out of Alt+Tab.
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND, sizeof(int));

        if (SystemParameters.HighContrast || Environment.OSVersion.Version.Build < 22621) return false;
        if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, DWMSBT_TRANSIENTWINDOW, sizeof(int)) != 0) return false;
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = System.Windows.Media.Colors.Transparent;
        return true;
    }
}
