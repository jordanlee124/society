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
            ("This season", $"{Number(view.Weather.TemperatureDeciC(cell) / 10m)} °C"),
            ("Season rain", $"{Number(view.Weather.RainMm(cell))} mm"),
            ("Fertility", $"{Number(cell.FertilityPpm / 10_000m)}%"),
        ];
        if (river is { } channel)
        {
            rows.Add(("River", RiverStyle.Name(channel.Regime)));
            rows.Add(("Flow", $"{Number(channel.MeanFlowLps / 1_000m)} m³/s"));
            rows.Add(("Dry-season flow", $"{Number(channel.DryFlowLps / 1_000m)} m³/s"));
            rows.Add(("Width", $"{Number(channel.WidthCm / 100m)} m"));
        }

        if (view.TrySite(column, row, out SiteStockView? site))
        {
            rows.AddRange(Stock(site));
        }

        return rows;
    }

    /// <summary>Why the cell has no fish, wild food or timber, or none left. Empty outside the map.</summary>
    public static string Explain(IWorldView view, int column, int row)
    {
        if (!view.TryCell(column, row, out CellView cell) || !view.TrySite(column, row, out SiteStockView? site))
        {
            return "";
        }

        if (cell.IsOpenWater)
        {
            return "Nobody can work on open water. Fish are caught from the shore beside it.";
        }

        string biome = Name(cell.BiomeKey).ToLowerInvariant();
        string[] reasons =
        [
            .. site.Full.FishGrams == 0 ? ["No fish. No lake, sea or strong lasting river can be fished from here."]
                : site.Now.FishGrams == 0 ? ["Fished out until the next season."] : Array.Empty<string>(),
            .. site.Full.ForageGrams > 0 ? site.Now.ForageGrams == 0 ? ["No wild food left until the next season."] : Array.Empty<string>()
                : site.Field is not null ? ["No wild food, because the land is claimed as a field."]
                : [$"No wild food grows on {biome}."],
            .. site.Full.TimberGrams == 0 ? ["No timber, because this is not forest."]
                : site.Now.TimberGrams == 0 ? ["The wood is felled and turns to grass next season."] : Array.Empty<string>(),
        ];
        return string.Join(' ', reasons);
    }

    /// <summary>The season and how its rain compares with a normal one.</summary>
    public static string Season(WeatherView weather) => $"{weather.Season}, rain {Number(weather.RainPercent)}% of normal";

    /// <summary>What the cell can hold, without what it cannot, and its field.</summary>
    private static IEnumerable<(string Label, string Value)> Stock(SiteStockView site)
    {
        foreach ((string label, long now, long full) in new[]
        {
            ("Fish", site.Now.FishGrams, site.Full.FishGrams), ("Wild food", site.Now.ForageGrams, site.Full.ForageGrams),
            ("Timber", site.Now.TimberGrams, site.Full.TimberGrams),
        })
        {
            if (full > 0)
            {
                yield return (label, $"{Number(now / 1_000m)} of {Number(full / 1_000m)} kg");
            }
        }

        if (site.Field is { } field)
        {
            yield return ("Field of", $"Household {Number(field.Field.HouseholdId)}");
            foreach ((string, string) row in FieldReadout.Progress(field))
            {
                yield return row;
            }
        }
    }

    public static string Name(string biomeKey) => char.ToUpperInvariant(biomeKey[0]) + biomeKey[1..].Replace('-', ' ');

    private static string Number(decimal value) => Amount.Number(value);
}
