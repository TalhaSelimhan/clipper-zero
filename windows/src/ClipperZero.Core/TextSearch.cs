using System.Globalization;

namespace ClipperZero.Core;

public static class TextSearch
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    /// <summary>
    /// Case- and accent-insensitive search that gives the same answer in every system language.
    /// The current culture is deliberately not used: under Turkish rules "image" would not find "IMAGE".
    /// </summary>
    public static bool Contains(string? text, string query)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return Compare.IndexOf(Fold(text), Fold(query), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    // Dotless ı is a separate letter to the comparer, so İSTANBUL, ıstanbul and istanbul would not all match.
    private static string Fold(string value) => value.Replace('ı', 'i').Replace('İ', 'i');
}
