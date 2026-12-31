namespace Society.Simulation;

/// <summary>Canonical ranges and counts for one map, for headless checks.</summary>
public static class TerrainSummary
{
    /// <summary>Canonical JSON. Each range is [minimum, maximum] over every cell, including the sea bed.</summary>
    public static byte[] Encode(TerrainMap terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        var elevation = new Range();
        var rain = new Range();
        var slope = new Range();
        var temperature = new Range();
        var biomes = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var fertility = new Range();
        for (int row = 0; row < terrain.HeightCells; row++)
        {
            for (int column = 0; column < terrain.WidthCells; column++)
            {
                terrain.TryCell(column, row, out CellView cell);
                elevation.Add(cell.ElevationCm);
                rain.Add(cell.AnnualRainMm);
                slope.Add(terrain.SlopePpm(column, row));
                temperature.Add(cell.TemperatureDeciC);
                biomes[cell.BiomeKey] = biomes.GetValueOrDefault(cell.BiomeKey) + 1;
                fertility.Add(cell.FertilityPpm);
            }
        }

        var writer = new CanonicalWriter().BeginObject();
        rain.Write(writer.Key("annualRainMm"));
        writer.Key("biomeCells").BeginObject();
        foreach (var (key, count) in biomes)
        {
            writer.Key(key).Number(count);
        }

        writer.EndObject().Key("deposits").BeginObject();
        foreach (var resource in terrain.Deposits.GroupBy(d => d.ResourceKey).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            writer.Key(resource.Key).Number(resource.Count());
        }

        writer.EndObject();
        elevation.Write(writer.Key("elevationCm"));
        fertility.Write(writer.Key("fertilityPpm"));
        writer.Key("riverSegments").BeginObject()
            .Key("dryBed").Number(terrain.Rivers.Count(r => r.Regime == RiverRegime.DryBed))
            .Key("permanent").Number(terrain.Rivers.Count(r => r.Regime == RiverRegime.Permanent))
            .Key("seasonal").Number(terrain.Rivers.Count(r => r.Regime == RiverRegime.Seasonal))
            .EndObject();
        slope.Write(writer.Key("slopePpm"));
        temperature.Write(writer.Key("temperatureDeciC"));
        return writer.EndObject().ToArray();
    }

    private sealed class Range
    {
        private long _minimum = long.MaxValue;
        private long _maximum = long.MinValue;

        public void Add(long value)
        {
            _minimum = Math.Min(_minimum, value);
            _maximum = Math.Max(_maximum, value);
        }

        public void Write(CanonicalWriter writer) =>
            writer.BeginArray().Number(_minimum).Number(_maximum).EndArray();
    }
}
