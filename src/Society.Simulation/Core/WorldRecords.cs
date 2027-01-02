using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>
/// Everything that a food, fuel or work decision can depend on, at one moment. Immutable, so a view can keep one. The
/// rules below take this instead of the world, which lets the systems, the views and the loader share them.
/// </summary>
public sealed record WorldRecords(
    ulong Seed, Catalogue Catalogue, TerrainMap Terrain, ImmutableArray<Settlement> Settlements,
    ImmutableArray<Household> Households, ImmutableArray<Person> People, WorldEnvironment Environment, Transport Transport)
{
    /// <summary>Row-major cell of a camp.</summary>
    public int CellOf(Settlement camp) => camp.Row * Terrain.WidthCells + camp.Column;
}
