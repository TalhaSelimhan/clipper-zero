using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using ClipperZero.Core;
using static ClipperZero.App.Interop.OleDrag;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ClipperZero.App.Interop;

/// <summary>Drags items out of the shelf. Files are handed over as the originals, the way Explorer does it.</summary>
internal sealed class ShelfDragSource : IDropSource
{
    private const uint MK_LBUTTON = 1;
    private uint _lastEffect;

    /// <summary>Returns when the drag is over. The result says whether another app, or the shelf itself, has accepted the items.</summary>
    public static bool Drag(nint hwnd, IReadOnlyList<ShelfItem> items)
    {
        var source = new ShelfDragSource();
        var data = items[0].IsLink ? LinkData(items[0].Target) : FileData([.. items.Select(item => item.Target)]);
        var result = SHDoDragDrop(hwnd, data, source, Copy | Move | Link, out _);
        // Not the effect that comes back, because Explorer reports "none" after it has moved a file.
        return result == OleDrag.Dropped && source._lastEffect != None;
    }

    public int QueryContinueDrag(bool escapePressed, uint keys) =>
        escapePressed ? Cancelled : (keys & MK_LBUTTON) == 0 ? OleDrag.Dropped : 0;

    public int GiveFeedback(uint effect)
    {
        _lastEffect = effect;
        return UseDefaultCursors;
    }

    private static IDataObject FileData(string[] paths)
    {
        var fileDrag = new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"); // BHID_DataObject
        var idLists = new List<nint>();
        try
        {
            foreach (var path in paths)
            {
                SHParseDisplayName(path, 0, out var idList, 0, out _);
                idLists.Add(idList);
            }
            SHCreateShellItemArrayFromIDLists((uint)idLists.Count, [.. idLists], out var array);
            array.BindToHandler(0, fileDrag, typeof(IDataObject).GUID, out var data);
            return data;
        }
        finally
        {
            idLists.ForEach(Marshal.FreeCoTaskMem);
        }
    }

    private static IDataObject LinkData(string address)
    {
        SHCreateDataObject(0, 0, 0, 0, typeof(IDataObject).GUID, out var data);
        SetText(data, NativeMethods.RegisterClipboardFormat("UniformResourceLocatorW"), address);
        SetText(data, NativeMethods.CF_UNICODETEXT, address);
        return data;
    }

    private static void SetText(IDataObject data, uint format, string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text + '\0');
        var memory = Marshal.AllocHGlobal(bytes.Length); // fixed memory, which counts as an HGLOBAL
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        var description = new FORMATETC
        {
            cfFormat = unchecked((short)format), dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL,
        };
        var medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = memory };
        data.SetData(ref description, ref medium, release: true); // the data object frees the memory
    }
}
