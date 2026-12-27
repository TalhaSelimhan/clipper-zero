using System.Text;
using System.Windows;
using ClipperZero.Core;
using static ClipperZero.App.Interop.OleDrag;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ClipperZero.App.Interop;

/// <summary>Receives what is dropped on a window.</summary>
/// <param name="isOwnDrag">Whether the drag comes from the shelf itself. Such a drag can always be dropped back.</param>
internal sealed class ShelfDropTarget(nint hwnd, Func<bool> isOwnDrag) : IDropTarget
{
    private const string LinkFormat = "UniformResourceLocatorW";

    private readonly IDropTargetHelper _pictures = (IDropTargetHelper)new DragDropHelper();
    private bool _canRead;

    /// <summary>Says whether there is something in the drag that the shelf can keep.</summary>
    public event Action<bool>? Entered;
    public event Action? Left;
    /// <summary>The list is empty if nothing could be read after all, or if an own drag was dropped back.</summary>
    public event Action<IReadOnlyList<ShelfDrop>>? Dropped;

    public int DragEnter(IDataObject data, uint keys, NativeMethods.POINT point, ref uint effect)
    {
        _canRead = isOwnDrag() || CanRead(new DataObject(data));
        effect = Choose(effect);
        _pictures.DragEnter(hwnd, data, point, effect);
        Entered?.Invoke(_canRead);
        return 0;
    }

    public int DragOver(uint keys, NativeMethods.POINT point, ref uint effect)
    {
        effect = Choose(effect);
        _pictures.DragOver(point, effect);
        return 0;
    }

    public int DragLeave()
    {
        _pictures.DragLeave();
        Left?.Invoke();
        return 0;
    }

    public int Drop(IDataObject data, uint keys, NativeMethods.POINT point, ref uint effect)
    {
        effect = Choose(effect);
        _pictures.Drop(data, point, effect);
        var drops = effect == None || isOwnDrag() ? [] : Read(new DataObject(data));
        Dropped?.Invoke(drops);
        return 0;
    }

    /// <summary>Never a move, because the source app could then delete the original.</summary>
    private uint Choose(uint allowed) =>
        !_canRead ? None
        : (allowed & Copy) != 0 ? Copy
        : allowed & Link;

    private static bool CanRead(DataObject data) => data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(LinkFormat);

    private static List<ShelfDrop> Read(DataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            return [.. paths.Select(path => new ShelfDrop(FileList.NameOf(path), path))];

        if (ReadText(data, LinkFormat, 0) is not { } address || !Uri.TryCreate(address, UriKind.Absolute, out var uri)) return [];
        if (uri.IsFile) return [new ShelfDrop(FileList.NameOf(uri.LocalPath), uri.LocalPath)];
        return [new ShelfDrop(TitleOf(data) ?? (uri.Host.Length > 0 ? uri.Host : address), address, IsLink: true)];
    }

    /// <summary>Browsers offer a link as a shortcut file too, and that is named after the page.</summary>
    private static string? TitleOf(DataObject data)
    {
        const int NameOffset = 4 + 72; // the count, then the fields of the first FILEDESCRIPTORW before its name
        var name = ReadText(data, "FileGroupDescriptorW", NameOffset);
        if (name?.EndsWith(".url", StringComparison.OrdinalIgnoreCase) == true) name = name[..^4];
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string? ReadText(DataObject data, string format, int offset)
    {
        if (!data.GetDataPresent(format) || data.GetData(format) is not MemoryStream stream || stream.Length <= offset) return null;
        var text = Encoding.Unicode.GetString(stream.ToArray(), offset, (int)(stream.Length - offset) & ~1);
        var end = text.IndexOf('\0');
        return end < 0 ? text : text[..end];
    }
}
