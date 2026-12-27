using System.Buffers.Binary;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipperZero.App.Services;

internal static class ImageTools
{
    private const int FileHeaderSize = 14;
    private const int InfoHeaderSize = 40;

    /// <summary>Images in the history are always PNG. Windows apps mostly offer a DIB, a bitmap without its file header.</summary>
    public static byte[]? PngFromDib(byte[] dib) => Guard(() =>
    {
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var bitsPerPixel = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16));
        var paletteColors = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32));
        if (paletteColors == 0 && bitsPerPixel <= 8) paletteColors = 1 << bitsPerPixel;

        const int BI_BITFIELDS = 3;
        var masks = headerSize == InfoHeaderSize && compression == BI_BITFIELDS ? 12 : 0;

        var file = new byte[FileHeaderSize + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeaderSize + headerSize + masks + paletteColors * 4);
        dib.CopyTo(file, FileHeaderSize);
        return EncodePng(Decode(file));
    });

    /// <summary>For apps that cannot paste PNG. A DIB has no dependable transparency, so the image is put on white.</summary>
    public static byte[]? DibFromPng(byte[] png) => Guard(() =>
    {
        var source = new FormatConvertedBitmap(Decode(png), PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        var dib = new byte[InfoHeaderSize + pixels.Length];
        BinaryPrimitives.WriteInt32LittleEndian(dib, InfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), height); // positive: the bottom row comes first
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), 32);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), pixels.Length);

        for (var y = 0; y < height; y++)
        {
            var from = pixels.AsSpan(y * stride, stride);
            var to = dib.AsSpan(InfoHeaderSize + (height - 1 - y) * stride, stride);
            for (var x = 0; x < stride; x += 4)
            {
                int alpha = from[x + 3];
                for (var channel = 0; channel < 3; channel++)
                    to[x + channel] = (byte)((from[x + channel] * alpha + 255 * (255 - alpha)) / 255);
                to[x + 3] = 255;
            }
        }
        return dib;
    });

    public static byte[]? MakeThumbnail(byte[] image) => Guard(() => EncodePng(Shrink(Decode(image), 192, 96)));

    /// <summary>Decodes an image for display, no larger than needed.</summary>
    public static ImageSource? Load(byte[] image, int maxWidth, int maxHeight) =>
        Guard(() => Shrink(Decode(image), maxWidth, maxHeight));

    private static BitmapSource Decode(byte[] image) =>
        BitmapFrame.Create(new MemoryStream(image), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);

    private static BitmapSource Shrink(BitmapSource source, int maxWidth, int maxHeight)
    {
        var scale = Math.Min((double)maxWidth / source.PixelWidth, (double)maxHeight / source.PixelHeight);
        if (scale >= 1) return source;
        // CachedBitmap keeps the small result and lets go of the full-size one.
        var small = new CachedBitmap(
            new TransformedBitmap(source, new ScaleTransform(scale, scale)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        small.Freeze();
        return small;
    }

    private static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Clipboard images come from any app, so a broken one is expected and must not take this app down.</summary>
    private static T? Guard<T>(Func<T> convert) where T : class
    {
        try
        {
            return convert();
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or ArgumentException
            or OverflowException or IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Trace.TraceWarning($"Image could not be read: {error.Message}");
            return null;
        }
    }
}
