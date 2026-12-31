namespace Society.Simulation;

/// <summary>Water moving through one map in an average year. See docs/systems/world.md, "River flow".</summary>
public sealed class Hydrology
{
    /// <summary>One litre per second for a year.</summary>
    internal const int CubicMetresPerYearPerLps = 31_536;

    private const int Ppm = 1_000_000;
    private const int CubicMetresPerMm = 10;
    private const long MaxSeepage = CubicMetresPerYearPerLps;

    private readonly long[] _meanFlows;
    private readonly long[] _dryFlows;
    private readonly long[] _losses;
    private readonly bool[] _driedLakes;

    private Hydrology(long[] meanFlows, long[] dryFlows, long[] losses, bool[] driedLakes)
    {
        _meanFlows = meanFlows;
        _dryFlows = dryFlows;
        _losses = losses;
        _driedLakes = driedLakes;
    }

    /// <summary>Flow leaving each cell, averaged over the year, in cubic metres per year. For sea, what it receives.</summary>
    public ReadOnlySpan<long> MeanFlows => _meanFlows;

    /// <summary>Flow leaving each cell in the dry season, as a yearly rate in cubic metres.</summary>
    public ReadOnlySpan<long> DryFlows => _dryFlows;

    /// <summary>Water each cell takes from the mean flow, by lake evaporation or seepage from a channel.</summary>
    public ReadOnlySpan<long> Losses => _losses;

    /// <summary>
    /// Cells of lakes that would evaporate more in an average year than rain and rivers bring. Such a lake never
    /// fills to its outlet, so it holds no lasting fresh water.
    /// </summary>
    public ReadOnlySpan<bool> DriedLakes => _driedLakes;

    /// <summary>Uses elevation, temperature, rain, sea and the drainage of the map. Ignores its other fields.</summary>
    public static Hydrology Of(TerrainMap terrain, Drainage drainage)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(drainage);
        int count = terrain.Cells.Length;
        if (drainage.Parents.Length != count)
        {
            throw new ArgumentException("The drainage must belong to the map.", nameof(drainage));
        }

        // Each entry gathers inflow until its own turn, then holds the outflow.
        var mean = new long[count];
        var dry = new long[count];
        var losses = new long[count];
        // What a whole lake evaporates beyond its rain is taken where the lake drains, after all its water has met.
        int[] outlets = LakeOutlets(terrain, drainage);
        var lakeDemand = new long[count];
        // What reaches each outlet beyond that demand. Negative when the lake runs short.
        var surplus = new long[count];
        for (int i = count - 1; i >= 0; i--)
        {
            int index = drainage.Order[i];
            CellView cell = terrain.Cells[index];
            if (cell.BiomeKey != Biomes.Sea)
            {
                bool lake = outlets[index] != Drainage.NoParent;
                long wetness = Wetness(cell.AnnualRainMm, cell.TemperatureDeciC);
                long net = CubicMetresPerMm * (long)(lake
                    ? cell.AnnualRainMm - PotentialEvaporationMm(cell.TemperatureDeciC)
                    : RunoffMm(cell.AnnualRainMm, cell.TemperatureDeciC));
                long yield = Math.Max(0, net);
                long demand = lake ? yield - net
                    : drainage.Catchments[index] >= Drainage.RiverCells
                        ? MaxSeepage * (Ppm - Landscape.Between(wetness, 350, 700)) / Ppm
                        : 0;
                if (lake)
                {
                    lakeDemand[outlets[index]] += demand;
                    demand = outlets[index] == index ? lakeDemand[index] : 0;
                }

                long available = mean[index] + yield;
                losses[index] = Math.Min(available, demand);
                surplus[index] = available - demand;
                mean[index] = available - losses[index];
                dry[index] = Math.Max(0, dry[index] + yield * Landscape.Between(wetness, 400, 1_500) / (2 * Ppm) - demand);
            }

            int parent = drainage.Parents[index];
            if (parent != Drainage.NoParent)
            {
                mean[parent] += mean[index];
                dry[parent] += dry[index];
            }
        }

        return new Hydrology(mean, dry, losses, DryLakes(terrain.WidthCells, drainage, outlets, surplus));
    }

    /// <summary>For each lake cell the last cell of its lake that its water passes through, otherwise no parent.</summary>
    private static int[] LakeOutlets(TerrainMap terrain, Drainage drainage)
    {
        var outlets = new int[terrain.Cells.Length];
        foreach (int index in drainage.Order)
        {
            int parent = drainage.Parents[index];
            outlets[index] = terrain.Cells[index].ElevationCm >= drainage.SurfacesCm[index] ? Drainage.NoParent
                : parent == Drainage.NoParent || outlets[parent] == Drainage.NoParent
                    || drainage.SurfacesCm[parent] != drainage.SurfacesCm[index] ? index
                : outlets[parent];
        }

        return outlets;
    }

    /// <summary>Judges each connected lake as one, because it can drain through several outlets.</summary>
    private static bool[] DryLakes(int width, Drainage drainage, int[] outlets, long[] surplus)
    {
        var dried = new bool[outlets.Length];
        var seen = new bool[outlets.Length];
        for (int start = 0; start < outlets.Length; start++)
        {
            if (seen[start] || outlets[start] == Drainage.NoParent)
            {
                continue;
            }

            var lake = new List<int> { start };
            seen[start] = true;
            long balance = 0;
            for (int i = 0; i < lake.Count; i++)
            {
                int index = lake[i];
                balance += outlets[index] == index ? surplus[index] : 0;
                foreach (var (x, y) in Drainage.Neighbours)
                {
                    int column = index % width + x;
                    int neighbour = index + y * width + x;
                    if (column >= 0 && column < width && neighbour >= 0 && neighbour < outlets.Length
                        && !seen[neighbour] && outlets[neighbour] != Drainage.NoParent
                        && drainage.SurfacesCm[neighbour] == drainage.SurfacesCm[index])
                    {
                        seen[neighbour] = true;
                        lake.Add(neighbour);
                    }
                }
            }

            foreach (int index in lake)
            {
                dried[index] = balance < 0;
            }
        }

        return dried;
    }

    /// <summary>Yearly evaporation that heat could drive from open water, in millimetres.</summary>
    public static int PotentialEvaporationMm(int temperatureDeciC)
    {
        long t = Math.Max(0, temperatureDeciC);
        return (int)(300 + 25 * t / 10 + t * t * t / 20_000);
    }

    /// <summary>Rain that land neither evaporates nor transpires, in millimetres per year.</summary>
    public static int RunoffMm(int annualRainMm, int temperatureDeciC)
    {
        long wetness = Wetness(annualRainMm, temperatureDeciC);
        long evaporated = 1_000L * annualRainMm / IntegerMath.SquareRoot(900_000 + wetness * wetness);
        return (int)(annualRainMm - Math.Min(annualRainMm, evaporated));
    }

    /// <summary>Rain for every thousand millimetres that could evaporate.</summary>
    private static long Wetness(int annualRainMm, int temperatureDeciC) =>
        1_000L * annualRainMm / PotentialEvaporationMm(temperatureDeciC);
}
