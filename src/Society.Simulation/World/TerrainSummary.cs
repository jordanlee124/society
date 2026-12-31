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
        long seaCells = 0;
        for (int row = 0; row < terrain.HeightCells; row++)
        {
            for (int column = 0; column < terrain.WidthCells; column++)
            {
                terrain.TryCell(column, row, out CellView cell);
                elevation.Add(cell.ElevationCm);
                rain.Add(cell.AnnualRainMm);
                slope.Add(terrain.SlopePpm(column, row));
                temperature.Add(cell.TemperatureDeciC);
                seaCells += cell.BiomeKey == Biomes.Sea ? 1 : 0;
            }
        }

        var writer = new CanonicalWriter().BeginObject();
        rain.Write(writer.Key("annualRainMm"));
        elevation.Write(writer.Key("elevationCm"));
        writer.Key("seaCells").Number(seaCells);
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
