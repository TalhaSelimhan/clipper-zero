# Clipper Zero for Windows

A native Windows version of the macOS app in this repository. C#, WPF and .NET 10. Windows 10 version 2004 or later.

## Status

| macOS | Windows |
|---|---|
| Clipboard history with duplicates merged | ✓ |
| Text, rich text, images, files, links, colors | ✓ Colors are recognised from text such as `#FF8800`, because Windows has no color format |
| Floating panel, search, preview, pinning | ✓ |
| Snippets | ✓ On this PC only |
| Secure items, secret detection, expiry | ✓ Unlocked with Windows Hello, key protected with DPAPI |
| Excluded apps | ✓ By `.exe` name |
| Menu bar window | ✓ Tray icon |
| Welcome pages, launch at login, sound | ✓ |
| iCloud snippet sync | Not yet |
| Automatic updates, installer, code signing | Not yet |

What the Windows version does differently on purpose:

- The global shortcut can be changed, because `Ctrl+Shift+V` is "paste without formatting" in many Windows apps.
- Copies that a password manager marks as private are never recorded. Secure items that you paste are marked the same way, so they stay out of the `Win+V` history and its cloud sync.
- A pinned secure clip does not expire.
- Copied spreadsheet cells are kept as text, although Excel offers a picture too.

Windows does not let a normal app send keys to a window that runs as administrator. Pasting into one does nothing, but the item is on the clipboard and `Ctrl+V` works.

## Shortcuts

`Ctrl+Shift+V` opens the panel from anywhere.

| Shortcut | Action |
|---|---|
| `Up` / `Down` | Navigate |
| `Left` / `Right` | Switch between clips and snippets |
| `Enter` | Paste |
| `Tab` | Preview |
| `Ctrl+C` | Copy without pasting |
| `Ctrl+F` | Pin or unpin |
| `Ctrl+L` | Mark as secure or not secure |
| `Ctrl+N` | New snippet |
| `Ctrl+Delete` | Delete |
| `Esc` | Close |

## Development

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd windows
dotnet run --project src/ClipperZero.App
dotnet test tests/ClipperZero.Core.Tests
dotnet test tests/ClipperZero.App.Tests   # takes over the clipboard, keyboard and focus while it runs
```

- `src/ClipperZero.Core` has all the logic and storage and no Windows dependency. It builds and its tests run on macOS and Linux too.
- `src/ClipperZero.App` has the windows and everything that talks to the system.

Data is in `%LOCALAPPDATA%\Clipper Zero`. Set `CLIPPERZERO_DATA_DIR` to use another folder.
