namespace ClipperZero.Core;

/// <summary>A number that moves on its own. A new target carries on from the value, and for springs the speed, of that moment.</summary>
public sealed class MotionValue(double value = 0)
{
    private Spring? _spring;
    private (double From, double StartedAt, double Duration)? _easing;

    public double Target { get; private set; } = value;

    public double At(double time)
    {
        if (_spring is { } spring) return spring.At(time).Value;
        if (_easing is not { } easing) return Target;
        var progress = Motion.EaseClose((time - easing.StartedAt) / easing.Duration);
        return easing.From + (Target - easing.From) * progress;
    }

    /// <summary>Springs settle at different speeds for large and small numbers, so <paramref name="tolerance"/> is in the value's own unit.</summary>
    public bool IsSettled(double time, double tolerance = 0.001)
    {
        if (_easing is { } easing) return time >= easing.StartedAt + easing.Duration;
        if (_spring is not { } spring) return true;
        var (value, velocity) = spring.At(time);
        return Math.Abs(value - Target) < tolerance && Math.Abs(velocity) < tolerance * 20;
    }

    public void Set(double value)
    {
        Target = value;
        _spring = null;
        _easing = null;
    }

    public void SpringTo(double target, double time, double period, double damping)
    {
        var (value, velocity) = _spring?.At(time) ?? (At(time), 0);
        Target = target;
        _easing = null;
        _spring = new Spring(period, damping, target, value, velocity, time);
    }

    public void EaseTo(double target, double time, double duration)
    {
        var from = At(time);
        Target = target;
        _spring = null;
        _easing = (from, time, duration);
    }
}

/// <summary>How the panel and the shelf move. The numbers are the ones chosen for the macOS app.</summary>
public static class Motion
{
    // Settles in under 400 ms, bounce included. More bounce than this takes longer to settle.
    public const double OpenPeriod = 0.32, OpenDamping = 0.7;
    public const double SwellClosePeriod = 0.3, SwellCloseDamping = 0.7;
    /// <summary>Restarted on every movement of a drag, so the shape trails it softly.</summary>
    public const double PullPeriod = 0.35, PullDamping = 0.7;
    /// <summary>Closing does not bounce. That much shape springing back looks like a hiccup.</summary>
    public const double CloseDuration = 0.3;

    /// <summary>The curve cubic-bezier(0.32, 0, 0.2, 1).</summary>
    public static double EaseClose(double time)
    {
        if (time <= 0) return 0;
        if (time >= 1) return 1;
        // Find the point of the curve above this time by halving. The curve only ever moves to the right.
        double low = 0, high = 1;
        for (var step = 0; step < 24; step++)
        {
            var middle = (low + high) / 2;
            if (Bezier(middle, 0.32, 0.2) < time) low = middle;
            else high = middle;
        }
        return Bezier(low, 0, 1);
    }

    /// <summary>How far <paramref name="value"/> is between two others, from 0 to 1.</summary>
    public static double Reveal(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);

    private static double Bezier(double t, double first, double second)
    {
        var rest = 1 - t;
        return 3 * rest * rest * t * first + 3 * rest * t * t * second + t * t * t;
    }
}
