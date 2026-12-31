namespace Society.Simulation;

/// <summary>One terrain cell with explicit units.</summary>
public readonly record struct CellView(
    int ElevationCm, int TemperatureDeciC, int AnnualRainMm,
    int FertilityPpm, string BiomeKey, bool IsOpenWater);

/// <summary>How a channel behaves through the year.</summary>
public enum RiverRegime
{
    /// <summary>A channel cut by rare floods. It holds no dependable water in any season.</summary>
    DryBed,

    /// <summary>Flows in the wet season and fails in the dry one.</summary>
    Seasonal,

    /// <summary>Flows all year.</summary>
    Permanent,
}

/// <summary>A directed downstream river segment in world centimetres, with the flow leaving its first cell.</summary>
/// <param name="MeanFlowLps">Flow averaged over the year, in litres per second.</param>
/// <param name="DryFlowLps">Flow in the dry season, in litres per second. Never above the mean.</param>
public readonly record struct RiverSegment(
    long X1Cm, long Y1Cm, long X2Cm, long Y2Cm, int MeanFlowLps, int DryFlowLps)
{
    public const int PermanentDryFlowLps = 5;
    public const int SeasonalMeanFlowLps = 1;

    public RiverRegime Regime =>
        DryFlowLps >= PermanentDryFlowLps ? RiverRegime.Permanent
        : MeanFlowLps >= SeasonalMeanFlowLps ? RiverRegime.Seasonal
        : RiverRegime.DryBed;

    /// <summary>Channel width, 16 cm times the square root of the mean flow. 10 m³/s makes a 16 m river.</summary>
    public int WidthCm => 16 * (int)IntegerMath.SquareRoot(MeanFlowLps);
}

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

    /// <summary>Bed of a lake that would lose more water than it gets. Barren, and never a water source.</summary>
    public const string SaltPan = "salt-pan";

    public static IReadOnlyList<string> All { get; } =
        [Sea, Lake, Grass, Forest, Rock, Desert, Wetland, Tundra, SaltPan];

    public static bool IsKnown(string? key) => key is not null && All.Contains(key);

    public static bool IsOpenWater(string key) => key is Sea or Lake;
}
