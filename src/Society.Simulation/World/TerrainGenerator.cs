namespace Society.Simulation;

/// <summary>
/// Builds a region from a seed with integer arithmetic only: elevation, sea, temperature and rainfall here,
/// then water, soil, biomes and deposits in <see cref="Landscape"/>.
/// Changing any constant or field number changes generated worlds and needs a rules version change.
/// </summary>
public static class TerrainGenerator
{
    // Bounds that hold for every seed, following from the terms below.
    public const int MinElevationCm = -8_000;
    public const int MaxElevationCm = MinLandCm + LowlandReliefCm + MountainReliefCm;
    public const int MinTemperatureDeciC = 60 - 10 - 117;
    public const int MaxTemperatureDeciC = 180 + 10;
    public const int MinAnnualRainMm = 225;
    public const int MaxAnnualRainMm = 1_500 + 630;

    private const int One = NoiseField.One;
    private const int MinLandCm = 100;
    private const int LowlandReliefCm = 30_000;
    private const int MountainReliefCm = 150_000;
    private const int MinCoastDepthCm = 2_000;

    /// <summary>Draw slots in the terrain domain. Never reuse a number.</summary>
    internal enum Field : ulong
    {
        Lowland = 0,
        Uplands = 1,
        Ridges = 2,
        Peaks = 3,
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
    }

    /// <summary>Generates a map at revision 0.</summary>
    public static TerrainMap Generate(ulong seed, int widthCells, int heightCells, TerrainSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        WorldScale.ValidateDimensions(widthCells, heightCells);
        int[] elevations = Elevations(seed, widthCells, heightCells, settings);
        bool[] sea = SeaFlood.Mark(widthCells, heightCells, elevations);
        ValleyCarver.Carve(widthCells, heightCells, elevations, sea);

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
                // Between 75% and 125% of the regional rain, plus 35 mm per 100 m of height.
                long rain = regionalRainMm * (3L * One + 2L * moisture.Sample(column, row)) / (4L * One)
                    + aboveSea * 35 / 10_000;
                cells[index] = new CellView(
                    elevation, (int)temperature, (int)rain, 0, sea[index] ? Biomes.Sea : Biomes.Grass, sea[index]);
            }
        }

        return Landscape.Resolve(seed, TerrainMap.Create(widthCells, heightCells, cells));
    }

    /// <summary>Ground before valleys are carved. Without a coastline it does not depend on the map size.</summary>
    internal static int[] Elevations(ulong seed, int width, int height, TerrainSettings settings)
    {
        var lowland = Noise(seed, Field.Lowland, 128, 6, width, height);
        var uplands = Noise(seed, Field.Uplands, 192, 3, width, height);
        var ridges = Noise(seed, Field.Ridges, 96, 5, width, height);
        var peaks = Noise(seed, Field.Peaks, 48, 4, width, height);
        var shore = Noise(seed, Field.Shore, 96, 6, width, height);
        ulong side = Regional(seed, Field.CoastSide, 4);

        var elevations = new int[width * height];
        for (int row = 0, index = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++, index++)
            {
                long relief = lowland.Sample(column, row);
                long land = MinLandCm + LowlandReliefCm * relief / One;

                // Mountains rise only in upland areas. Crests follow the middle contour of the ridge noise,
                // valleys lie between them, and low peak values cut passes through a crest.
                long upland = Math.Clamp((uplands.Sample(column, row) - One * 45L / 100) * 4, 0, One);
                upland = upland * upland / One * (3L * One - 2 * upland) / One;
                long crest = One - Math.Abs(2L * ridges.Sample(column, row) - One);
                long crestSquared = crest * crest / One;
                long peak = (One + (long)peaks.Sample(column, row)) / 2;
                land += MountainReliefCm * (upland * crestSquared / One) / One * peak / One;

                if (settings.HasCoastline)
                {
                    // The coast sits about a third of the way across a coastal belt. Shore noise bends it into bays
                    // and lifts islands offshore. The noise fades out at the map edge, which is always sea.
                    var (distance, extent) = side switch
                    {
                        0 => (row, height),
                        1 => (width - 1 - column, width),
                        2 => (height - 1 - row, height),
                        _ => (column, width),
                    };
                    long reach = Math.Max(1, extent * 2 / 5);
                    long offset = distance * One / reach;
                    long inland = offset - One / 3
                        + (2L * shore.Sample(column, row) - One) * Math.Min(One, offset * 4) / One;
                    long depth = MinCoastDepthCm + (-MinElevationCm - MinCoastDepthCm) * relief / One;
                    land = inland > 0
                        ? Math.Max(1, land * Math.Min(One, inland) / One)
                        : -depth * Math.Min(One, -inland * 3 + 3) / One;
                }

                elevations[index] = (int)land;
            }
        }

        return elevations;
    }

    internal static NoiseField Noise(ulong seed, Field field, int period, int octaves, int width, int height) =>
        new(seed, (ulong)field, period, octaves, width, height);

    /// <summary>One draw for the whole region, in the first slot of its field.</summary>
    private static ulong Regional(ulong seed, Field field, ulong bound) =>
        KeyedRandom.Below(bound, seed, 0, 0, RandomDomain.Terrain, (ulong)field * 16);
}
