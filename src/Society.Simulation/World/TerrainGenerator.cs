namespace Society.Simulation;

/// <summary>
/// Builds a region from a seed with integer arithmetic only: ground from <see cref="LandShaper"/>,
/// sea, temperature and rainfall here, then water, soil, biomes and deposits in <see cref="Landscape"/>.
/// Changing any constant or field number changes generated worlds and needs a rules version change.
/// </summary>
public static class TerrainGenerator
{
    // Bounds that hold for every seed, following from the terms below.
    public const int MinElevationCm = -8_000;
    public const int MaxElevationCm = 180_100;
    public const int MinTemperatureDeciC = 60 - 10 - 117;
    public const int MaxTemperatureDeciC = 180 + 10;
    public const int MinAnnualRainMm = 225;
    public const int MaxAnnualRainMm = 1_500 + 1_440;

    private const int One = NoiseField.One;

    /// <summary>Draw slots in the terrain domain. Never reuse a number. 3 was mountain peaks in rules version 1.</summary>
    internal enum Field : ulong
    {
        Lowland = 0,
        Uplands = 1,
        Ridges = 2,
        Shore = 4,
        Warmth = 5,
        Moisture = 6,
        CoastSide = 7,
        RegionalTemperature = 8,
        RegionalRain = 9,
        Soil = 10,
        Woodland = 11,
        Iron = 12,
        Stone = 13,
        Rough0 = 14,
        Rough1 = 15,
        Rough2 = 16,
        Rough3 = 17,
        Lakes = 18,
        LakeShore = 19,
        Groves = 20,
        Rough4 = 21,
        BendX0 = 22,
        BendY0 = 23,
        BendX1 = 24,
        BendY1 = 25,
        BendX2 = 26,
        BendY2 = 27,
    }

    /// <summary>Generates a map at revision 0.</summary>
    public static TerrainMap Generate(ulong seed, int widthCells, int heightCells, TerrainSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        WorldScale.ValidateDimensions(widthCells, heightCells);
        int[] elevations = LandShaper.Shape(seed, widthCells, heightCells, settings);
        bool[] sea = SeaFlood.Mark(widthCells, heightCells, elevations);

        var warmth = Noise(seed, Field.Warmth, 128, 2, widthCells, heightCells);
        var moisture = Noise(seed, Field.Moisture, 128, 3, widthCells, heightCells);
        int regionalDeciC = 60 + (int)Regional(seed, Field.RegionalTemperature, 121);
        int regionalRainMm = 300 + (int)Regional(seed, Field.RegionalRain, 901);

        var cells = new CellView[elevations.Length];
        for (int row = 0, index = 0; row < heightCells; row++)
        {
            for (int column = 0; column < widthCells; column++, index++)
            {
                int elevation = elevations[index];
                long aboveSea = Math.Max(elevation, 0);
                // Cools by 6.5 °C per kilometre of height, with up to 1 °C of local variation.
                long temperature = regionalDeciC
                    + warmth.Sample(column, row) * 21L / One - 10
                    - aboveSea * 65 / 100_000;
                // Between 75% and 125% of the regional rain, plus 80 mm per 100 m of height, which feeds rivers from the hills.
                long rain = regionalRainMm * (3L * One + 2L * moisture.Sample(column, row)) / (4L * One)
                    + aboveSea * 80 / 10_000;
                cells[index] = new CellView(
                    elevation, (int)temperature, (int)rain, 0, sea[index] ? Biomes.Sea : Biomes.Grass, sea[index]);
            }
        }

        return Landscape.Resolve(seed, TerrainMap.Create(widthCells, heightCells, cells));
    }

    internal static NoiseField Noise(ulong seed, Field field, int period, int octaves, int width, int height) =>
        new(seed, (ulong)field, period, octaves, width, height);

    /// <summary>One draw for the whole region, in the first slot of its field.</summary>
    internal static ulong Regional(ulong seed, Field field, ulong bound) =>
        KeyedRandom.Below(bound, seed, 0, 0, RandomDomain.Terrain, (ulong)field * 16);
}
