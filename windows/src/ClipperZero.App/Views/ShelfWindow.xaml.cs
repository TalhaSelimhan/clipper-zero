using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipperZero.App.Interop;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>Draws the shelf and moves it between its phases. <see cref="ShelfController"/> decides when.</summary>
public partial class ShelfWindow : Window
{
    private readonly ShelfStore _store;
    private readonly EdgeSurface _surface;
    private readonly FrameLoop _loop;
    private readonly TextBlock _count;
    private readonly TextBlock _dropHint;
    /// <summary>
    /// Almost invisible. Windows only sends drags to a transparent window where it has drawn something, so this makes
    /// the area larger in which the shelf notices them.
    /// </summary>
    private readonly Rectangle _catchArea;

    // Everything moves on its own, so a new phase carries on from whatever shape is on screen.
    private readonly MotionValue _openness = new(), _swell = new(), _countRoom = new();
    private readonly MotionValue _pullStrength = new(), _anchorX = new(), _anchorY = new(), _directionX = new(), _directionY = new();
    private readonly ShelfJelly _jelly = new();
    private readonly HashSet<Guid> _expandedGroups = [];
    private readonly Dictionary<Guid, ShelfPicture> _pictures = [];

    public ShelfWindow(ShelfStore store)
    {
        _store = store;
        InitializeComponent();
        (Shelf.Width, Shelf.Height) = (ShelfGeometry.OpenSize.X, ShelfGeometry.OpenSize.Y);
        Width = Shelf.Width + ShelfGeometry.SideMargin * 2;
        Height = Shelf.Height + ShelfGeometry.BottomMargin;

        _count = OverlayText(12);
        _count.FontWeight = FontWeights.SemiBold;
        _dropHint = OverlayText(13);
        _dropHint.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _dropHint.Text = "\uE896"; // an arrow pointing down to a line

        Content = null;
        _surface = new EdgeSurface(Shelf);
        _surface.Overlays.Add(_count);
        _surface.Overlays.Add(_dropHint);
        _catchArea = new Rectangle
        {
            Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _surface.Children.Insert(0, _catchArea);
        Content = _surface;

        _loop = new FrameLoop(Draw);
        ShowItems();
        SetTargeted(false);
    }

    /// <summary>The user drags these items, which belong to one tile.</summary>
    internal event Action<IReadOnlyList<ShelfItem>>? DragRequested;

    public ShelfPhase Phase { get; private set; } = ShelfPhase.Closed;

    private bool HoldsItems => _store.Items.Count > 0;

    // ---- Phases ----

    public void GoTo(ShelfPhase phase)
    {
        var time = FrameLoop.Now;
        var wasOpen = Phase == ShelfPhase.Open;
        Phase = phase;

        void Animate(MotionValue value, double target)
        {
            if (EdgeSurface.ReducesMotion) value.Set(target);
            else if (phase != ShelfPhase.Closed) value.SpringTo(target, time, Motion.OpenPeriod, Motion.OpenDamping);
            // Like the clipboard panel, the open shelf closes without a bounce.
            else if (wasOpen) value.EaseTo(target, time, Motion.CloseDuration);
            else value.SpringTo(target, time, Motion.SwellClosePeriod, Motion.SwellCloseDamping);
        }

        Animate(_openness, phase == ShelfPhase.Open ? 1 : 0);
        Animate(_swell, phase == ShelfPhase.Swollen ? 1 : 0);
        Animate(_countRoom, HoldsItems ? 1 : 0);
        Animate(_pullStrength, 0); // part of the same movement, so the stretch flows into the new shape
        if (phase != ShelfPhase.Swollen) _jelly.Follow(0, 0, time);

        Shelf.IsHitTestVisible = phase == ShelfPhase.Open;
        var catchSize = phase switch
        {
            ShelfPhase.Swollen => ShelfGeometry.CatchSize,
            ShelfPhase.Open => ShelfGeometry.OpenSize,
            _ => default,
        };
        (_catchArea.Width, _catchArea.Height) = (catchSize.X, catchSize.Y);
        Redraw();
    }

    /// <summary>Stretches the tab towards the drag, or lets it ease back when there is nothing to reach for.</summary>
    internal void PullTowards(ShelfPull? target)
    {
        if (EdgeSurface.ReducesMotion || (target is null && _pullStrength.Target == 0)) return;
        var time = FrameLoop.Now;
        if (target is { } pull)
        {
            if (pull.Strength == _pullStrength.Target && pull.Anchor == new Vec(_anchorX.Target, _anchorY.Target)) return;
            if (_pullStrength.Target == 0)
            {
                // Start on the side that the drag is on, instead of sliding there from the last one.
                _anchorX.Set(pull.Anchor.X);
                _anchorY.Set(pull.Anchor.Y);
                _directionX.Set(pull.Direction.X);
                _directionY.Set(pull.Direction.Y);
            }
            Follow(_anchorX, pull.Anchor.X);
            Follow(_anchorY, pull.Anchor.Y);
            Follow(_directionX, pull.Direction.X);
            Follow(_directionY, pull.Direction.Y);
        }
        Follow(_pullStrength, target?.Strength ?? 0);
        _loop.Start();

        void Follow(MotionValue value, double to) => value.SpringTo(to, time, Motion.PullPeriod, Motion.PullDamping);
    }

    /// <summary>Lets the tab wobble along with the drag's sideways speed.</summary>
    internal void Wobble(double sway, double ripple)
    {
        if (EdgeSurface.ReducesMotion) return;
        _jelly.Follow(sway, ripple, FrameLoop.Now);
        if (!_jelly.IsStill(FrameLoop.Now)) _loop.Start();
    }

    /// <summary>Lights up the open shelf while something is over it that can be dropped.</summary>
    public void SetTargeted(bool isTargeted) => AreaBrush.Opacity = isTargeted ? 0.12 : 0.05;

    private void Redraw()
    {
        if (!IsLoaded) return;
        if (Draw(FrameLoop.Now)) _loop.Start();
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        Redraw();
    }

    private bool Draw(double time)
    {
        var isMoving = !(_openness.IsSettled(time) && _swell.IsSettled(time) && _countRoom.IsSettled(time) && _pullStrength.IsSettled(time)
            && _anchorX.IsSettled(time, 0.05) && _anchorY.IsSettled(time, 0.05) && _directionX.IsSettled(time) && _directionY.IsSettled(time)
            && _jelly.IsStill(time));
        double openness = Read(_openness), swell = Read(_swell), countRoom = Read(_countRoom);
        var pull = new ShelfPull(new Vec(Read(_anchorX), Read(_anchorY)), new Vec(Read(_directionX), Read(_directionY)), Read(_pullStrength));
        var shape = ShelfGeometry.Shape(openness, swell, countRoom, pull, isMoving ? _jelly.At(time) : default);

        _surface.Draw(shape, ShelfGeometry.OpenSize.X, Motion.Reveal(openness, 0.2, 0.8), Math.Clamp(openness, 0, 1), isMoving);
        Place(_count, ShelfGeometry.CountPosition(shape, openness), Motion.Reveal(countRoom, 0, 0.5));
        Place(_dropHint, new Vec(0, shape.Height / 2), Motion.Reveal(swell, 0.5, 1) * (1 - Math.Clamp(countRoom + openness, 0, 1)));

        // Out of sight. Also not in the way of the mouse any more.
        if (!isMoving && Phase == ShelfPhase.Closed && !HoldsItems) Hide();
        return isMoving;

        double Read(MotionValue value) => isMoving ? value.At(time) : value.Target;
    }

    private static TextBlock OverlayText(double size) => new()
    {
        FontSize = size,
        Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.White,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        RenderTransform = new TranslateTransform(),
    };

    private static void Place(TextBlock text, Vec middle, double opacity)
    {
        var position = (TranslateTransform)text.RenderTransform;
        (position.X, position.Y) = (middle.X, middle.Y - text.ActualHeight / 2);
        text.Opacity = opacity;
    }

    // ---- Items ----

    /// <summary>Brings the tiles and the count up to date with the store.</summary>
    public void ShowItems()
    {
        var items = _store.Items;
        // The last number stays while it fades out, instead of changing to 0.
        if (items.Count > 0) _count.Text = items.Count.ToString();
        AutomationProperties.SetName(_count, $"{items.Count} items on the shelf");
        ShelfTitle.Visibility = EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        foreach (var gone in _pictures.Keys.Except(items.Select(item => item.Id)).ToList()) _pictures.Remove(gone);
        Tiles.Children.Clear();
        foreach (var group in _store.Groups)
        {
            if (group.Items.Count > 1 && _expandedGroups.Contains(group.Id)) Tiles.Children.Add(Expanded(group));
            else Tiles.Children.Add(Tile(group.Items, () => Toggle(group)));
        }
    }

    /// <summary>Looks again whether the files are still there, since they can move while the shelf is closed.</summary>
    public void RefreshItems()
    {
        _pictures.Clear();
        ShowItems();
        Scroller.ScrollToHome();
    }

    private ShelfTile Tile(IReadOnlyList<ShelfItem> items, Action whenClicked)
    {
        var pictures = items.Take(ShelfTile.PileSize).Select(PictureOf).ToList();
        var tile = new ShelfTile(items, pictures);
        tile.Clicked += whenClicked;
        tile.RemoveClicked += () => _store.Remove([.. items.Select(item => item.Id)]);
        tile.DragStarted += () => DragRequested?.Invoke(items);
        return tile;
    }

    private ShelfPicture PictureOf(ShelfItem item)
    {
        if (!_pictures.TryGetValue(item.Id, out var picture)) _pictures[item.Id] = picture = new ShelfPicture(item);
        return picture;
    }

    private Border Expanded(ShelfGroup group)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var back = new Button
        {
            Style = (Style)FindResource("QuietButton"),
            Focusable = false,
            Padding = new Thickness(4, 0, 4, 0),
            Content = new TextBlock { Style = (Style)FindResource("Glyph"), Text = "\uE76B", FontSize = 11 },
        };
        AutomationProperties.SetName(back, "Show as one group");
        back.Click += (_, _) => Toggle(group);
        row.Children.Add(back);
        foreach (var item in group.Items) row.Children.Add(Tile([item], () => { }));
        return new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(10),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
        };
    }

    private void Toggle(ShelfGroup group)
    {
        if (group.Items.Count < 2) return;
        if (!_expandedGroups.Remove(group.Id)) _expandedGroups.Add(group.Id);
        ShowItems();
    }

    private void OnClear(object sender, RoutedEventArgs e) => _store.Clear();

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }
}
