namespace ClipperZero.Core;

public enum ShelfPhase
{
    /// <summary>Out of sight, or a small tab with a count while the shelf holds something.</summary>
    Closed,
    /// <summary>A tab that shows during a drag, to say that things can be dropped there.</summary>
    Swollen,
    Open,
}

/// <summary>How the tab stretches towards something being dragged nearby.</summary>
/// <param name="Anchor">The spot on its edge nearest to the drag, where the stretch is centred.</param>
/// <param name="Direction">Points from the anchor to the drag, with a length of 1.</param>
/// <param name="Strength">From 0, no stretch, to 1, when the drag is about to be caught.</param>
public readonly record struct ShelfPull(Vec Anchor, Vec Direction, double Strength);

/// <summary>Sizes and distances of the shelf. All positions are measured from the middle of the screen's top edge.</summary>
public static class ShelfGeometry
{
    public static readonly Vec OpenSize = new(440, 164);
    /// <summary>The top of the open shelf, which holds the title and the count.</summary>
    public const double HeaderHeight = 32;
    /// <summary>Transparent space around the open shelf for its shadow, flared corners and spring overshoot.</summary>
    public const double SideMargin = 56, BottomMargin = 48;

    private static readonly Vec Hidden = new(120, 0);
    private static readonly Vec CountTab = new(44, 18);
    private static readonly Vec DragTab = new(200, 34);
    /// <summary>How far the count is from the right edge of the open shelf.</summary>
    private const double OpenCountInset = 28;
    /// <summary>How near a drag has to come to the tab, on each side and below, before the shelf opens.</summary>
    private static readonly Vec CatchDistance = new(70, 32);
    /// <summary>How far outside that area a drag starts to pull on the tab.</summary>
    private const double PullRange = 290;

    /// <param name="openness">From the tab (0) to the open shelf (1).</param>
    /// <param name="swell">From the closed shelf (0) to the tab shown during a drag (1).</param>
    /// <param name="count">From out of sight (0) to the small tab with the count (1).</param>
    public static EdgeShape Shape(double openness, double swell, double count, ShelfPull pull = default, ShelfWobble wobble = default)
    {
        var closed = Between(Between(Hidden, CountTab, count), DragTab, swell);
        closed = new Vec(Math.Max(closed.X, 0), Math.Max(closed.Y, 0));
        // Limited first, so that a hard shake cannot outrun a tab that is still growing.
        var room = Math.Clamp(swell, 0, 1);
        return EdgeShape.Between(closed, OpenSize, openness) with
        {
            Pull = pull,
            Wobble = new ShelfWobble(Limit(wobble.Sway, EdgeShape.MaxSway) * room, Limit(wobble.Ripple, EdgeShape.MaxRipple) * room),
        };
    }

    public static EdgeShape Shape(ShelfPhase phase, bool holdsItems) =>
        Shape(phase == ShelfPhase.Open ? 1 : 0, phase == ShelfPhase.Swollen ? 1 : 0, holdsItems ? 1 : 0);

    /// <summary>
    /// Where the middle of the count is. It rides along with the shape's right edge, so it stays in view all the way
    /// between the open shelf and its place in the small tab.
    /// </summary>
    public static Vec CountPosition(EdgeShape shape, double openness)
    {
        var open = Math.Clamp(openness, 0, 1);
        return new Vec((shape.Width / 2 - OpenCountInset) * open, Math.Min(shape.Height, HeaderHeight) / 2);
    }

    public static bool Contains(ShelfPhase phase, bool holdsItems, Vec point, double margin = 0)
    {
        var shape = Shape(phase, holdsItems);
        return Math.Abs(point.X) <= shape.Width / 2 + margin && point.Y >= -margin && point.Y <= shape.Height + margin;
    }

    /// <summary>The shelf opens when a drag enters this area, which hangs from the middle of the edge.</summary>
    public static Vec CatchSize => new(DragTab.X + CatchDistance.X * 2, DragTab.Y + CatchDistance.Y);

    /// <summary>The pull of a drag at <paramref name="location"/>, or null when it is too far away to have any.</summary>
    public static ShelfPull? PullTowards(Vec location)
    {
        var distanceToCatch = (location - Nearest(location, CatchSize)).Length;
        if (distanceToCatch >= PullRange) return null;

        var anchor = Nearest(location, DragTab);
        var offset = location - anchor;
        if (offset.Length <= 0) return null;

        // Squared, so the tab barely reacts at first and reaches out as the drag gets close.
        var closeness = 1 - distanceToCatch / PullRange;
        return new ShelfPull(anchor, offset * (1 / offset.Length), closeness * closeness);
    }

    /// <summary>Flattens out towards the limit instead of stopping there abruptly.</summary>
    private static double Limit(double value, double limit) => limit * Math.Tanh(value / limit);

    private static Vec Nearest(Vec point, Vec size) =>
        new(Math.Clamp(point.X, -size.X / 2, size.X / 2), Math.Clamp(point.Y, 0, size.Y));

    private static Vec Between(Vec from, Vec to, double progress) => from + (to - from) * progress;
}
