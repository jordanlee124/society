using System.Collections.Immutable;
using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class FoundingReadoutTests
{
    private static readonly FoundingCandidate Winner =
        new(7, 3, 842_192, 802_740, 900_000, 800_000, 700_000, 600_000, 0, 1_000_000, 20_000);

    private static readonly FoundingCandidate RunnerUp =
        new(8, 4, 744_000, 680_000, 900_000, 800_000, 700_000, 600_000, 0, 1_000_000, 0);

    [Fact]
    public void SuccessShowsTheCampItsPresentStockAndWhyTheSiteWon()
    {
        FoundingText text = FoundingReadout.Describe(Success(Winner, RunnerUp), 3);

        Assert.Equal("The founders made camp in year 1, month 2, day 1.", text.Outcome);
        Assert.Equal(
            [
                ("Camp cell", "7, 3"), ("People", "3"), ("Households", "2"),
                ("Grain", "100.5 kg"), ("Firewood", "0.25 kg"), ("Tools", "3"),
            ],
            text.Facts);
        Assert.Equal("Why this site", text.EvidenceTitle);
        Assert.Equal(
            [
                ("Overall score", "84.2192%"), ("Distance to wood", "200 m"),
                ("Runner-up cell", "8, 4"), ("Runner-up score", "74.4%"),
            ],
            text.Evidence);
    }

    [Fact]
    public void AnOnlySiteHasNoRunnerUpAndATieIsExplained()
    {
        Assert.Equal(
            [("Overall score", "84.2192%"), ("Distance to wood", "200 m")],
            FoundingReadout.Describe(Success(Winner, null), 3).Evidence);

        Assert.Equal(
            ("Equal scores", "Drawn by lot"),
            FoundingReadout.Describe(Success(Winner, RunnerUp with { FoundingPpm = 842_192 }), 3).Evidence[^1]);
    }

    [Fact]
    public void FailureListsEveryReasonInTheOrderTestedAndNobodyLivesThere()
    {
        // Ordinal key order differs from the documented order.
        var rejected = new Dictionary<string, int>
        {
            ["ground"] = 20, ["no-water"] = 40, ["no-wood"] = 50, ["occupied"] = 0, ["water"] = 262_034,
        }.ToImmutableSortedDictionary(StringComparer.Ordinal);
        var attempt = new HistoryEvent(1, 0, "founding-failed", default)
        {
            Facts = new FoundingFacts(0, Stock(0, 0, 0), rejected, null, null), Reason = "no-viable-site",
        };

        FoundingText text = FoundingReadout.Describe(new FoundingView(attempt, [], [], []), 0);

        Assert.Equal("The founders found no viable site. No camp was made.", text.Outcome);
        Assert.Equal([("People", "0")], text.Facts);
        Assert.Equal("Cells ruled out", text.EvidenceTitle);
        Assert.Equal(
            [
                ("Sea or lake", "262034"), ("Unsuitable ground", "20"), ("Already occupied", "0"),
                ("No lasting water nearby", "40"), ("No wood within reach", "50"),
            ],
            text.Evidence);
    }

    /// <summary>The map rebuilds the section only when two views differ, without reading their lists.</summary>
    [Fact]
    public void ViewsAreEqualUntilARecordIsReplaced()
    {
        FoundingView camp = Success(Winner, RunnerUp);
        ImmutableArray<Settlement> settlements = [.. camp.Settlements];
        ImmutableArray<Household> households = [.. camp.Households];
        ImmutableArray<Person> people = [.. camp.People];
        var first = new FoundingView(camp.Event, settlements, households, people);

        Assert.True(first.Equals(new FoundingView(camp.Event, settlements, households, people)));
        Assert.False(first.Equals(new FoundingView(
            camp.Event, settlements, households.SetItem(0, households[0] with { Stock = Stock(0, 0, 0) }), people)));
    }

    /// <summary>A camp of three people founded at tick 744, with opening stock that no longer matches what it holds.</summary>
    private static FoundingView Success(FoundingCandidate winner, FoundingCandidate? runnerUp)
    {
        var none = SiteRejections.InOrder.ToImmutableSortedDictionary(reason => reason, _ => 0, StringComparer.Ordinal);
        var founded = new HistoryEvent(1, 744, "settlement-founded", new EntityRef("settlement", 1))
        {
            Cell = (7, 3),
            Facts = new FoundingFacts(2, Stock(999_000, 999_000, 999), none, runnerUp, winner),
            Reason = "best-viable-site",
        };
        return new FoundingView(
            founded, [new Settlement(1, 7, 3, 744)],
            [new Household(1, 1, Stock(250, 72_000, 1)), new Household(2, 1, Stock(0, 28_500, 2))],
            [Person(1, 1), Person(2, 1), Person(3, 2)]);
    }

    private static Person Person(ulong id, ulong household) =>
        new(id, household, "female", "alive", 262_800, 744, null, null, null, null, 1_000_000, 75_000, 35_000);

    private static ImmutableSortedDictionary<string, long> Stock(long firewood, long grain, long tools) =>
        new Dictionary<string, long> { ["firewood"] = firewood, ["grain"] = grain, ["tools"] = tools }
            .ToImmutableSortedDictionary(StringComparer.Ordinal);
}
