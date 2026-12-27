using System.Runtime.CompilerServices;
using ClipperZero.App.Interop;
using ClipperZero.Core;
using static ClipperZero.App.Interop.NativeMethods;

namespace ClipperZero.App.Services;

internal sealed class PasteService(SecureItems secureItems, nint clipboardOwner)
{
    /// <summary>Puts an item on the clipboard. Returns false if it is gone, or if the user did not authenticate.</summary>
    public async Task<bool> CopyAsync(PanelItem item) =>
        await secureItems.ReadAsync(item) is { } write && SystemClipboard.Write(clipboardOwner, write);

    /// <summary>Goes back to the app the user came from and presses Ctrl+V there.</summary>
    public static async Task PasteIntoAsync(nint target)
    {
        if (target == 0) return;
        SetForegroundWindow(target);

        // Keys go to whichever window is active, so wait for the switch, and do not type into the wrong app.
        for (var waited = 0; GetForegroundWindow() != target; waited += 10)
        {
            if (waited >= 500) return;
            await Task.Delay(10);
        }
        await Task.Delay(30); // the target still has to give the focus back to its text field
        PressCtrlV();
    }

    private static void PressCtrlV()
    {
        const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_ALT = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_V = 0x56;

        // A modifier that is still held from the shortcut would turn Ctrl+V into something else.
        var keys = new[] { VK_SHIFT, VK_ALT, VK_LWIN, VK_RWIN }
            .Where(key => GetAsyncKeyState(key) < 0)
            .Select(key => Key(key, up: true))
            .Concat([Key(VK_CONTROL, up: false), Key(VK_V, up: false), Key(VK_V, up: true), Key(VK_CONTROL, up: true)])
            .ToArray();
        SendInput((uint)keys.Length, keys, Unsafe.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort virtualKey, bool up)
    {
        const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 2;
        return new INPUT
        {
            Type = INPUT_KEYBOARD,
            Union = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = virtualKey,
                    ScanCode = (ushort)MapVirtualKey(virtualKey, 0),
                    Flags = up ? KEYEVENTF_KEYUP : 0,
                },
            },
        };
    }
}
