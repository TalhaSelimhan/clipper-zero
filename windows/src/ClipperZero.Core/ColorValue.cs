using System.Globalization;

namespace ClipperZero.Core;

public readonly record struct ColorValue(byte R, byte G, byte B)
{
    /// <summary>Reads the color notations that <see cref="ContentClassifier"/> accepts. Alpha is ignored.</summary>
    public static ColorValue? Parse(string text)
    {
        text = text.Trim();
        if (text.StartsWith('#') && text.Length is 7 or 9
            && uint.TryParse(text.AsSpan(1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return new ColorValue((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        var open = text.IndexOf('(');
        if (open < 0 || !text.EndsWith(')')) return null;
        var parts = text[(open + 1)..^1].Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 3) return null;

        var channels = new byte[3];
        for (var i = 0; i < 3; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
            channels[i] = (byte)Math.Min(value, 255);
        }
        return new ColorValue(channels[0], channels[1], channels[2]);
    }
}
