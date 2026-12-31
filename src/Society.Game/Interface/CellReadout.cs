using System.Globalization;
using Society.Simulation;

namespace Society.Game;

/// <summary>Text for the clock and the cell inspector. Shows every stored digit. Has no Godot types.</summary>
public static class CellReadout
{
    public static string Clock(ulong tick)
    {
        SimulationDate date = SimulationCalendar.DateAt(tick);
        return string.Create(CultureInfo.InvariantCulture,
            $"Year {date.Year}, month {date.Month}, day {date.Day}, {date.Hour:00}:00 (tick {tick})");
    }

    /// <summary>The label and value of each field, or null if the view has no such cell.</summary>
    /// <remarks>Searches every river. A caller that repeats this each frame should look the river up itself.</remarks>
    public static IReadOnlyList<(string Label, string Value)>? Describe(IWorldView view, int column, int row)
    {
        foreach (RiverSegment river in view.Rivers)
        {
            if (river.X1Cm / WorldScale.CmPerCell == column && river.Y1Cm / WorldScale.CmPerCell == row)
            {
                return Describe(view, column, row, river);
            }
        }

        return Describe(view, column, row, null);
    }

    /// <summary>The same, given the river that starts in the cell, if any.</summary>
    public static IReadOnlyList<(string Label, string Value)>? Describe(
        IWorldView view, int column, int row, RiverSegment? river)
    {
        if (!view.TryCell(column, row, out CellView cell))
        {
            return null;
        }

        List<(string Label, string Value)> rows =
        [
            ("Cell", $"{Number(column)}, {Number(row)}"),
            ("Tick", view.Tick.ToString(CultureInfo.InvariantCulture)),
            ("Biome", Name(cell.BiomeKey)),
            ("Open water", cell.IsOpenWater ? "Yes" : "No"),
            ("Elevation", $"{Number(cell.ElevationCm / 100m)} m"),
            ("Temperature", $"{Number(cell.TemperatureDeciC / 10m)} °C"),
            ("Rain", $"{Number(cell.AnnualRainMm)} mm/year"),
            ("Fertility", $"{Number(cell.FertilityPpm / 10_000m)}%"),
        ];
        if (river is { } channel)
        {
            rows.Add(("River", RiverStyle.Name(channel.Regime)));
            rows.Add(("Flow", $"{Number(channel.MeanFlowLps / 1_000m)} m³/s"));
            rows.Add(("Dry-season flow", $"{Number(channel.DryFlowLps / 1_000m)} m³/s"));
            rows.Add(("Width", $"{Number(channel.WidthCm / 100m)} m"));
        }

        return rows;
    }

    public static string Name(string biomeKey) => char.ToUpperInvariant(biomeKey[0]) + biomeKey[1..].Replace('-', ' ');

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
