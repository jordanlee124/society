namespace Society.Game;

/// <summary>Measures achieved simulated hours per real second over recent ticks. Has no Godot types.</summary>
public sealed class SpeedMeter
{
    private const double WindowSeconds = 5;

    // Each entry is a frame that committed ticks. The first is the baseline.
    private readonly Queue<(double Time, ulong Tick)> _commits = new();
    private (double Time, ulong Tick) _last;
    private ulong _tick;
    private double _time;

    /// <summary>Forgets earlier ticks. Call while paused and when the world changes.</summary>
    public void Reset(ulong tick)
    {
        _commits.Clear();
        _tick = tick;
    }

    public void Sample(double elapsedSeconds, ulong tick)
    {
        _time += elapsedSeconds;
        if (tick != _tick)
        {
            _tick = tick;
            _last = (_time, tick);
            _commits.Enqueue(_last);
        }

        while (_commits.Count > 2 && _time - _commits.Peek().Time > WindowSeconds)
        {
            _commits.Dequeue();
        }
    }

    /// <summary>Null until two commits have been seen. Falls when an expected tick is overdue.</summary>
    public double? HoursPerSecond
    {
        get
        {
            if (_commits.Count < 2)
            {
                return null;
            }

            (double start, ulong startTick) = _commits.Peek();
            return (_last.Tick - startTick) / Math.Max(_last.Time - start, _time - start - 1);
        }
    }
}
