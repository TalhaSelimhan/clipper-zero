using System.Diagnostics;
using ClipperZero.App.Interop;
using ClipperZero.Core;

namespace ClipperZero.App.Services;

/// <summary>Finds out which app a copy came from.</summary>
internal static class SourceApps
{
    /// <summary>Hosts the windows of Store apps, so its name says nothing about the real app.</summary>
    private const string StoreAppHost = "applicationframehost.exe";

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The active app first, then the app that owns the clipboard. They are usually the same.
    /// They differ for Store apps, and for password managers that copy from the background.
    /// </summary>
    public static IReadOnlyList<SourceApp> Current()
    {
        var active = FromWindow(NativeMethods.GetForegroundWindow());
        var owner = FromWindow(NativeMethods.GetClipboardOwner());
        if (active?.AppId == StoreAppHost && owner is not null) active = null;
        return [.. new[] { active, owner }.OfType<SourceApp>().DistinctBy(app => app.AppId)];
    }

    public static SourceApp FromPath(string path)
    {
        if (!Names.TryGetValue(path, out var name))
        {
            try
            {
                name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            }
            catch (IOException)
            {
                // The name of the file is good enough.
            }
            if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(path);
            Names[path] = name;
        }
        return new SourceApp(Path.GetFileName(path).ToLowerInvariant(), name);
    }

    private static unsafe SourceApp? FromWindow(nint hwnd)
    {
        if (hwnd == 0 || NativeMethods.GetWindowThreadProcessId(hwnd, out var processId) == 0) return null;

        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        var process = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0) return null;
        try
        {
            var buffer = stackalloc char[1024];
            uint length = 1024;
            return NativeMethods.QueryFullProcessImageName(process, 0, buffer, ref length)
                ? FromPath(new string(buffer, 0, (int)length))
                : null;
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }
}
