using System.Globalization;
using Society.Simulation;

namespace Society.Game;

/// <summary>What the settlement section shows: the outcome, the present facts and the evidence for the choice.</summary>
public sealed record FoundingText(
    string Outcome, IReadOnlyList<(string Label, string Value)> Facts,
    string EvidenceTitle, IReadOnlyList<(string Label, string Value)> Evidence);

/// <summary>Text for the settlement section, all of it read from the view. Has no Godot types.</summary>
public static class FoundingReadout
{
    /// <param name="residents">Living residents of every camp, as the view counts them.</param>
    public static FoundingText Describe(FoundingView founding, int residents)
    {
        FoundingFacts found = founding.Event.Facts as FoundingFacts
            ?? throw new ArgumentException("A founding event carries its evidence.", nameof(founding));
        string people = Number(residents);
        if (found.Winner is not { } site)
        {
            return new FoundingText(
                "The founders found no viable site. No camp was made.", [("People", people)],
                "Cells ruled out",
                [.. SiteRejections.InOrder.Select(reason => (Name(reason), Number(found.Rejected[reason])))]);
        }

        // P2.1 makes one settlement, the first in ID order.
        Settlement camp = founding.Settlements[0];
        SimulationDate date = SimulationCalendar.DateAt(camp.FoundedTick);
        List<(string Label, string Value)> evidence =
        [
            ("Overall score", Percent(site.FoundingPpm)),
            ("Distance to wood", $"{Number(site.WoodDistanceCm / 100m)} m"),
        ];
        if (found.RunnerUp is { } second)
        {
            evidence.Add(("Runner-up cell", Cell(second.Column, second.Row)));
            evidence.Add(("Runner-up score", Percent(second.FoundingPpm)));
            if (second.FoundingPpm == site.FoundingPpm)
            {
                evidence.Add(("Equal scores", "Drawn by lot"));
            }
        }

        return new FoundingText(
            string.Create(CultureInfo.InvariantCulture,
                $"The founders made camp in year {date.Year}, month {date.Month}, day {date.Day}."),
            [
                ("Camp cell", Cell(camp.Column, camp.Row)),
                ("People", people),
                ("Households", Number(founding.Households.Count)),
                ("Grain", $"{Number(Stock(Goods.Grain) / 1_000m)} kg"),
                ("Firewood", $"{Number(Stock(Goods.Firewood) / 1_000m)} kg"),
                ("Tools", Number(Stock(Goods.Tools))),
            ],
            "Why this site", evidence);

        long Stock(string good) => founding.Households.Sum(household => household.Stock[good]);
    }

    /// <summary>A rejection reason in plain words.</summary>
    private static string Name(string reason) => reason switch
    {
        SiteRejections.Water => "Sea or lake",
        SiteRejections.Ground => "Unsuitable ground",
        SiteRejections.Occupied => "Already occupied",
        SiteRejections.NoWater => "No lasting water nearby",
        SiteRejections.NoWood => "No wood within reach",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown rejection reason."),
    };

    private static string Cell(int column, int row) => $"{Number(column)}, {Number(row)}";

    private static string Percent(int ppm) => $"{Number(ppm / 10_000m)}%";

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
