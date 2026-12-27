using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipperZero.App.Services;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>What a tile shows of one item. Loaded once and kept while the tiles are rebuilt around it.</summary>
internal sealed class ShelfPicture
{
    private readonly ShelfItem _item;

    public ShelfPicture(ShelfItem item)
    {
        _item = item;
        if (!item.IsLink) _ = LoadAsync();
    }

    public event Action? Changed;

    /// <summary>What is in the file, or null if there is nothing to show.</summary>
    public ImageSource? Preview { get; private set; }
    public ImageSource? Icon { get; private set; }
    public bool IsMissing { get; private set; }

    // Files can be slow to read, above all on network drives.
    private async Task LoadAsync()
    {
        const int PreviewSize = 168, IconSize = 96;
        var path = _item.Target;
        (IsMissing, Preview, Icon) = await Task.Run(() =>
        {
            if (_item.IsMissing) return (true, null, null);
            var preview = FileDetails.LoadPreview(path, PreviewSize);
            return (false, preview, preview is null ? FileDetails.LoadIcon(path, IconSize) : null);
        });
        Changed?.Invoke();
    }
}

/// <summary>One item, or a pile of items that were dropped together.</summary>
internal sealed class ShelfTile : Grid
{
    /// <summary>How many items of a pile can be seen.</summary>
    public const int PileSize = 3;

    private const double PreviewWidth = 84, PreviewHeight = 60, IconSize = 48;
    /// <summary>How far the mouse has to move before a press counts as a drag.</summary>
    private const double DragThreshold = 4;
    /// <summary>How the items of a pile are turned, from the front to the back.</summary>
    private static readonly double[] PileAngles = [0, -8, 7];

    private readonly IReadOnlyList<ShelfItem> _items;
    private readonly IReadOnlyList<ShelfPicture> _pictures;
    private readonly Grid _pile = new() { Width = PreviewWidth, Height = PreviewHeight };
    private readonly TextBlock _title;
    private Point? _pressedAt;

    public ShelfTile(IReadOnlyList<ShelfItem> items, IReadOnlyList<ShelfPicture> pictures)
    {
        (_items, _pictures) = (items, pictures);
        (Width, Height) = (96, 96);
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent; // so that the space between the picture and the text can be grabbed too
        ToolTip = string.Join('\n', items.Select(item => item.Name));

        _title = new TextBlock
        {
            FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 5, 4, 0),
        };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _pile, _title } });

        var remove = new Button
        {
            Style = (Style)Application.Current.FindResource("QuietButton"),
            Focusable = false,
            Padding = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Content = new TextBlock { Style = (Style)Application.Current.FindResource("Glyph"), Text = "\uE711", FontSize = 9 },
        };
        remove.SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        remove.Click += (_, _) => RemoveClicked?.Invoke();
        AutomationProperties.SetName(remove, $"Remove {Describe()}");
        Children.Add(remove);

        foreach (var picture in pictures) picture.Changed += Show;
        Unloaded += (_, _) =>
        {
            foreach (var picture in pictures) picture.Changed -= Show;
        };
        Show();
    }

    public event Action? Clicked;
    public event Action? RemoveClicked;
    public event Action? DragStarted;

    private bool IsPile => _items.Count > 1;

    private string Describe() => IsPile ? $"{_items.Count} items" : _items[0].Name;

    private void Show()
    {
        _title.Text = !IsPile && _pictures[0].IsMissing ? "Missing" : Describe();
        _pile.Children.Clear();
        for (var index = _pictures.Count - 1; index >= 0; index--)
        {
            var picture = Draw(_items[index], _pictures[index]);
            picture.Opacity = _pictures[index].IsMissing ? 0.5 : 1;
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            picture.VerticalAlignment = VerticalAlignment.Center;
            if (IsPile)
            {
                picture.RenderTransformOrigin = new Point(0.5, 0.5);
                picture.RenderTransform = new TransformGroup { Children = { new ScaleTransform(0.85, 0.85), new RotateTransform(PileAngles[index]) } };
            }
            _pile.Children.Add(picture);
        }
    }

    private static FrameworkElement Draw(ShelfItem item, ShelfPicture picture)
    {
        if (picture.Preview is { } preview)
        {
            var scale = Math.Min(PreviewWidth / preview.Width, PreviewHeight / preview.Height);
            return new Border
            {
                Width = preview.Width * scale,
                Height = preview.Height * scale,
                CornerRadius = new CornerRadius(4),
                Background = new ImageBrush(preview) { Stretch = Stretch.Fill },
                // Keeps dark pictures apart from the dark shelf.
                BorderBrush = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)),
                BorderThickness = new Thickness(0.5),
            };
        }
        if (picture.Icon is { } icon) return new Image { Source = icon, Width = IconSize, Height = IconSize };
        return new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Glyph"),
            FontSize = 32,
            Text = item.IsLink ? "\uE71B" : picture.IsMissing ? "\uE9CE" : "",
        };
    }

    // ---- Mouse ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressedAt = e.GetPosition(this);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressedAt is not { } start || (e.GetPosition(this) - start).Length < DragThreshold) return;
        _pressedAt = null;
        ReleaseMouseCapture();
        DragStarted?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressedAt is null) return; // it became a drag
        _pressedAt = null;
        ReleaseMouseCapture();
        Clicked?.Invoke();
    }
}
