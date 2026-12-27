using System.Windows.Threading;
using static ClipperZero.App.Interop.NativeMethods;

namespace ClipperZero.App.Interop;

/// <summary>
/// Notices when something is dragged in any app. Windows does not announce drags, but every OLE drag gives the mouse
/// to a hidden window of this class for as long as it lasts, and that is announced. Moving a window or selecting text
/// does not do that, so it is not mistaken for a drag. What is being dragged stays unknown until it is over a drop target.
/// </summary>
internal sealed class DragMonitor : IDisposable
{
    private const string OleWindowClass = "CLIPBRDWNDCLASS";
    private const uint EVENT_SYSTEM_CAPTURESTART = 8, EVENT_SYSTEM_CAPTUREEND = 9;

    private readonly WinEventCallback _callback; // Windows holds on to it, so the garbage collector must not take it
    private readonly DispatcherTimer _timer;
    private readonly nint _hook;

    public DragMonitor()
    {
        _callback = OnEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_CAPTURESTART, EVENT_SYSTEM_CAPTUREEND, 0, _callback, 0, 0, 0);
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) =>
        {
            if (IsAnyButtonDown) Moved?.Invoke();
            else End();
        };
    }

    /// <summary>Every start is followed by exactly one end.</summary>
    public event Action? Started;
    public event Action? Ended;
    /// <summary>Raised many times a second during a drag, also while the pointer is still.</summary>
    public event Action? Moved;

    public bool IsDragging => _timer.IsEnabled;

    public static bool IsAnyButtonDown
    {
        get
        {
            const int VK_LBUTTON = 1, VK_RBUTTON = 2;
            return GetAsyncKeyState(VK_LBUTTON) < 0 || GetAsyncKeyState(VK_RBUTTON) < 0;
        }
    }

    public void Dispose()
    {
        UnhookWinEvent(_hook);
        End();
    }

    private void OnEvent(nint hook, uint kind, nint hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (ClassNameOf(hwnd) != OleWindowClass) return;
        if (kind == EVENT_SYSTEM_CAPTUREEND)
        {
            End();
        }
        else if (!IsDragging && IsAnyButtonDown)
        {
            _timer.Start();
            Started?.Invoke();
        }
    }

    private void End()
    {
        if (!IsDragging) return;
        _timer.Stop();
        Ended?.Invoke();
    }
}
