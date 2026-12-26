using System.Windows.Media;
using ClipperZero.App.Services;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>A clip or snippet the way the lists show it.</summary>
public sealed class RowView
{
    private const string HiddenValue = "••••••••";

    public RowView(PanelItem item)
    {
        Item = item;
        IsSecure = item.IsSecure;

        if (item.Snippet is { } snippet)
        {
            Badge = "SNP";
            BadgeBrush = Snippets;
            Icon = "\uE8C8";
            Title = snippet.Name;
            Subtitle = snippet.IsSecure ? HiddenValue : FirstLine(snippet.Value);
            Age = RelativeTime.Describe(snippet.CreatedAt, DateTimeOffset.UtcNow);
            AccessibleName = $"{(IsSecure ? "Secure snippet" : "Snippet")}: {snippet.Name}";
            return;
        }

        var clip = item.Clip!;
        (Badge, BadgeBrush, Icon) = clip.ContentType switch
        {
            ClipContentType.Text => ("TXT", Purple, "\uE8A5"),
            ClipContentType.RichText => ("RTF", Purple, "\uE8D2"),
            ClipContentType.Image => ("IMG", Green, "\uE8B9"),
            ClipContentType.File => ("FILE", Gray, "\uE7C3"),
            ClipContentType.Color => ("CLR", Amber, "\uE790"),
            _ => ("URL", Blue, "\uE71B"),
        };
        if (IsSecure) Icon = "\uE72E";
        Title = clip.PreviewText is { } text ? FirstLine(text)
            : IsSecure ? "Secure image"
            : clip.Thumbnail is null ? "Image" : "";
        Thumbnail = clip.Thumbnail is { } thumbnail ? ImageTools.Load(thumbnail, 192, 96) : null;
        IsPinned = clip.IsPinned;
        Origin = IsSecure ? clip.SecureLabel : clip.SourceAppName;
        Age = RelativeTime.Describe(clip.CreatedAt, DateTimeOffset.UtcNow);
        AccessibleName = $"{(IsSecure ? "Secure " : "")}{Badge}: {(Title.Length > 0 ? Title : "Image")}";
    }

    private static readonly Brush Purple = Frozen(0xAF, 0x52, 0xDE);
    private static readonly Brush Green = Frozen(0x2E, 0x9E, 0x4F);
    private static readonly Brush Gray = Frozen(0x7A, 0x7A, 0x80);
    private static readonly Brush Amber = Frozen(0xB8, 0x86, 0x0B);
    private static readonly Brush Blue = Frozen(0x1F, 0x7A, 0xE0);
    private static readonly Brush Snippets = Frozen(0x1A, 0x8F, 0x96);

    public PanelItem Item { get; }
    public string Badge { get; }
    public Brush BadgeBrush { get; }
    public string Icon { get; }
    public string Title { get; }

    /// <summary>Title for places too small for a thumbnail.</summary>
    public string CompactTitle => Title.Length > 0 ? Title : "Image";
    public string? Subtitle { get; }
    public ImageSource? Thumbnail { get; }
    public bool IsPinned { get; }
    public bool IsSecure { get; }
    public string? Origin { get; }
    public string Age { get; }
    public string AccessibleName { get; }

    public override string ToString() => AccessibleName;

    private static string FirstLine(string text)
    {
        text = text.Trim();
        var end = text.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 ? text : text[..end] + " …";
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
