using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Plays the walk that stopped the clock again in six real seconds. Leaves out the time before the first movement and
/// after the last. Bends, stops on the way and relative timings stay as recorded. Has no Godot types.
/// </summary>
public sealed class WalkReplay
{
    public const double DurationSeconds = 6;

    private readonly (int From, int To) _part;
    private double _elapsed;

    /// <exception cref="ArgumentException">Nobody moves in the recorded hour.</exception>
    public WalkReplay(WatchStop stop)
    {
        Stop = stop;
        _part = WalkTrack.MovingPart(stop.Walk.Waypoints)
            ?? throw new ArgumentException("The recorded hour has no movement.", nameof(stop));
    }

    public WatchStop Stop { get; }

    /// <summary>The second of the recorded hour that is shown.</summary>
    public double Second => _part.From + (_part.To - _part.From) * (_elapsed / DurationSeconds);

    public WalkSample Position => WalkTrack.At(Stop.Walk.Waypoints, Second);

    public bool IsOver => _elapsed >= DurationSeconds;

    public void Advance(double realSeconds) => _elapsed = Math.Min(_elapsed + Math.Max(realSeconds, 0), DurationSeconds);
}
