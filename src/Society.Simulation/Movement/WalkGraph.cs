using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Society.Simulation;

/// <summary>A walk from the first cell to the last, with the duration of each edge. Empty edges mean no move.</summary>
public sealed record WalkRoute(ImmutableArray<int> Cells, ImmutableArray<int> EdgeSeconds)
{
    public long Seconds => EdgeSeconds.Sum(s => (long)s);
}

/// <summary>Where people can walk on one terrain map and how long it takes. See docs/walking.md, "Routes and fords".</summary>
public sealed class WalkGraph
{
    private static readonly ConditionalWeakTable<TerrainMap, WalkGraph> Cache = [];

    private WalkGraph(TerrainMap terrain)
    {
    }

    /// <summary>The graph of a map, built once while the map is in use.</summary>
    public static WalkGraph Of(TerrainMap terrain) => Cache.GetValue(terrain, static map => new WalkGraph(map));

    /// <summary>A new graph that shares nothing, for checking that the cache never changes a route.</summary>
    public static WalkGraph Build(TerrainMap terrain) => new(terrain);

    /// <summary>
    /// Seconds to walk between two neighbouring cells, fords included, or null if they are not neighbours on the map
    /// or the way is closed. The same in both directions.
    /// </summary>
    /// <param name="onPath">Whether the edge has an established path.</param>
    public int? EdgeSeconds(int from, int to, bool onPath, WalkingRules rules) => throw new NotImplementedException();

    /// <summary>
    /// The fastest way to the first qualifying cell other than the start, or null if none can be reached in time.
    /// </summary>
    /// <param name="qualifies">Whether a cell can be the destination.</param>
    /// <param name="isPath">Whether the edge between a lower and a higher cell index has an established path.</param>
    /// <param name="maxSeconds">Longest time one way.</param>
    public WalkRoute? FastestRoute(
        int start, Func<int, bool> qualifies, Func<int, int, bool> isPath, WalkingRules rules, long maxSeconds = long.MaxValue) =>
        throw new NotImplementedException();
}
