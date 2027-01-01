using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Result of the day's dispatch, from 07:00 until midnight.</summary>
public static class WalkOutcomes
{
    /// <summary>Nobody has been sent yet today, or the world has no camp.</summary>
    public const string Pending = "pending";
    public const string Assigned = "assigned";
    public const string NoAdult = "no-adult";
    public const string NoReachableWood = "no-reachable-wood";

    public static IReadOnlyList<string> All { get; } = [Assigned, NoAdult, NoReachableWood, Pending];
}

/// <summary>Where a walker is in the day's trip, in order.</summary>
public static class WalkStages
{
    /// <summary>At camp before the departure tick, off duty.</summary>
    public const string Waiting = "waiting";
    public const string Outbound = "outbound";
    public const string Survey = "survey";
    public const string Return = "return";
    public const string Done = "done";

    /// <summary>A resident without a trip today. Only views use it. It is never a saved stage.</summary>
    public const string AtCamp = "at-camp";

    /// <summary>Every saved stage.</summary>
    public static IReadOnlyList<string> All { get; } = [Waiting, Outbound, Survey, Return, Done];
}

/// <summary>One person's trip today. Edge i joins cells i and i+1, and a return walks the edges in reverse.</summary>
/// <param name="Cells">Row-major cell indices from the camp to the destination, both included.</param>
/// <param name="EdgeSeconds">Duration of each edge, fords included, fixed when the trip was planned.</param>
/// <param name="DepartTick">Start of the first interval in which this person walks.</param>
/// <param name="EdgeIndex">The edge being walked, or null unless the stage is outbound or return.</param>
/// <param name="EdgeElapsedSeconds">Time spent on that edge, always below its duration.</param>
/// <param name="UsedSeconds">Travel and survey time spent today.</param>
public sealed record Walker(
    ulong PersonId, string Stage, ImmutableArray<int> Cells, ImmutableArray<int> EdgeSeconds, ulong DepartTick,
    int? EdgeIndex, int EdgeElapsedSeconds, int SurveyRemainingSeconds, int UsedSeconds);

/// <summary>Recent traffic between two neighbouring cells, in either direction.</summary>
/// <param name="Active">Whether the wear has become a path, which shortens later plans.</param>
public sealed record Wear(int LowCell, int HighCell, int Passes, bool Active);

/// <summary>All saved walking state. Positions are kept with the people only.</summary>
/// <param name="DispatchTick">The 07:00 tick of today's dispatch, or null before it.</param>
/// <param name="Walkers">By person ID.</param>
/// <param name="Wear">By low cell, then high cell. An edge nobody uses has no entry.</param>
public sealed record Transport(
    ulong? DispatchTick, string Outcome, ImmutableArray<Walker> Walkers, ImmutableArray<Wear> Wear)
{
    public static Transport Empty { get; } = new(null, WalkOutcomes.Pending, [], []);

    /// <summary>A person's trip today, or null.</summary>
    public Walker? WalkerOf(ulong personId)
    {
        int low = 0;
        int high = Walkers.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (Walkers[middle].PersonId == personId)
            {
                return Walkers[middle];
            }

            (low, high) = Walkers[middle].PersonId < personId ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }
}
