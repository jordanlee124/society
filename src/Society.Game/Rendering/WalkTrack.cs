using Society.Simulation;

namespace Society.Game;

/// <summary>Where someone is at one moment of a recorded hour. Fractions of a centimetre are for drawing only.</summary>
public readonly record struct WalkSample(double XCm, double YCm, bool IsMoving);

/// <summary>Reads positions from a recorded hour. Never guesses beyond its ends. Has no Godot types.</summary>
public static class WalkTrack
{
    public const double SecondsPerTick = 3_600;

    public static WalkSample At(IReadOnlyList<TimedWaypoint> waypoints, double second)
    {
        if (waypoints.Count == 0)
        {
            throw new ArgumentException("A walk has waypoints.", nameof(waypoints));
        }

        if (second < waypoints[0].Second)
        {
            return Still(waypoints[0]);
        }

        for (int i = 1; i < waypoints.Count; i++)
        {
            TimedWaypoint from = waypoints[i - 1];
            TimedWaypoint to = waypoints[i];
            if (second < to.Second)
            {
                double part = (second - from.Second) / (to.Second - from.Second);
                return Moves(from, to)
                    ? new WalkSample(from.XCm + (to.XCm - from.XCm) * part, from.YCm + (to.YCm - from.YCm) * part, true)
                    : Still(from);
            }
        }

        return Still(waypoints[^1]);
    }

    /// <summary>When the first movement starts and the last one ends, or null if nobody moved.</summary>
    public static (int From, int To)? MovingPart(IReadOnlyList<TimedWaypoint> waypoints)
    {
        int? start = null;
        int end = 0;
        for (int i = 1; i < waypoints.Count; i++)
        {
            if (Moves(waypoints[i - 1], waypoints[i]))
            {
                start ??= waypoints[i - 1].Second;
                end = waypoints[i].Second;
            }
        }

        return start is { } from ? (from, end) : null;
    }

    private static bool Moves(TimedWaypoint from, TimedWaypoint to) => (from.XCm, from.YCm) != (to.XCm, to.YCm);

    private static WalkSample Still(TimedWaypoint at) => new(at.XCm, at.YCm, false);
}
