using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>
/// Every cell that can be reached from a camp and left again in a working day, at the prices of one morning. Shared by all
/// households, and kept while the map and its dawn paths stay the same. Never saved.
/// </summary>
public sealed class CampSearch
{
    private CampSearch()
    {
    }

    /// <summary>The search for a camp cell at the dawn paths of this wear, from the cache if it is there.</summary>
    public static CampSearch Of(TerrainMap terrain, int campCell, ImmutableArray<Wear> wear, WalkingRules rules) =>
        throw new NotImplementedException("P2.2");

    /// <summary>The same without reading or filling the cache, for checking that the cache never changes a result.</summary>
    public static CampSearch Build(TerrainMap terrain, int campCell, ImmutableArray<Wear> wear, WalkingRules rules) =>
        throw new NotImplementedException("P2.2");

    /// <summary>Reachable cells by one-way time, then index. The camp itself is left out.</summary>
    public ImmutableArray<int> Cells => throw new NotImplementedException("P2.2");

    /// <summary>One-way seconds to a cell, or null if it cannot be reached in time.</summary>
    public int? SecondsTo(int cell) => throw new NotImplementedException("P2.2");

    /// <summary>The fastest way to a reachable cell, with the tie rules of docs/walking.md.</summary>
    public WalkRoute RouteTo(int cell) => throw new NotImplementedException("P2.2");
}
