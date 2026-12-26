using System.Windows.Interop;
using static ClipperZero.App.Interop.NativeMethods;

namespace ClipperZero.App.Interop;

/// <summary>An invisible window that receives clipboard and hotkey messages.</summary>
internal sealed class MessageWindow : IDisposable
{
    private const int HotkeyId = 1;
    private readonly HwndSource _source;

    public MessageWindow()
    {
        _source = new HwndSource(new HwndSourceParameters("ClipperZero.Messages") { ParentWindow = HWND_MESSAGE, WindowStyle = 0 });
        _source.AddHook(OnMessage);
    }

    public event Action? ClipboardChanged;
    public event Action? HotkeyPressed;

    public nint Handle => _source.Handle;

    public bool ListenToClipboard() => AddClipboardFormatListener(Handle);

    /// <summary>Replaces the current global hotkey. Returns false if another app already uses the new one.</summary>
    public bool SetHotkey(Core.HotkeyGesture? gesture)
    {
        UnregisterHotKey(Handle, HotkeyId);
        return gesture is null || RegisterHotKey(Handle, HotkeyId, (uint)gesture.Modifiers | MOD_NOREPEAT, gesture.VirtualKey);
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        UnregisterHotKey(Handle, HotkeyId);
        _source.Dispose();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case WM_CLIPBOARDUPDATE:
                handled = true;
                ClipboardChanged?.Invoke();
                break;
            case WM_HOTKEY:
                handled = true;
                HotkeyPressed?.Invoke();
                break;
        }
        return 0;
    }
}
