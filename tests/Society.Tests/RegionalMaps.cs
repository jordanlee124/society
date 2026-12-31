using System.Collections.Concurrent;
using Society.Simulation;

namespace Society.Tests;

/// <summary>Full-size generated maps, built once per test run. Terrain maps are immutable, so tests can share them.</summary>
internal static class RegionalMaps
{
    private static readonly ConcurrentDictionary<(ulong Seed, bool Coast), Lazy<TerrainMap>> Maps = new();

    public static TerrainMap Of(ulong seed, bool coast = true) => Maps.GetOrAdd((seed, coast), key =>
        new Lazy<TerrainMap>(() => TerrainGenerator.Generate(key.Seed, 512, 512, new TerrainSettings(key.Coast)))).Value;
}
