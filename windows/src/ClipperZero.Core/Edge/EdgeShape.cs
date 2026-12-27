namespace ClipperZero.Core;

/// <summary>A position or direction in device-independent pixels. On the edge shapes, x is measured from the
/// middle of the screen and y down from its top edge.</summary>
public readonly record struct Vec(double X, double Y)
{
    public double Length => Math.Sqrt(X * X + Y * Y);
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, double factor) => new(a.X * factor, a.Y * factor);
}

/// <summary>
/// A shape that hangs from the top edge of the screen, like the notch of a MacBook: flush with the edge, with corners
/// that flare outwards at the top and round inwards at the bottom. It can stretch towards a drag and wobble.
/// </summary>
public readonly record struct EdgeShape(double Width, double Height, double FlareRadius, double CornerRadius)
{
    public const double OpenFlareRadius = 20, OpenCornerRadius = 28;

    /// <summary>The most that the wobble can bend the shape.</summary>
    public const double MaxSway = 16, MaxRipple = 8;

    /// <summary>How far the outline continues above the screen edge, so that no soft edge or shadow shows there.</summary>
    private const double Overscan = 40;
    /// <summary>How far the edge reaches out at full strength.</summary>
    private const double Reach = 26;
    /// <summary>How far along the edge the stretch spreads. Well above <see cref="Reach"/>, so the outline cannot fold over itself.</summary>
    private const double Spread = 44;
    /// <summary>Length of the pieces that the outline is made of where it is curved or bent.</summary>
    private const double Step = 2;

    public ShelfPull Pull { get; init; }
    public ShelfWobble Wobble { get; init; }

    /// <summary>
    /// The shape part way from <paramref name="closed"/> (progress 0) to <paramref name="open"/> (1). Springs push the
    /// progress past 1, where the shape stretches a little. Both the panel and the shelf use this, so they move the same way.
    /// </summary>
    public static EdgeShape Between(Vec closed, Vec open, double progress)
    {
        var target = Math.Max(progress, 0);
        // Width leads and height follows, so the shape swells sideways before it drops.
        var wide = target + 0.35 * target * (1 - target);
        var high = Math.Pow(target, 1.25);
        double closedFlare = closed.Y * 0.18, closedCorner = closed.Y * 0.3;
        return new EdgeShape(
            closed.X + (open.X - closed.X) * wide,
            closed.Y + (open.Y - closed.Y) * high,
            closedFlare + (OpenFlareRadius - closedFlare) * wide,
            closedCorner + (OpenCornerRadius - closedCorner) * wide);
    }

    /// <summary>The corners of the outline as a closed polygon, fine enough to look round.</summary>
    public List<Vec> Outline()
    {
        double left = -Width / 2, right = Width / 2, bottom = Height;
        // Corners ease into the straight edges instead of switching abruptly to an arc. That takes 1.3 times the radius.
        var flare = Math.Min(FlareRadius * 1.3, Height / 2);
        var corner = Math.Max(Math.Min(Math.Min(CornerRadius * 1.3, Height - flare), Width / 2), 0);
        double flareHandle = flare * 0.27, cornerHandle = corner * 0.27;

        var points = new List<Vec>(512) { new(left - flare, -Overscan) };
        var bends = Pull.Strength > 0.001 || Math.Abs(Wobble.Sway) > 0.05 || Math.Abs(Wobble.Ripple) > 0.05;

        Line(new(left - flare, 0));
        Curve(new(left - flareHandle, 0), new(left, flareHandle), new(left, flare));
        Line(new(left, bottom - corner));
        Curve(new(left, bottom - cornerHandle), new(left + cornerHandle, bottom), new(left + corner, bottom));
        Line(new(right - corner, bottom));
        Curve(new(right - cornerHandle, bottom), new(right, bottom - cornerHandle), new(right, bottom - corner));
        Line(new(right, flare));
        Curve(new(right, flareHandle), new(right + flareHandle, 0), new(right + flare, 0));
        Line(new(right + flare, -Overscan));

        if (bends)
        {
            for (var index = 0; index < points.Count; index++) points[index] = Bend(points[index]);
        }
        return points;

        void Line(Vec end)
        {
            var start = points[^1];
            var pieces = bends ? Pieces((end - start).Length) : 1;
            for (var piece = 1; piece <= pieces; piece++) points.Add(start + (end - start) * ((double)piece / pieces));
        }

        void Curve(Vec control1, Vec control2, Vec end)
        {
            var start = points[^1];
            var pieces = Pieces((control1 - start).Length + (control2 - control1).Length + (end - control2).Length);
            for (var piece = 1; piece <= pieces; piece++)
            {
                double t = (double)piece / pieces, rest = 1 - t;
                points.Add(start * (rest * rest * rest) + control1 * (3 * rest * rest * t) + control2 * (3 * rest * t * t) + end * (t * t * t));
            }
        }
    }

    private static int Pieces(double length) => Math.Max((int)Math.Ceiling(length / Step), 1);

    private Vec Bend(Vec point)
    {
        var stretched = Stretch(point);
        // The shape hangs from the screen edge: the lower a point is, the further it swings.
        var hang = Math.Max(stretched.Y, 0) / Math.Max(Height, 1);
        var across = Math.Clamp(point.X / Math.Max(Width, 1), -0.5, 0.5);
        return new Vec(
            stretched.X + Wobble.Sway * Math.Min(hang, 1.5),
            stretched.Y + Wobble.Ripple * Math.Min(hang, 1) * Math.Sin(2 * Math.PI * across));
    }

    /// <summary>Moves a point of the outline towards the drag, less the further it is from the anchor.</summary>
    private Vec Stretch(Vec point)
    {
        // Points above the screen edge move with the edge, so the shape stays flush with it.
        var depth = Math.Max(point.Y, 0);
        double x = point.X - Pull.Anchor.X, y = depth - Pull.Anchor.Y;
        var amount = Reach * Math.Max(Pull.Strength, 0) * Math.Exp(-(x * x + y * y) / (2 * Spread * Spread));
        return new Vec(
            point.X + Pull.Direction.X * amount,
            point.Y + Pull.Direction.Y * amount * Math.Min(depth / Math.Max(Pull.Anchor.Y, 1), 1));
    }
}
