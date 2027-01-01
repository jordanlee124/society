using System.Globalization;
using Society.Simulation;

namespace Society.Game;

/// <summary>What the inspector shows about a person or a camp.</summary>
/// <param name="Walkers">A button label for each of the day's walkers.</param>
public sealed record InspectorText(
    string Title, string Sentence, IReadOnlyList<(string Label, string Value)> Rows,
    IReadOnlyList<(ulong Id, string Label)> Walkers);

/// <summary>Text about people, camps and worn ground, all of it read from the view. Has no Godot types.</summary>
public static class WalkReadout
{
    public static InspectorText Describe(PersonView person, ulong tick)
    {
        List<(string Label, string Value)> rows =
        [
            ("Tick", Number(tick)),
            ("Household", Number(person.Person.HouseholdId)),
            ("Age", $"{Number(person.Person.AgeYearsAt(tick))} years"),
            ("Camp", Cell(person.Camp.Column, person.Camp.Row)),
        ];
        if (person.Walk is { } walk)
        {
            decimal share = decimal.Round(100m * walk.TripSeconds / walk.DailySeconds, 1);
            rows.AddRange(
            [
                ("Destination", Cell(walk.DestinationColumn, walk.DestinationRow)),
                ("Leaves", Clock(walk.DepartTick)),
                ("Way out", Duration(walk.OutwardSeconds)),
                ("Whole trip", Duration(walk.TripSeconds)),
                ("Share of day", $"{Number(share)}% of {Duration(walk.DailySeconds)}"),
                ("Used today", Duration(walk.UsedSeconds)),
                ("Left of trip", Duration(walk.LeftSeconds)),
            ]);
        }

        string sentence = person.Activity switch
        {
            WalkStages.Waiting => $"Waiting at camp to leave at {Clock(person.Walk!.DepartTick)}.",
            WalkStages.AtCamp => "At camp, with no trip today.",
            _ => $"{Name(person)}.",
        };
        return new InspectorText($"Person {Number(person.Person.Id)}", sentence, rows, []);
    }

    public static InspectorText Describe(IWorldView view, CampRow camp)
    {
        WalkingRules rules = Catalogue.Current.Walking;
        DispatchView dispatch = view.Dispatch;
        var walkers = new List<(ulong Id, string Label)>();
        WalkView? trip = null;
        foreach (ulong id in dispatch.WalkerIds)
        {
            if (view.TryPerson(id, out PersonView? walker) && walker.Camp.Id == camp.Id)
            {
                trip ??= walker.Walk;
                walkers.Add((id, $"Person {Number(id)}: {LowerFirst(Name(walker))}"));
            }
        }

        string sentence = dispatch.Outcome switch
        {
            WalkOutcomes.Pending => $"Nobody has been sent out yet today. Walkers are chosen at {rules.StartHour:00}:00.",
            WalkOutcomes.Assigned when trip is not null =>
                $"{(walkers.Count == 1 ? "1 person was" : $"{Number(walkers.Count)} people were")} sent today to survey the wood "
                + $"at {Cell(trip.DestinationColumn, trip.DestinationRow)}.",
            WalkOutcomes.Assigned => "Nobody from this camp was sent today.",
            WalkOutcomes.NoAdult => "Nobody was sent today. The camp has no adult to send.",
            WalkOutcomes.NoReachableWood => "Nobody was sent today. No wood can be reached, surveyed and left again in a working day.",
            _ => throw new ArgumentException($"Unknown dispatch outcome {dispatch.Outcome}.", nameof(view)),
        };
        return new InspectorText(
            "Camp", sentence,
            [("Tick", Number(view.Tick)), ("Cell", Cell(camp.Column, camp.Row)), ("Residents", Number(camp.Residents))], walkers);
    }

    /// <summary>A row for each worn way between the cell and a neighbour.</summary>
    public static IReadOnlyList<(string Label, string Value)> Wear(IWorldView view, int column, int row)
    {
        int cell = row * view.WidthCells + column;
        return [.. view.WearIn(BoundsCm.OfCells(column, row, column + 1, row + 1))
            .Where(wear => wear.LowCell == cell || wear.HighCell == cell)
            .Select(wear =>
            {
                int other = wear.LowCell == cell ? wear.HighCell : wear.LowCell;
                string passes = $"{Number(wear.Passes)} {(wear.Passes == 1 ? "pass" : "passes")}";
                return ($"Worn to {Cell(other % view.WidthCells, other / view.WidthCells)}", wear.IsPath ? $"{passes}, path" : passes);
            })];
    }

    /// <summary>Exact to the second.</summary>
    public static string Duration(long seconds)
    {
        string[] parts =
        [
            .. seconds >= 3_600 ? [$"{Number(seconds / 3_600)} h"] : Array.Empty<string>(),
            .. seconds / 60 % 60 > 0 ? [$"{Number(seconds / 60 % 60)} min"] : Array.Empty<string>(),
            .. seconds % 60 > 0 || seconds == 0 ? [$"{Number(seconds % 60)} s"] : Array.Empty<string>(),
        ];
        return string.Join(' ', parts);
    }

    private static string Name(PersonView person) => person.Activity switch
    {
        WalkStages.Waiting => "Waiting to leave",
        WalkStages.Outbound when person.Walk!.UsedSeconds == 0 => "Leaving for the wood",
        WalkStages.Outbound => "Walking to the wood",
        WalkStages.Survey => "Surveying the wood",
        WalkStages.Return => "Walking back to camp",
        WalkStages.Done => "Back at camp after the survey",
        WalkStages.AtCamp => "At camp",
        _ => throw new ArgumentOutOfRangeException(nameof(person), person.Activity, "Unknown activity."),
    };

    private static string LowerFirst(string text) => char.ToLowerInvariant(text[0]) + text[1..];

    private static string Clock(ulong tick) =>
        string.Create(CultureInfo.InvariantCulture, $"{SimulationCalendar.DateAt(tick).Hour:00}:00");

    private static string Cell(int column, int row) => $"{Number(column)}, {Number(row)}";

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
