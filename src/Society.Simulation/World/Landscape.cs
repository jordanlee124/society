namespace Society.Simulation;

/// <summary>Low land that a lake or sizeable river floods, by whether that water lasts all year.</summary>
internal enum Floodplain
{
    None,
    Seasonal,
    Reliable,
}

/// <summary>
/// Adds water, soil, biomes and deposits to bare terrain, with integer arithmetic only.
/// Changing any constant changes generated worlds and needs a rules version change.
/// </summary>
internal static class Landscape
{
    private const int One = NoiseField.One;
    private const int Ppm = 1_000_000;

    private const int TundraBelowDeciC = 15;
    private const long RockSlopePpm = 250_000;
    private const long WetlandSlopePpm = 15_000;
    private const int WetlandMinRainMm = 500;

    private const long IronSlopePpm = 100_000;
    private const ulong IronRarity = 1_500;
    private const long StoneSlopePpm = 150_000;
    private const ulong StoneRarity = 1_000;
    private const long GramsPerTonne = 1_000_000;

    /// <param name="bare">Elevation, temperature, rain and sea. Its other fields are ignored.</param>
    public static TerrainMap Resolve(ulong seed, TerrainMap bare)
    {
        int width = bare.WidthCells;
        int height = bare.HeightCells;
        int[] elevations = [.. bare.Cells.Select(c => c.ElevationCm)];
        Drainage drainage = Drainage.Of(bare);
        Hydrology hydrology = Hydrology.Of(bare, drainage);
        List<RiverSegment> rivers = drainage.Rivers(elevations, hydrology);
        bool[] lakes = [.. elevations.Select((e, i) => e < drainage.SurfacesCm[i] && !hydrology.DriedLakes[i])];
        Floodplain[] floodplains = drainage.Floodplains(elevations, drainage.BySource(rivers), lakes);
        var soil = TerrainGenerator.Noise(seed, TerrainGenerator.Field.Soil, 64, 4, width, height);
        var woods = TerrainGenerator.Noise(seed, TerrainGenerator.Field.Woodland, 64, 3, width, height);
        var groves = TerrainGenerator.Noise(seed, TerrainGenerator.Field.Groves, 10, 3, width, height);

        var cells = new CellView[bare.Cells.Length];
        var deposits = new List<Deposit>();
        for (int row = 0, index = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++, index++)
            {
                CellView cell = bare.Cells[index];
                if (cell.BiomeKey == Biomes.Sea)
                {
                    cells[index] = cell with { FertilityPpm = 0 };
                    continue;
                }

                if (hydrology.DriedLakes[index])
                {
                    cells[index] = cell with { FertilityPpm = 0, BiomeKey = Biomes.SaltPan, IsOpenWater = false };
                    continue;
                }

                if (lakes[index])
                {
                    cells[index] = cell with { FertilityPpm = 0, BiomeKey = Biomes.Lake, IsOpenWater = true };
                    continue;
                }

                long slope = bare.SlopePpm(column, row);
                cells[index] = cell with
                {
                    FertilityPpm = Fertility(cell, slope, soil.Sample(column, row), floodplains[index]),
                    BiomeKey = Biome(cell, slope, (woods.Sample(column, row) + groves.Sample(column, row)) / 2, floodplains[index]),
                    IsOpenWater = false,
                };
                if (TryDeposit(seed, column, row, slope, out Deposit deposit))
                {
                    deposits.Add(deposit);
                }
            }
        }

