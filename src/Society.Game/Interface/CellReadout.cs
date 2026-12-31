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
    public static IReadOnlyList<(string Label, string Value)>? Describe(IWorldView view, int column, int row)
    {
        if (!view.TryCell(column, row, out CellView cell))
        {
            return null;
        }

        return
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
    }

    public static string Name(string biomeKey) => char.ToUpperInvariant(biomeKey[0]) + biomeKey[1..];

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
