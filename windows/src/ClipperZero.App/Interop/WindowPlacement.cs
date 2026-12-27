using System.Windows;
using System.Windows.Interop;
using ClipperZero.Core;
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

    /// <summary>In the middle of the top edge, below the taskbar if that is at the top.</summary>
    public static void PlaceAtTopEdge(Window window, nint monitor) => Place(window, monitor, (area, width, _, _) =>
        (area.Left + (area.Right - area.Left - width) / 2, area.Top));

    /// <summary>The pointer in device-independent pixels, from the middle of the monitor's top edge.</summary>
    public static Vec PointerFromTopEdge(nint monitor)
    {
        GetCursorPos(out var point);
        if (Describe(monitor) is not { } screen) return new Vec(double.MaxValue, double.MaxValue);
        var area = screen.Info.WorkArea;
        return new Vec((point.X - (area.Left + area.Right) / 2.0) / screen.Scale, (point.Y - area.Top) / screen.Scale);
    }

    /// <summary>Whether the app in use covers the whole monitor, like a video, a game or a presentation.</summary>
    public static bool IsFullScreenAppOn(nint monitor)
    {
        const int GWL_STYLE = -16;
        const nint WS_CAPTION = 0x00C00000;

        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || MonitorOf(hwnd) != monitor || Describe(monitor) is not { } screen || !GetWindowRect(hwnd, out var rect)) return false;
        var full = screen.Info.Monitor;
        if (rect.Left > full.Left || rect.Top > full.Top || rect.Right < full.Right || rect.Bottom < full.Bottom) return false;
        // With a taskbar that hides itself, a maximized window covers everything too.
        if (IsZoomed(hwnd) && (GetWindowLongPtr(hwnd, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;
        return ClassNameOf(hwnd) is not ("Progman" or "WorkerW"); // the desktop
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
        if (Describe(monitor) is not var (info, scale)) return;
        var width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        var (x, y) = locate(info.WorkArea, (int)(width * scale), (int)(height * scale), scale);
        y = Math.Max(y, info.WorkArea.Top);

        const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        SetWindowPos(HandleOf(window), 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static (MONITORINFO Info, double Scale)? Describe(nint monitor)
    {
        var info = new MONITORINFO { Size = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        return (info, GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0);
    }

    /// <summary>Tool windows are left out of Alt+Tab.</summary>
    public static void MakeToolWindow(Window window) => SetExtendedStyle(window, 0x80, true);

    /// <summary>Clicks on the window leave the keyboard focus where it is.</summary>
    public static void NeverActivate(Window window) => SetExtendedStyle(window, 0x08000000, true);

    /// <summary>Lets the mouse reach whatever is behind the window.</summary>
    public static void LetMouseThrough(Window window, bool letThrough) => SetExtendedStyle(window, 0x20, letThrough);

    private static void SetExtendedStyle(Window window, nint style, bool on)
    {
        const int GWL_EXSTYLE = -20;
        var hwnd = HandleOf(window);
        var current = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, on ? current | style : current & ~style);
    }

    /// <summary>
    /// Rounded corners and, on Windows 11 22H2 and later, a blurred backdrop.
    /// Returns false when there is no backdrop, and the window has to paint a solid background.
    /// </summary>
    public static bool ApplyFlyoutLook(Window window)
    {
        const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
        const int DWMWCP_ROUND = 2, DWMSBT_TRANSIENTWINDOW = 3;

        MakeToolWindow(window);
        var hwnd = HandleOf(window);
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND, sizeof(int));

        if (SystemParameters.HighContrast || Environment.OSVersion.Version.Build < 22621) return false;
        if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, DWMSBT_TRANSIENTWINDOW, sizeof(int)) != 0) return false;
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = System.Windows.Media.Colors.Transparent;
        return true;
    }
}
