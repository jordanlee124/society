using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>One trip to send somebody on.</summary>
/// <param name="Cell">Row-major cell of the work.</param>
/// <param name="MaxUnits">Most grams or square metres to do. The planner can still find that less is possible.</param>
public sealed record WorkOrder(ulong PersonId, string Activity, int Cell, long MaxUnits = long.MaxValue);

/// <summary>
/// Chooses the day's trips in place of the households, in the order in which they reserve sites, tools and seed. The
/// planner still applies every rule, and somebody whose order cannot be carried out stays at camp.
/// </summary>
/// <param name="tick">The 07:00 tick.</param>
/// <param name="records">The world after the elapsed hour.</param>
public delegate ImmutableArray<WorkOrder> MorningOrders(ulong tick, WorldRecords records);

/// <summary>Changes for tests and trials. The game and the runner always use <see cref="Standard"/>.</summary>
/// <param name="Orders">Replaces the households' choices. Null for their own.</param>
/// <param name="Sowing">False for a trial without farming: no claims, no planting and no protected seed.</param>
public sealed record SubsistenceOptions(MorningOrders? Orders = null, bool Sowing = true)
{
    public static SubsistenceOptions Standard { get; } = new();
}

/// <summary>The systems behind food, fuel, fields and seasons. See docs/subsistence.md.</summary>
public static class SubsistenceSystems
{
    public static IReadOnlyList<ISimulationSystem> Create(SubsistenceOptions? options = null)
    {
        options ??= SubsistenceOptions.Standard;
        var work = new WorkSystem(options);
        return [work, new SeasonSystem(), new NeedsSystem(options, work)];
    }
}
