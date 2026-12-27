# Clipper Zero for Windows

A native Windows version of the macOS app in this repository. C#, WPF and .NET 10. Windows 10 version 2004 or later.

## Status

| macOS | Windows |
|---|---|
| Clipboard history with duplicates merged | ✓ |
| Text, rich text, images, files, links, colors | ✓ Colors are recognised from text such as `#FF8800`, because Windows has no color format |
| Floating panel, search, preview, pinning | ✓ |
| Panel that opens out of the notch | ✓ Out of the middle of the top edge, because PCs have no notch. The classic window can be chosen in Settings |
| File shelf in the notch | ✓ In the same place. See below |
| Snippets | ✓ On this PC only |
| Secure items, secret detection, expiry | ✓ Unlocked with Windows Hello, key protected with DPAPI |
| Excluded apps | ✓ By `.exe` name |
| Menu bar window | ✓ Tray icon |
| Welcome pages, launch at login, sound | ✓ |
| iCloud snippet sync | Not yet |
| Installer, automatic updates | ✓ |
| Code signing | Not yet. Windows warns about an unknown publisher during installation |

The installer needs no administrator rights. The app looks for a new version every 12 hours, downloads it, and installs it when it restarts. This can be turned off under Settings, About. Uninstalling keeps the history and settings in `%LOCALAPPDATA%\Clipper Zero`.

What the Windows version does differently on purpose:

- The global shortcut can be changed, because `Ctrl+Shift+V` is "paste without formatting" in many Windows apps.
- Copies that a password manager marks as private are never recorded. Secure items that you paste are marked the same way, so they stay out of the `Win+V` history and its cloud sync.
- A pinned secure clip does not expire.
- Copied spreadsheet cells are kept as text, although Excel offers a picture too.

Windows does not let a normal app send keys to a window that runs as administrator. Pasting into one does nothing, but the item is on the clipboard and `Ctrl+V` works.

## File shelf

When you drag something in any app, a black tab comes out of the middle of the screen's top edge. Drop files, folders or links on it to keep them there. A small tab with a count stays at the edge as long as the shelf holds something. Rest the pointer on it to open the shelf, and drag the items to where you need them.

- Files dropped together stay one group. Click it to see and drag the single files.
- The shelf remembers where the originals are and does not copy them. Only files from the temporary folder are copied, because they get cleaned up. An original that was moved, renamed or deleted shows as "Missing".
- Dragging a file out hands over the original, like dragging it from Explorer. Dropped in another folder on the same disk, it is moved there.
- Windows does not say what is being dragged until it is over the shelf, so the tab also comes out for text. It goes away again when the text gets there.
- Pictures from web pages are kept as links. Mail attachments and text cannot be kept.
- The tab stays away while an app fills the whole screen.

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

## Releasing

1. Raise `Version` in `Directory.Build.props` and merge that to `main`.
2. Run the "Release Windows" workflow from the Actions tab. It runs all checks, creates the release `windows-vX.Y.Z` with the installer, and updates `docs/windows/releases.win.json`, where installed apps look for updates.

Do not create the tag by hand. Tags that begin with `v` start the macOS release instead.

[Velopack](https://velopack.io) makes the installer and the updates. `build/pack.ps1` runs it, and `build/test-installer.ps1` installs, updates and uninstalls the app on the CI machine. Keep the version of `vpk` in `.config/dotnet-tools.json` equal to the version of the `Velopack` package.
