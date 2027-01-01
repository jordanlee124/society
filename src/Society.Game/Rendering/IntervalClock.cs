using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Follows how far the host is into its next hour, from the same frame times, to show the last completed hour at that
/// fraction. Has no Godot types.
/// </summary>
public sealed class IntervalClock
{
    private double _elapsed;
    private ulong _tick;
    private bool _hasInterval;

    /// <summary>
    /// The part of the last completed hour to show, from 0 to 1, or null for committed positions. That is the case
    /// while paused, after loading, and after resuming until an hour completes, so that nobody jumps back.
    /// </summary>
    public double? Fraction => _hasInterval ? Math.Clamp(_elapsed, 0, 1) : null;

    public void Reset(ulong tick) => (_elapsed, _tick, _hasInterval) = (0, tick, false);

    /// <summary>Call once per frame, after the host advanced by the same time.</summary>
    public void Sample(double elapsedSeconds, ulong tick, bool isPaused)
    {
        if (isPaused || tick < _tick)
        {
            Reset(tick);
            return;
        }

        _elapsed += elapsedSeconds;
        ulong ticks = tick - _tick;
        if (ticks > 0)
        {
            _elapsed -= ticks;
            if (ticks < WorldHost.MaxTicksPerFrame)
            {
                // The host has used up every whole hour, so what is left came with this frame. This drops any time
                // that the host was not given, such as the time a save took.
                _elapsed = Math.Min(_elapsed, elapsedSeconds);
            }

            _tick = tick;
            _hasInterval = true;
        }
    }
}
