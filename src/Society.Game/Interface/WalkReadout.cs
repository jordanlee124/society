using System.Globalization;
using Society.Simulation;

namespace Society.Game;

public enum LinkKind
{
    Person,
    Household,
    Camp,
}

/// <summary>A button in the inspector that selects something else.</summary>
public sealed record InspectorLink(LinkKind Kind, ulong Id, string Label);

/// <summary>What the inspector shows about a selection.</summary>
public sealed record InspectorText(
    string Title, string Sentence, IReadOnlyList<(string Label, string Value)> Rows, IReadOnlyList<InspectorLink> Links);

/// <summary>Text about people, camps and worn ground, all of it read from the view. Has no Godot types.</summary>
public static class WalkReadout
{
    public static InspectorText Describe(PersonView person, ulong tick)
    {
        ulong household = person.Person.HouseholdId;
        List<(string Label, string Value)> rows =
        [
            ("Tick", Amount.Number(tick)),
            ("Age", $"{Amount.Number(person.Person.AgeYearsAt(tick))} years"),
            ("Camp", Amount.Cell(person.Camp.Column, person.Camp.Row)),
        ];
        if (person.Walk is { } walk)
        {
            decimal share = decimal.Round(100m * walk.TripSeconds / walk.DailySeconds, 1);
            rows.AddRange(
            [
                ("Place of work", Amount.Cell(walk.DestinationColumn, walk.DestinationRow)),
                ("Leaves", Clock(walk.DepartTick)),
                ("Planned", Amount.Units(walk.Activity, walk.PlannedUnits)),
                ("Finished", Amount.Units(walk.Activity, walk.DoneUnits)),
                ("Carrying", Cargo(walk.Cargo)),
                ("Tool", walk.Tool ? "Taken" : Activities.UsesTool(walk.Activity) ? "None, slower work" : "Not needed"),
                ("Way out", Duration(walk.OutwardSeconds)),
                ("Work", Duration(walk.WorkSeconds)),
                ("Whole trip", Duration(walk.TripSeconds)),
                ("Share of day", $"{Amount.Number(share)}% of {Duration(walk.DailySeconds)}"),
                ("Used today", Duration(walk.UsedSeconds)),
                ("Left of trip", Duration(walk.LeftSeconds)),
            ]);
        }

        return new InspectorText(
            $"Person {Amount.Number(person.Person.Id)}",
            person.Walk is null ? "At camp, with no trip today." : $"{Amount.UpperFirst(Doing(person))}.", rows,
            [new InspectorLink(LinkKind.Household, household, $"Household {Amount.Number(household)}")]);
    }

    /// <summary>Reads every household and walker of the camp, so call it once a tick at most.</summary>
    public static InspectorText Describe(IWorldView view, CampRow camp)
    {
        IReadOnlyList<HouseholdView> households = HouseholdReadout.All(view, camp.Id);
        List<(string Label, string Value)> rows =
        [
            ("Tick", Amount.Number(view.Tick)),
            ("Cell", Amount.Cell(camp.Column, camp.Row)),
            ("Residents", Amount.Number(camp.Residents)),
            ("Households", Amount.Number(households.Count)),
            ("Food at home", Amount.Rations(households.Sum(h => h.FoodMilli))),
            ("Fuel at home", Amount.Kilograms(households.Sum(h => h.Household.Stock.Firewood))),
        ];
        if (households.MinBy(h => (h.FoodTenthDays, h.Household.Id)) is { } hungriest
            && households.MinBy(h => (h.FuelTenthDays, h.Household.Id)) is { } coldest)
        {
            rows.Add(("Least food", $"{Amount.Days(hungriest.FoodTenthDays)}, household {Amount.Number(hungriest.Household.Id)}"));
            rows.Add(("Least fuel", $"{Amount.Days(coldest.FuelTenthDays)}, household {Amount.Number(coldest.Household.Id)}"));
        }

        string[] sentences =
        [
            Work(view, camp),
            .. Short("food", h => h.FoodGap), .. Short("fuel", h => h.FuelGap),
        ];
        return new InspectorText(
            "Camp", string.Join('\n', sentences), rows,
            [.. households.Select(h => new InspectorLink(LinkKind.Household, h.Household.Id, HouseholdReadout.Line(h)))]);

        IEnumerable<string> Short(string need, Func<Household, Gap?> gap)
        {
            string[] ids = [.. households.Where(h => gap(h.Household) is not null).Select(h => Amount.Number(h.Household.Id))];
            return ids.Length == 0 ? [] : [$"Short of {need}: {(ids.Length == 1 ? "household" : "households")} {Amount.List(ids)}."];
        }
    }

