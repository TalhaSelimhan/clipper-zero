namespace ClipperZero.Core;

/// <summary>A damped spring that can be read at any moment and sent to a new target mid-swing. Times are in seconds.</summary>
/// <param name="Period">Roughly how long one swing takes.</param>
/// <param name="Damping">0 never stops, 1 does not swing at all. Has to be below 1.</param>
public readonly record struct Spring(double Period, double Damping, double Target = 0, double From = 0, double Velocity = 0, double StartedAt = 0)
{
    public (double Value, double Velocity) At(double time)
    {
        var elapsed = Math.Max(time - StartedAt, 0);
        var frequency = 2 * Math.PI / Period;
        var decay = Damping * frequency;
        var swing = frequency * Math.Sqrt(1 - Damping * Damping);
        var a = From - Target;
        var b = (Velocity + decay * a) / swing;
        var fade = Math.Exp(-decay * elapsed);
        var (sine, cosine) = Math.SinCos(swing * elapsed);
        return (Target + fade * (a * cosine + b * sine), fade * ((b * swing - a * decay) * cosine - (a * swing + b * decay) * sine));
    }

    public Spring To(double target, double time)
    {
        var (value, velocity) = At(time);
        return this with { Target = target, From = value, Velocity = velocity, StartedAt = time };
    }
}
