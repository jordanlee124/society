using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Result of the day's orders, from 07:00 until midnight.</summary>
public static class WalkOutcomes
{
    /// <summary>Nobody has been sent yet today, or the world has no camp.</summary>
    public const string Pending = "pending";
    public const string Assigned = "assigned";
    public const string NoAdult = "no-adult";

    /// <summary>There are adults at camp, but no household needs or can do anything.</summary>
    public const string NoTask = "no-task";

    public static IReadOnlyList<string> All { get; } = [Assigned, NoAdult, NoTask, Pending];
}

/// <summary>Where a walker is in the day's trip, in order.</summary>
public static class WalkStages
{
    public const string Outbound = "outbound";
    public const string Work = "work";
    public const string Return = "return";
    public const string Done = "done";

    /// <summary>A resident without a trip today. Only views use it. It is never a saved stage.</summary>
    public const string AtCamp = "at-camp";

    /// <summary>Every saved stage.</summary>
    public static IReadOnlyList<string> All { get; } = [Outbound, Work, Return, Done];
}

/// <summary>What a trip is for. Wood, forage, fish and haul are measured in grams, the rest in square metres.</summary>
public static class Activities
{
    public const string Cut = "cut";
    public const string Fish = "fish";
    public const string Forage = "forage";
    public const string Haul = "haul";
    public const string Sow = "sow";
    public const string Tend = "tend";
    public const string Wood = "wood";

    /// <summary>In ordinal order, which also breaks ties between tasks.</summary>
    public static IReadOnlyList<string> All { get; } = [Cut, Fish, Forage, Haul, Sow, Tend, Wood];

    /// <summary>Whether a tool speeds it up. The others never take one.</summary>
    public static bool UsesTool(string activity) => activity is Wood or Sow or Tend or Cut;

    /// <summary>Whether it is done on the household's own field.</summary>
    public static bool IsFieldWork(string activity) => activity is Sow or Tend or Cut or Haul;
}

/// <summary>One person's trip today. Edge i joins cells i and i+1, and a return walks the edges in reverse.</summary>
/// <param name="Activity">One of <see cref="Activities"/>.</param>
/// <param name="Cells">Row-major cell indices from the camp to the place of work, both included.</param>
/// <param name="EdgeSeconds">Duration of each edge, fords included, fixed when the trip was planned.</param>
/// <param name="DepartTick">Start of the first interval in which this person walks.</param>
/// <param name="EdgeIndex">The edge being walked, or null unless the stage is outbound or return.</param>
/// <param name="EdgeElapsedSeconds">Time spent on that edge, always below its duration.</param>
/// <param name="PlannedUnits">Grams or square metres this trip sets out to do.</param>
/// <param name="PlannedWorkSeconds">The least time in which that much can be done.</param>
/// <param name="WorkRemainingSeconds">All of it while outbound, none on the way back.</param>
/// <param name="Tool">Whether one of the household's tools is taken for the day.</param>
/// <param name="Cargo">What the person carries. Unused seed on a sowing trip.</param>
/// <param name="UsedSeconds">Travel and work time spent today.</param>
public sealed record Walker(
    ulong PersonId, string Activity, string Stage, ImmutableArray<int> Cells, ImmutableArray<int> EdgeSeconds, ulong DepartTick,
    int? EdgeIndex, int EdgeElapsedSeconds, long PlannedUnits, int PlannedWorkSeconds, int WorkRemainingSeconds, bool Tool,
    Stock Cargo, int UsedSeconds)
{
    /// <summary>The cell where the work is done.</summary>
    public int Site => Cells[^1];

    public int WorkedSeconds => PlannedWorkSeconds - WorkRemainingSeconds;
}

/// <summary>Recent traffic between two neighbouring cells, in either direction.</summary>
/// <param name="Active">Whether the wear has become a path.</param>
/// <param name="DawnPasses">Passes left when the day began.</param>
/// <param name="DawnActive">Whether it was a path when the day began, which sets the price of today's trips.</param>
public sealed record Wear(int LowCell, int HighCell, int Passes, bool Active, int DawnPasses, bool DawnActive);

/// <summary>All saved walking state. Positions are kept with the people only.</summary>
/// <param name="DispatchTick">The 07:00 tick of today's orders, or null before it.</param>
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
