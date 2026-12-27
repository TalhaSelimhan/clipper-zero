using System.Runtime.InteropServices;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ClipperZero.App.Interop;

/// <summary>
/// The system's own drag and drop. WPF's version neither shows the picture of what is being dragged while it is over
/// the app, nor hands files over the way Explorer does.
/// </summary>
internal static partial class OleDrag
{
    public const uint None = 0, Copy = 1, Move = 2, Link = 4;
    public const int Dropped = 0x40100, Cancelled = 0x40101, UseDefaultCursors = 0x40102;

    [DllImport("ole32.dll", PreserveSig = false)]
    public static extern void RegisterDragDrop(nint hwnd, IDropTarget target);

    [LibraryImport("ole32.dll")]
    public static partial int RevokeDragDrop(nint hwnd);

    [DllImport("shell32.dll")]
    public static extern int SHDoDragDrop(nint hwnd, IDataObject data, IDropSource source, uint allowed, out uint effect);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHParseDisplayName(string name, nint bindContext, out nint idList, uint attributes, out uint attributesOut);

    [DllImport("shell32.dll", PreserveSig = false)]
    public static extern void SHCreateShellItemArrayFromIDLists(uint count, nint[] idLists, out IShellItemArray items);

    [DllImport("shell32.dll", PreserveSig = false)]
    public static extern void SHCreateDataObject(
        nint folder, uint count, nint children, nint inner, in Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IDataObject data);

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTarget
    {
        [PreserveSig] int DragEnter(IDataObject data, uint keys, NativeMethods.POINT point, ref uint effect);
        [PreserveSig] int DragOver(uint keys, NativeMethods.POINT point, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IDataObject data, uint keys, NativeMethods.POINT point, ref uint effect);
    }

    [ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropSource
    {
        [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escapePressed, uint keys);
        [PreserveSig] int GiveFeedback(uint effect);
    }

    /// <summary>Draws the picture of what is being dragged while it is over one of this app's windows.</summary>
    [ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTargetHelper
    {
        [PreserveSig] int DragEnter(nint hwnd, IDataObject data, in NativeMethods.POINT point, uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int DragOver(in NativeMethods.POINT point, uint effect);
        [PreserveSig] int Drop(IDataObject data, in NativeMethods.POINT point, uint effect);
        [PreserveSig] int Show([MarshalAs(UnmanagedType.Bool)] bool show);
    }

    [ComImport, Guid("4657278A-411B-11D2-839A-00C04FD918D0")]
    public class DragDropHelper;

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemArray
    {
        void BindToHandler(nint bindContext, in Guid handler, in Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IDataObject data);
        // The rest is not used.
    }
}
