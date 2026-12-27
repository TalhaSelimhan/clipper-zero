using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ClipperZero.Core;
using Path = System.Windows.Shapes.Path;

namespace ClipperZero.App.Views;

/// <summary>
/// Draws the black shape that hangs from the top edge of the screen, with content inside. The window around it is
/// transparent and keeps its size, and only the shape changes.
/// </summary>
internal sealed class EdgeSurface : Grid
{
    /// <summary>Without a graphics card, blur and shadow would make the movement stutter.</summary>
    private static readonly bool HasEffects = RenderCapability.Tier >> 16 >= 2;

    private readonly FrameworkElement _content;
    private readonly Path _background = new();
    private readonly Grid _clip = new();
    private readonly ScaleTransform _scale = new();
    private readonly DropShadowEffect _shadow = new() { Color = Colors.Black, BlurRadius = 32, ShadowDepth = 7, Direction = 270, Opacity = 0 };
    private readonly BlurEffect _blur = new() { RenderingBias = RenderingBias.Performance };

    public EdgeSurface(FrameworkElement content)
    {
        _content = content;
        content.Opacity = 0; // until the first drawing, or it would flash up without its background
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.RenderTransformOrigin = new Point(0.5, 0);
        content.RenderTransform = _scale;
        if (HasEffects) _background.Effect = _shadow;
        _clip.Children.Add(content);
        Children.Add(_background);
        Children.Add(_clip);
    }

    /// <summary>Anything else that has to be cut off at the shape's outline.</summary>
    public UIElementCollection Overlays => _clip.Children;

    /// <summary>Follows the system setting that turns animations off.</summary>
    public static bool ReducesMotion => !SystemParameters.ClientAreaAnimation;

    /// <param name="shape">What to draw.</param>
    /// <param name="openWidth">The width that the content is made for. It scales with the shape, so its sides are never cut off.</param>
    /// <param name="reveal">How visible the content is, from 0 to 1.</param>
    /// <param name="shadow">How strong the shadow is, from 0 to 1.</param>
    /// <param name="isMoving">False once the shape has come to rest, to draw the content as sharp as possible.</param>
    public void Draw(EdgeShape shape, double openWidth, double reveal, double shadow, bool isMoving)
    {
        var geometry = Geometry(shape);
        _background.Data = geometry;
        // Black in both themes, like the screen's frame. Only a high contrast theme decides for itself.
        _background.Fill = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.Black;
        _shadow.Opacity = 0.45 * shadow;
        _clip.Clip = geometry;

        _scale.ScaleX = _scale.ScaleY = shape.Width / openWidth;
        _content.Opacity = reveal;
        _content.CacheMode = isMoving ? _content.CacheMode ?? new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX) : null;
        _blur.Radius = 20 * (1 - reveal);
        _content.Effect = HasEffects && reveal is > 0 and < 1 ? _blur : null;
    }

    private StreamGeometry Geometry(EdgeShape shape)
    {
        var middle = ActualWidth / 2;
        var points = shape.Outline().ConvertAll(point => new Point(middle + point.X, point.Y));
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], isFilled: true, isClosed: true);
            context.PolyLineTo(points, isStroked: false, isSmoothJoin: true);
        }
        geometry.Freeze();
        return geometry;
    }
}
