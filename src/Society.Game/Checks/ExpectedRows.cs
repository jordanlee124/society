using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// The rows that the inspector should show, worked out from the view without the readout classes, so that the window
/// checks do not compare the text with itself. Each row is "label: value".
/// </summary>
public static class ExpectedRows
{
    public static string Person(IWorldView view, PersonView person)
    {
        List<string> rows =
        [
            $"Tick: {view.Tick}", $"Age: {person.Person.AgeHoursAt(view.Tick) / 8_760} years",
            $"Camp: {person.Camp.Column}, {person.Camp.Row}",
        ];
        if (person.Walk is { } walk)
        {
            bool isArea = walk.Activity is Activities.Sow or Activities.Tend or Activities.Cut;
            bool usesTool = isArea || walk.Activity == Activities.Wood;
            string carried = string.Join(", ", walk.Cargo.Where(c => c.Value > 0).Select(c => $"{Kg(c.Value)} {Good(c.Key).ToLowerInvariant()}"));
            long trip = 2 * walk.OutwardSeconds + walk.WorkSeconds;
            rows.AddRange(
            [
                $"Place of work: {walk.DestinationColumn}, {walk.DestinationRow}",
                $"Leaves: {walk.DepartTick % 24:00}:00",
                $"Planned: {(isArea ? $"{walk.PlannedUnits} m²" : Kg(walk.PlannedUnits))}",
                $"Finished: {(isArea ? $"{walk.DoneUnits} m²" : Kg(walk.DoneUnits))}",
                $"Carrying: {(carried.Length == 0 ? "Nothing" : carried)}",
                $"Tool: {(walk.Tool ? "Taken" : usesTool ? "None, slower work" : "Not needed")}",
                $"Way out: {Time(walk.OutwardSeconds)}", $"Work: {Time(walk.WorkSeconds)}", $"Whole trip: {Time(trip)}",
                $"Share of day: {Text(decimal.Round(100m * trip / walk.DailySeconds, 1))}% of {Time(walk.DailySeconds)}",
                $"Used today: {Time(walk.TravelledSeconds + walk.WorkedSeconds)}",
                $"Left of trip: {Time(trip - walk.TravelledSeconds - walk.WorkedSeconds)}",
            ]);
        }

        return string.Join('\n', rows);
    }

    public static string Household(IWorldView view, HouseholdView household)
    {
        Stock home = household.Household.Stock;
        List<string> rows =
        [
            $"Tick: {view.Tick}", $"People: {household.Members.Length}",
            $"Food lasts: {Days(10 * household.FoodMilli / household.Need.FoodMilli)}",
            $"Fuel lasts: {Days(10 * home.Firewood / household.Need.FuelGrams)}",
            $"Food need: {Rations(household.Need.FoodMilli)} a day", $"Fuel need: {Kg(household.Need.FuelGrams)} a day",
            $"Grain: {Kg(home.Grain)}", $"Kept for seed: {Kg(household.ProtectedSeedGrams)}", $"Fish: {Kg(home.Fish)}",
            $"Wild food: {Kg(home.ForagedFood)}", $"Firewood: {Kg(home.Firewood)}", $"Tools: {home.Tools}",
        ];
        string[] carried = [.. Goods.All.Where(good => household.Carried[good] > 0)
            .Select(good => $"{Good(good)} carried: {Kg(household.Carried[good])}")];
        rows.AddRange(carried.Length == 0 ? ["Carried: Nothing"] : carried);
        rows.AddRange(household.Field is { } field
            ? [$"Field: {field.Column}, {field.Row}", .. Field(field)] : ["Field: None claimed yet"]);
        return string.Join('\n', rows);
    }

