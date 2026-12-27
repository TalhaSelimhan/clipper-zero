using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipperZero.App.Interop;
using ClipperZero.Core;

namespace ClipperZero.App.Services;

internal sealed record FileDetails(string Name, string? TypeAndSize, string Folder, ImageSource? Image)
{
    public static FileDetails? Load(string path, int imageSize)
    {
        if (!Path.Exists(path)) return null;

        var info = new NativeMethods.SHFILEINFO();
        const uint SHGFI_TYPENAME = 0x400;
        NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), SHGFI_TYPENAME);
        var size = File.Exists(path) ? DescribeSize(new FileInfo(path).Length) : null;
        var typeAndSize = string.Join(" · ", new[] { info.TypeName, size }.Where(part => !string.IsNullOrEmpty(part)));

        return new FileDetails(
            FileList.NameOf(path),
            typeAndSize.Length == 0 ? null : typeAndSize,
            Path.GetDirectoryName(path) ?? path,
            LoadImage(path, imageSize));
    }

    private static string DescribeSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{size:0} B" : $"{size:0.#} {units[unit]}";
    }

    /// <summary>A picture of what is in the file. Null for files that have nothing to show, such as folders.</summary>
    public static ImageSource? LoadPreview(string path, int size) => LoadImage(path, size, SIIGBF_THUMBNAILONLY);

    public static ImageSource? LoadIcon(string path, int size) => LoadImage(path, size, SIIGBF_ICONONLY);

    private const int SIIGBF_ICONONLY = 0x4, SIIGBF_THUMBNAILONLY = 0x8;

    /// <summary>Without <paramref name="flags"/>, the same preview or icon that Explorer shows.</summary>
    private static ImageSource? LoadImage(string path, int size, int flags = 0)
    {
        try
        {
            NativeMethods.SHCreateItemFromParsingName(path, 0, typeof(NativeMethods.IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new NativeMethods.SIZE { Width = size, Height = size }, flags, out var bitmap) != 0) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally
            {
                NativeMethods.DeleteObject(bitmap);
            }
        }
        catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