        return TerrainMap.Create(width, height, cells, rivers, deposits);
    }

    /// <summary>
    /// Product of rain, warmth, slope and soil limits. A reliable floodplain needs no rain and recovers a third of
    /// what is missing. A seasonal one recovers a sixth. Cold slows both.
    /// </summary>
    internal static int Fertility(CellView cell, long slopePpm, int soilNoise, Floodplain floodplain)
    {
        // Rain is ideal from 600 to 1,300 mm. Drier land lacks water and wetter soil is leached.
        long rain = floodplain == Floodplain.Reliable ? Ppm : Math.Min(
            Between(cell.AnnualRainMm, 150, 600),
            Ppm - Between(cell.AnnualRainMm, 1_300, 2_300) * 4 / 10);
        long warmth = Between(cell.TemperatureDeciC, 0, 120);
        long flatness = Ppm - Between(slopePpm, 30_000, RockSlopePpm);
        long ground = 600_000 + 400_000L * soilNoise / One;
        long fertility = rain * warmth / Ppm * flatness / Ppm * ground / Ppm;
        long share = floodplain switch { Floodplain.Reliable => 3, Floodplain.Seasonal => 6, _ => 0 };
        return (int)(share == 0 ? fertility : fertility + (Ppm - fertility) / share * warmth / Ppm);
    }

    /// <summary>The first matching rule wins.</summary>
    internal static string Biome(CellView cell, long slopePpm, int woodlandNoise, Floodplain floodplain)
    {
        if (slopePpm >= RockSlopePpm)
        {
            return Biomes.Rock;
        }

        if (cell.TemperatureDeciC < TundraBelowDeciC)
        {
            return Biomes.Tundra;
        }

        // Warmer land needs more rain before anything but scrub grows, unless a river or lake waters it.
        if (cell.AnnualRainMm < 250 + cell.TemperatureDeciC)
        {
            return floodplain == Floodplain.Reliable ? Biomes.Grass : Biomes.Desert;
        }

        if (floodplain == Floodplain.Reliable && slopePpm <= WetlandSlopePpm && cell.AnnualRainMm >= WetlandMinRainMm)
        {
            return Biomes.Wetland;
        }

        // Trees need rain, thin out towards the cold tree line and hold the slopes better than open plains. The
        // noise gathers them into woods with ragged edges and clearings.
        long cover = One * 33L / 100
            + One * 22L / 100 * Between(cell.AnnualRainMm, 450, 1_400) / Ppm
            + One * 14L / 100 * Between(slopePpm, 20_000, 150_000) / Ppm
            - One * 25L / 100 * (Ppm - Between(cell.TemperatureDeciC, TundraBelowDeciC, 50)) / Ppm;
        return woodlandNoise < cover ? Biomes.Forest : Biomes.Grass;
    }

    /// <summary>
    /// Mineral seams surface on slopes that people can still walk. Keyed by coordinates, so a larger map keeps
    /// the deposits of a smaller one.
    /// </summary>
    private static bool TryDeposit(ulong seed, int column, int row, long slopePpm, out Deposit deposit)
    {
        deposit = default;
        if (slopePpm < Math.Min(IronSlopePpm, StoneSlopePpm) || slopePpm > SiteMap.MaxWalkableSlopePpm)
        {
            return false;
        }

        ulong subject = ((ulong)row << 32) | (uint)column;
        if (slopePpm >= IronSlopePpm && Draw(TerrainGenerator.Field.Iron, 0, IronRarity) == 0)
        {
            // 20,000 to 200,000 tonnes.
            deposit = new Deposit(column, row, DepositResources.IronOre, Tonnes(TerrainGenerator.Field.Iron, 20_000));
            return true;
        }

        if (slopePpm >= StoneSlopePpm && Draw(TerrainGenerator.Field.Stone, 0, StoneRarity) == 0)
        {
            // 100,000 to 1,000,000 tonnes.
            deposit = new Deposit(column, row, DepositResources.Stone, Tonnes(TerrainGenerator.Field.Stone, 100_000));
            return true;
        }

        return false;

        ulong Draw(TerrainGenerator.Field field, ulong slot, ulong bound) =>
            KeyedRandom.Below(bound, seed, 0, subject, RandomDomain.Terrain, (ulong)field * 16 + slot);

        long Tonnes(TerrainGenerator.Field field, ulong minimum) =>
            (long)(minimum + Draw(field, 1, 9 * minimum + 1)) * GramsPerTonne;
    }

    /// <summary>How far a value has come from low to high, from zero to one million.</summary>
    internal static long Between(long value, long low, long high) =>
        (Math.Clamp(value, low, high) - low) * Ppm / (high - low);
}
