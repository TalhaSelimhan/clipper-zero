namespace ClipperZero.Core;

/// <summary>How far the tab is bent out of shape by a drag moving sideways.</summary>
/// <param name="Sway">How far the bottom edge hangs to one side. The top edge never moves.</param>
/// <param name="Ripple">How far one half of the bottom edge dips while the other half rises.</param>
public readonly record struct ShelfWobble(double Sway, double Ripple);

/// <summary>
/// Makes the tab wobble like jelly: it lags behind a drag moving sideways, and swings a few times when the drag stops
/// or turns. The two springs swing at different speeds, so the edge waves instead of moving in one piece.
/// </summary>
public sealed class ShelfJelly
{
    private const double SwayAmount = 14, RippleAmount = 7;
    private static readonly Spring SwayAtRest = new(0.28, 0.2), RippleAtRest = new(0.21, 0.17);

    private Spring _sway = SwayAtRest, _ripple = RippleAtRest;

    /// <summary>Both values say how hard the drag pulls, from -1 (left) to 1 (right).</summary>
    public void Follow(double sway, double ripple, double time)
    {
        // The edge trails the drag, so it leans the other way.
        _sway = Retarget(_sway, -sway * SwayAmount, time);
        _ripple = Retarget(_ripple, -ripple * RippleAmount, time);
        if (IsStill(time)) Rest();
    }

    public void Rest() => (_sway, _ripple) = (SwayAtRest, RippleAtRest);

    public ShelfWobble At(double time) => new(_sway.At(time).Value, _ripple.At(time).Value);

    public bool IsStill(double time) => IsStill(_sway, time) && IsStill(_ripple, time);

    private static Spring Retarget(Spring spring, double target, double time) =>
        // Skips tiny changes, but it has to come to rest at exactly 0.
        Math.Abs(target - spring.Target) > 0.2 || (target == 0 && spring.Target != 0) ? spring.To(target, time) : spring;

    private static bool IsStill(Spring spring, double time)
    {
        var (value, velocity) = spring.At(time);
        return spring.Target == 0 && Math.Abs(value) < 0.1 && Math.Abs(velocity) < 2;
    }
}

/// <summary>Works out how hard a drag pulls on the jelly from where it is over time.</summary>
public sealed class DragSpeed
{
    /// <summary>The sideways speed, per second, at which the pull is half as strong as it can get.</summary>
    private const double HalfwaySpeed = 400;

    private (double X, double Time)? _last;
    private double _speed;
    /// <summary>Trails the speed slightly, so the ripple comes after the sway.</summary>
    private double _delayedSpeed;

    public (double Sway, double Ripple) Update(double x, double time)
    {
        if (_last is { } last && time > last.Time)
        {
            var elapsed = time - last.Time;
            // Averaged over a few readings, since the pointer moves in uneven steps.
            _speed += ((x - last.X) / elapsed - _speed) * Math.Min(elapsed / 0.03, 1);
            _delayedSpeed += (_speed - _delayedSpeed) * Math.Min(elapsed / 0.05, 1);
        }
        _last = (x, time);
        return (Pull(_speed), Pull(_delayedSpeed));
    }

    private static double Pull(double speed) => Math.Abs(speed) < 20 ? 0 : speed / (Math.Abs(speed) + HalfwaySpeed);
}
