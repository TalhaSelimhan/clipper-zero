using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ClipperZero.App.Services;
using ClipperZero.Core;
using static ClipperZero.App.Interop.NativeMethods;

namespace ClipperZero.App.Interop;

/// <summary>
/// Reads and writes the clipboard with the Win32 API. WPF's own Clipboard class cannot set several raw formats
/// in one step, and it hides failures when another app is holding the clipboard.
/// </summary>
internal static class SystemClipboard
{
    private const int OpenAttempts = 10;
    private const int MaxBytes = 100 * 1024 * 1024;

    private static readonly uint Rtf = RegisterClipboardFormat("Rich Text Format");
    private static readonly uint Png = RegisterClipboardFormat("PNG");
    private static readonly uint DropEffect = RegisterClipboardFormat("Preferred DropEffect");

    /// <summary>Marks content that this app put on the clipboard, so that it is not captured again.</summary>
    private static readonly uint OwnMarker = RegisterClipboardFormat("ClipperZero.Internal");

    // Password managers use these to ask clipboard tools to look away.
    // https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats
    private static readonly uint ExcludeFromMonitors = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint AllowInHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint AllowInCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");
    private static readonly uint IgnoreByViewers = RegisterClipboardFormat("Clipboard Viewer Ignore");

    /// <summary>Returns null when there is nothing to record: own content, private content, or a locked clipboard.</summary>
    public static RawClipboard? Read(nint hwnd)
    {
        if (IsClipboardFormatAvailable(OwnMarker)
            || IsClipboardFormatAvailable(ExcludeFromMonitors)
            || IsClipboardFormatAvailable(IgnoreByViewers))
        {
            return null;
        }

        if (!Open(hwnd)) return null;
        byte[]? png, dib = null;
        RawClipboard raw;
        try
        {
            if (GetBytes(AllowInHistory) is { Length: >= 4 } allowed && BinaryPrimitives.ReadInt32LittleEndian(allowed) == 0) return null;

            raw = new RawClipboard { Files = GetFiles(), Text = GetText(), Rtf = GetBytes(Rtf) };
            if (raw.Files.Count > 0 || !string.IsNullOrEmpty(raw.Text)) return raw;

            png = GetBytes(Png);
            if (png is null) dib = GetBytes(CF_DIB);
        }
        finally
        {
            CloseClipboard();
        }

        // Converting a large bitmap takes a moment, so it happens after other apps can use the clipboard again.
        return raw with { Png = png ?? (dib is null ? null : ImageTools.PngFromDib(dib)) };
    }

    public static bool Write(nint hwnd, ClipboardWrite write)
    {
        var formats = Convert(write.Content);
        if (formats.Count == 0) return false;

        formats.Add((OwnMarker, [1]));
        if (write.IsSensitive)
        {
            formats.Add((ExcludeFromMonitors, [1]));
            formats.Add((AllowInHistory, new byte[4]));
            formats.Add((AllowInCloud, new byte[4]));
        }

        if (!Open(hwnd)) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            return formats.All(format => SetBytes(format.Format, format.Data));
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static List<(uint Format, byte[] Data)> Convert(ClipContent content)
    {
        var formats = new List<(uint, byte[])>();
        switch (content.ContentType)
        {
            case ClipContentType.Image:
                formats.Add((Png, content.Content));
                if (ImageTools.DibFromPng(content.Content) is { } dib) formats.Add((CF_DIB, dib));
                break;

            case ClipContentType.File:
                var paths = FileList.Decode(content.Content).Where(Path.Exists).ToList();
                if (paths.Count == 0) break;
                formats.Add((CF_HDROP, DropFiles(paths)));
                formats.Add((DropEffect, [1, 0, 0, 0])); // copy, not move
                break;

            default:
                if (content.ContentType == ClipContentType.RichText) formats.Add((Rtf, content.Content));
                if (content.PlainText is { } text) formats.Add((CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + '\0')));
                break;
        }
        return formats;
    }

    /// <summary>Builds a DROPFILES structure: a 20-byte header, then the paths, each ending in a null, then one more null.</summary>
    private static byte[] DropFiles(IEnumerable<string> paths)
    {
        var names = Encoding.Unicode.GetBytes(string.Concat(paths.Select(path => path + '\0')) + '\0');
        var data = new byte[20 + names.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, 20);
        data[16] = 1; // the paths are Unicode
        names.CopyTo(data, 20);
        return data;
    }

    // Another app may be reading the clipboard at this very moment, which is common right after a copy.
    private static bool Open(nint hwnd)
    {
        for (var attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (OpenClipboard(hwnd)) return true;
            Thread.Sleep(10);
        }
        Trace.TraceWarning("The clipboard is held by another app.");
        return false;
    }

    private static string? GetText()
    {
        if (GetBytes(CF_UNICODETEXT) is not { } bytes) return null;
        var text = MemoryMarshal.Cast<byte, char>(bytes);
        var end = text.IndexOf('\0');
        return new string(end < 0 ? text : text[..end]);
    }

    private static unsafe List<string> GetFiles()
    {
        var files = new List<string>();
        var drop = IsClipboardFormatAvailable(CF_HDROP) ? GetClipboardData(CF_HDROP) : 0;
        if (drop == 0) return files;

        var count = DragQueryFile(drop, uint.MaxValue, null, 0);
        for (uint index = 0; index < count; index++)
        {
            var buffer = new char[DragQueryFile(drop, index, null, 0) + 1];
            fixed (char* pointer = buffer)
            {
                var length = DragQueryFile(drop, index, pointer, (uint)buffer.Length);
                files.Add(new string(buffer, 0, (int)length));
            }
        }
        return files;
    }

    private static byte[]? GetBytes(uint format)
    {
        if (!IsClipboardFormatAvailable(format)) return null;
        var memory = GetClipboardData(format);
        if (memory == 0) return null;
        var size = GlobalSize(memory);
        if (size is 0 or > MaxBytes) return null;
        var pointer = GlobalLock(memory);
        if (pointer == 0) return null;
        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    private static bool SetBytes(uint format, byte[] data)
    {
        const uint GMEM_MOVEABLE = 0x0002;
        var memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (memory == 0) return false;
        var pointer = GlobalLock(memory);
        Marshal.Copy(data, 0, pointer, data.Length);
        GlobalUnlock(memory);

        // On success the system owns the memory.
        if (SetClipboardData(format, memory) != 0) return true;
        GlobalFree(memory);
        return false;
    }
}
