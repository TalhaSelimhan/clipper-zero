using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipperZero.App.Services;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>The larger view of an item that Tab opens. Content is loaded only while it is on screen.</summary>
public sealed class ItemPreview : ContentControl
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(RowView), typeof(ItemPreview), new PropertyMetadata((preview, _) => ((ItemPreview)preview).Update()));

    private const int MaxTextLength = 20_000;
    private const int MaxFiles = 6;

    public ItemPreview()
    {
        Focusable = false;
        IsVisibleChanged += (_, _) => Update();
    }

    public RowView? Row
    {
        get => (RowView?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    private void Update() => Content = IsVisible && Row is { } row ? Build(row.Item) : null;

    private FrameworkElement Build(PanelItem item)
    {
        if (item.IsSecure) return SecureNotice();
        if (item.Snippet is { } snippet) return TextBlockOf(snippet.Value);
        if (App.Current.Store.GetClipContent(item.Id) is not { } content) return Message("No content");

        switch (content.ContentType)
        {
            case ClipContentType.Image:
                return ImageTools.Load(content.Content, 1280, 400) is { } image
                    ? new Image { Source = image, MaxHeight = 200, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }
                    : Message("This image cannot be shown");
            case ClipContentType.Color when ColorValue.Parse(content.PlainText!) is { } color:
                return ColorSample(color, content.PlainText!);
            case ClipContentType.File:
                return Files(FileList.Decode(content.Content));
            default:
                return TextBlockOf(content.PlainText ?? "");
        }
    }

    private Border TextBlockOf(string text)
    {
        if (text.Length > MaxTextLength) text = text[..MaxTextLength] + "\n…";
        var box = new TextBox
        {
            Style = (Style)FindResource("BareTextBox"),
            Text = text,
            IsReadOnly = true,
            Focusable = false,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            MaxHeight = 240,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Cursor = Cursors.Arrow,
        };
        var frame = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Child = box };
        frame.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        return frame;
    }

    private StackPanel SecureNotice()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 12), HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Glyph"), Text = "\uE72E", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(Message("Secure content"));
        return panel;
    }

    private StackPanel ColorSample(ColorValue color, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
        });
        var label = Message(text);
        label.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        label.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(label);
        return panel;
    }

    private StackPanel Files(IReadOnlyList<string> paths)
    {
        var panel = new StackPanel();
        var imageSize = paths.Count == 1 ? 96 : 36;
        foreach (var path in paths.Take(MaxFiles)) panel.Children.Add(FileRow(path, imageSize));
        if (paths.Count > MaxFiles) panel.Children.Add(Message($"+{paths.Count - MaxFiles} more"));
        return panel;
    }

    private DockPanel FileRow(string path, int imageSize)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var image = new Image { Width = imageSize, Height = imageSize, Margin = new Thickness(0, 0, 12, 0), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        var name = new TextBlock { Text = FileList.NameOf(path), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var details = Message("Loading preview...");
        var folder = Message("");
        folder.TextTrimming = TextTrimming.CharacterEllipsis;

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(name);
        texts.Children.Add(details);
        if (imageSize > 36) texts.Children.Add(folder);
        row.Children.Add(image);
        row.Children.Add(texts);
        _ = LoadAsync();
        return row;

        // Thumbnails can take a while, above all on network drives.
        async Task LoadAsync()
        {
            var loaded = await Task.Run(() => FileDetails.Load(path, imageSize * 2));
            details.Text = loaded is null ? "File no longer available" : loaded.TypeAndSize ?? "";
            folder.Text = loaded?.Folder ?? "";
            image.Source = loaded?.Image;
        }
    }

    private TextBlock Message(string text) => new() { Style = (Style)FindResource("Caption"), Text = text };
}