    /// <summary>What a person is doing, in words that fit after a colon.</summary>
    public static string Doing(PersonView person)
    {
        if (person.Walk is not { } walk)
        {
            return "at camp";
        }

        (string aim, string work) = Words(walk.Activity);
        return person.Stage switch
        {
            WalkStages.Outbound when walk.UsedSeconds == 0 => $"leaving to {aim}",
            WalkStages.Outbound => $"walking out to {aim}",
            WalkStages.Work => work,
            WalkStages.Return => $"walking back from {work}",
            WalkStages.Done => $"back after {work}",
            _ => throw new ArgumentOutOfRangeException(nameof(person), person.Stage, "Unknown stage."),
        };
    }

    /// <summary>Who is out and on what, or why nobody went.</summary>
    private static string Work(IWorldView view, CampRow camp)
    {
        DispatchView dispatch = view.Dispatch;
        switch (dispatch.Outcome)
        {
            case WalkOutcomes.Pending:
                return $"Nobody has been sent out yet today. Work is given out at {Catalogue.Current.Walking.StartHour:00}:00.";
            case WalkOutcomes.NoAdult:
                return "Nobody was sent out today. The camp has no adult to send.";
            case WalkOutcomes.NoTask:
                return "Nobody was sent out today. No household had work that it needed and could do.";
            case WalkOutcomes.Assigned:
                break;
            default:
                throw new ArgumentException($"Unknown dispatch outcome {dispatch.Outcome}.", nameof(view));
        }

        int back = 0;
        var away = new List<string>();
        foreach (ulong id in dispatch.WalkerIds)
        {
            if (view.TryPerson(id, out PersonView? person) && person.Camp.Id == camp.Id && person.Walk is { } walk)
            {
                back += person.Stage == WalkStages.Done ? 1 : 0;
                away.AddRange(person.Stage == WalkStages.Done ? [] : [walk.Activity]);
            }
        }

        if (away.Count + back == 0)
        {
            return "Nobody from this camp was sent out today.";
        }

        string home = back == 0 ? "" : $" {Amount.People(back)} came back earlier.";
        if (away.Count == 0)
        {
            return $"Nobody is out now. {Amount.People(back)} came back from work today.";
        }

        string[] jobs =
        [
            .. away.GroupBy(activity => activity).OrderByDescending(job => job.Count()).ThenBy(job => job.Key, StringComparer.Ordinal)
                .Select(job => $"{Amount.Number(job.Count())} {Words(job.Key).Work}"),
        ];
        return $"{Amount.People(away.Count)} {(away.Count == 1 ? "is" : "are")} out: {Amount.List(jobs)}.{home}";
    }

    private static (string Aim, string Work) Words(string activity) => activity switch
    {
        Activities.Wood => ("gather firewood", "gathering firewood"),
        Activities.Forage => ("gather wild food", "gathering wild food"),
        Activities.Fish => ("fish", "fishing"),
        Activities.Haul => ("haul grain home", "hauling grain home"),
        Activities.Sow => ("sow the field", "sowing the field"),
        Activities.Tend => ("tend the crop", "tending the crop"),
        Activities.Cut => ("cut grain", "cutting grain"),
        _ => throw new ArgumentOutOfRangeException(nameof(activity), activity, "Unknown activity."),
    };

    private static string Cargo(Stock cargo) => cargo == Stock.Empty ? "Nothing"
        : string.Join(", ", cargo.Where(item => item.Value > 0)
            .Select(item => $"{Amount.Quantity(item.Key, item.Value)} {Amount.Good(item.Key).ToLowerInvariant()}"));

    /// <summary>A row for each worn way between the cell and a neighbour.</summary>
    public static IReadOnlyList<(string Label, string Value)> Wear(IWorldView view, int column, int row)
    {
        int cell = row * view.WidthCells + column;
        return [.. view.WearIn(BoundsCm.OfCells(column, row, column + 1, row + 1))
            .Where(wear => wear.LowCell == cell || wear.HighCell == cell)
            .Select(wear =>
            {
                int other = wear.LowCell == cell ? wear.HighCell : wear.LowCell;
                string passes = $"{Amount.Number(wear.Passes)} {(wear.Passes == 1 ? "pass" : "passes")}";
                return ($"Worn to {Amount.Cell(other % view.WidthCells, other / view.WidthCells)}", wear.IsPath ? $"{passes}, path" : passes);
            })];
    }

    /// <summary>Exact to the second.</summary>
    public static string Duration(long seconds)
    {
        string[] parts =
        [
            .. seconds >= 3_600 ? [$"{Amount.Number(seconds / 3_600)} h"] : Array.Empty<string>(),
            .. seconds / 60 % 60 > 0 ? [$"{Amount.Number(seconds / 60 % 60)} min"] : Array.Empty<string>(),
            .. seconds % 60 > 0 || seconds == 0 ? [$"{Amount.Number(seconds % 60)} s"] : Array.Empty<string>(),
        ];
        return string.Join(' ', parts);
    }

    private static string Clock(ulong tick) =>
        string.Create(CultureInfo.InvariantCulture, $"{SimulationCalendar.DateAt(tick).Hour:00}:00");
}
