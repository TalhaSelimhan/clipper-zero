using System.Diagnostics;
using System.Windows.Media;

namespace ClipperZero.App.Views;

/// <summary>Calls a method before every frame until that has nothing left to animate.</summary>
/// <param name="draw">Gets the time in seconds. Returns false to stop.</param>
internal sealed class FrameLoop(Func<double, bool> draw)
{
    private bool _isRunning;

    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;
        CompositionTarget.Rendering += OnFrame;
    }

    public void Stop()
    {
        if (!_isRunning) return;
        _isRunning = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!draw(Now)) Stop();
    }
}
