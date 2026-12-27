using System.Windows;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>Lets the clipboard panel grow out of the top edge of the screen, and shrink back into it.</summary>
internal sealed class PanelMorph
{
    /// <summary>Transparent space around the open panel for its shadow, flared corners and spring overshoot.</summary>
    private const double SideMargin = 64, BottomMargin = 72;
    private const double FadeDuration = 0.12;
    private static readonly Vec Closed = new(160, 0);

    private readonly EdgeSurface _surface;
    private readonly Vec _open;
    private readonly MotionValue _openness = new();
    private readonly FrameLoop _loop;
    private Action? _whenClosed;

    /// <summary>Takes over the window's content.</summary>
    public PanelMorph(Window window)
    {
        _open = new Vec(window.Width, window.Height);
        _loop = new FrameLoop(Draw);
        var content = (FrameworkElement)window.Content;
        (content.Width, content.Height) = (window.Width, window.Height);
        window.Content = null;
        window.Content = _surface = new EdgeSurface(content);
        window.Width += SideMargin * 2;
        window.Height += BottomMargin;
    }

    /// <summary>Carries on from the current shape if the panel was just closing.</summary>
    public void Open()
    {
        _whenClosed = null;
        if (EdgeSurface.ReducesMotion) _openness.EaseTo(1, FrameLoop.Now, FadeDuration);
        else _openness.SpringTo(1, FrameLoop.Now, Motion.OpenPeriod, Motion.OpenDamping);
        Draw(FrameLoop.Now); // so that the first frame never shows an old state
        _loop.Start();
    }

    public void Close(Action whenClosed)
    {
        _whenClosed = whenClosed;
        _openness.EaseTo(0, FrameLoop.Now, EdgeSurface.ReducesMotion ? FadeDuration : Motion.CloseDuration);
        _loop.Start();
    }

    private bool Draw(double time)
    {
        var isMoving = !_openness.IsSettled(time);
        var openness = isMoving ? _openness.At(time) : _openness.Target;
        // The content shows once the shape is large enough to hold it, and fades over most of the way back.
        var reveal = _whenClosed is null ? Motion.Reveal(openness, 0.2, 0.8) : Motion.Reveal(openness, 0.1, 1);

        if (EdgeSurface.ReducesMotion)
        {
            _surface.Opacity = openness;
            _surface.Draw(EdgeShape.Between(Closed, _open, 1), _open.X, 1, 1, isMoving: false);
        }
        else
        {
            _surface.Opacity = 1;
            _surface.Draw(EdgeShape.Between(Closed, _open, openness), _open.X, reveal, Math.Clamp(openness, 0, 1), isMoving);
        }

        if (!isMoving && _whenClosed is { } whenClosed)
        {
            _whenClosed = null;
            whenClosed();
        }
        return isMoving;
    }
}