    public static string Camp(IWorldView view, CampRow camp, IReadOnlyList<HouseholdView> households)
    {
        HouseholdView food = households.OrderBy(h => h.FoodTenthDays).ThenBy(h => h.Household.Id).First();
        HouseholdView fuel = households.OrderBy(h => h.FuelTenthDays).ThenBy(h => h.Household.Id).First();
        return string.Join('\n',
            $"Tick: {view.Tick}", $"Cell: {camp.Column}, {camp.Row}", $"Residents: {camp.Residents}",
            $"Households: {households.Count}", $"Food at home: {Rations(households.Sum(h => h.FoodMilli))}",
            $"Fuel at home: {Kg(households.Sum(h => h.Household.Stock.Firewood))}",
            $"Least food: {Days(food.FoodTenthDays)}, household {food.Household.Id}",
            $"Least fuel: {Days(fuel.FuelTenthDays)}, household {fuel.Household.Id}");
    }

    /// <summary>The rows about the season, the wild stock and the field. The cell has others besides.</summary>
    public static IReadOnlyList<string> Land(IWorldView view, CellView cell, SiteStockView site)
    {
        WeatherView weather = view.Weather;
        List<string> rows =
        [
            $"This season: {Text((cell.TemperatureDeciC + weather.TemperatureOffsetDeciC) / 10m)} °C",
            $"Season rain: {(long)cell.AnnualRainMm * weather.NormalRainPercent * weather.RainPercent / 10_000} mm",
        ];
        foreach ((string label, long now, long full) in new[]
        {
            ("Fish", site.Now.FishGrams, site.Full.FishGrams), ("Wild food", site.Now.ForageGrams, site.Full.ForageGrams),
            ("Timber", site.Now.TimberGrams, site.Full.TimberGrams),
        })
        {
            rows.AddRange(full == 0 ? [] : [$"{label}: {Text(now / 1_000m)} of {Kg(full)}"]);
        }

        rows.AddRange(site.Field is { } field ? [$"Field of: Household {field.Field.HouseholdId}", .. Field(field)] : []);
        return rows;
    }

    /// <summary>What the household's sentence must contain for an open shortage.</summary>
    public static string Shortage(string need, Gap gap)
    {
        SimulationDate first = SimulationCalendar.DateAt((gap.FirstDay - 1) * 24);
        return $"Short of {need} since year {first.Year}, month {first.Month}, day {first.Day}. {gap.ShortDays} short "
            + $"{(gap.ShortDays == 1 ? "day" : "days")}, {(need == "food" ? Rations(gap.Missing) : Kg(gap.Missing))} missing so far.";
    }

    private static IEnumerable<string> Field(FieldView view)
    {
        Field field = view.Field;
        bool isFixed = field.SpringRainPercent is not null;
        string state = field.SownM2 == 0 ? "Fallow"
            : isFixed ? field.RipeGrams == 0 ? "Failed" : field.CutM2 == 0 ? "Ripe" : field.CutM2 == field.SownM2 ? "Cut" : "Partly cut"
            : field.TendedM2 == 0 ? "Sown" : field.TendedM2 == field.SownM2 ? "Tended" : "Partly tended";
        return
        [
            $"Crop: {state}", $"Sown: {field.SownM2} of {view.TargetM2} m²", $"Tended: {field.TendedM2} of {view.TargetM2} m²",
            $"Cut: {field.CutM2} of {view.TargetM2} m²", $"Ripened: {(isFixed ? Kg(field.RipeGrams) : "Nothing yet")}",
            $"Grain at field: {Kg(field.StoredGrams)}",
        ];
    }

    private static string Good(string good) => good == "foraged-food" ? "Wild food" : char.ToUpperInvariant(good[0]) + good[1..];

    private static string Kg(long grams) => $"{Text(grams / 1_000m)} kg";

    private static string Rations(long milli) => $"{Text(milli / 1_000m)} {(milli == 1_000 ? "ration" : "rations")}";

    private static string Days(long tenths) => $"{Text(tenths / 10m)} {(tenths == 10 ? "day" : "days")}";

    private static string Time(long seconds) => seconds == 0 ? "0 s" : string.Join(' ',
        new[] { (seconds / 3_600, "h"), (seconds % 3_600 / 60, "min"), (seconds % 60, "s") }
            .Where(part => part.Item1 > 0).Select(part => $"{part.Item1} {part.Item2}"));

    private static string Text(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
