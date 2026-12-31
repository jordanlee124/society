namespace Society.Simulation;

/// <summary>One terrain cell with explicit units.</summary>
public readonly record struct CellView(
    int ElevationCm, int TemperatureDeciC, int AnnualRainMm,
    int FertilityPpm, string BiomeKey, bool IsOpenWater);

/// <summary>A directed downstream river segment in world centimetres.</summary>
public readonly record struct RiverSegment(long X1Cm, long Y1Cm, long X2Cm, long Y2Cm);

/// <summary>The case-sensitive Phase 1 biome keys.</summary>
public static class Biomes
{
    public const string Sea = "sea";
    public const string Lake = "lake";
    public const string Grass = "grass";
    public const string Forest = "forest";
    public const string Rock = "rock";
    public const string Desert = "desert";
    public const string Wetland = "wetland";
    public const string Tundra = "tundra";

    public static bool IsKnown(string? key) =>
        key is Sea or Lake or Grass or Forest or Rock or Desert or Wetland or Tundra;

    public static bool IsOpenWater(string key) => key is Sea or Lake;
}
