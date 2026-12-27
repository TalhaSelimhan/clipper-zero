using System.Text;
using System.Text.RegularExpressions;

namespace ClipperZero.Core;

/// <summary>The clipboard formats the app understands, as read from the system.</summary>
public sealed record RawClipboard
{
    public string? Text { get; init; }
    public byte[]? Rtf { get; init; }
    public byte[]? Png { get; init; }
    public IReadOnlyList<string> Files { get; init; } = [];
}

public static partial class ContentClassifier
{
    public static ClipContent? Classify(RawClipboard raw)
    {
        if (raw.Files.Count > 0)
            return new ClipContent(ClipContentType.File, FileList.Encode(raw.Files), FileList.Describe(raw.Files));

        // Text wins over images here, unlike on macOS. Excel and other Office apps put a bitmap of the
        // selection next to the text, and copying cells must not turn into a picture.
        if (!string.IsNullOrEmpty(raw.Text))
        {
            var trimmed = raw.Text.Trim();
            if (IsLink(trimmed)) return FromText(ClipContentType.Link, trimmed);

            // Windows has no clipboard format for colors. Color pickers copy text such as #FF8800.
            if (ColorText().IsMatch(trimmed)) return FromText(ClipContentType.Color, trimmed);

            return raw.Rtf is { Length: > 0 }
                ? new ClipContent(ClipContentType.RichText, raw.Rtf, raw.Text)
                : FromText(ClipContentType.Text, raw.Text);
        }

        if (raw.Png is { Length: > 0 }) return new ClipContent(ClipContentType.Image, raw.Png, null);

        return null;
    }

    private static ClipContent FromText(ClipContentType type, string text) =>
        new(type, Encoding.UTF8.GetBytes(text), text);

    private static bool IsLink(string text) =>
        (text.StartsWith("http://", StringComparison.Ordinal) || text.StartsWith("https://", StringComparison.Ordinal))
        && !text.Any(char.IsWhiteSpace)
        && Uri.TryCreate(text, UriKind.Absolute, out _);

    // Three-digit hex is left out on purpose: "#123" is far more often an issue number.
    [GeneratedRegex(@"^(#([0-9a-f]{6}|[0-9a-f]{8})|rgba?\(\s*\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3}\s*(,\s*[\d.]+%?\s*)?\))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColorText();
}
