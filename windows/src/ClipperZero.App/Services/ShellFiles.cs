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
            LoadThumbnail(path, imageSize));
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

    /// <summary>The same preview or icon that Explorer shows.</summary>
    private static ImageSource? LoadThumbnail(string path, int size)
    {
        try
        {
            NativeMethods.SHCreateItemFromParsingName(path, 0, typeof(NativeMethods.IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new NativeMethods.SIZE { Width = size, Height = size }, 0, out var bitmap) != 0) return null;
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
