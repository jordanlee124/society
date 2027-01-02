using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Shortage episodes and the tiers of the accounts, from "Shortage history" and "Saved records" in docs/subsistence.md.</summary>
public class ShortageTests
{
    [Fact]
    public void ThreeShortDaysInThirtyMakeAnEpisode()
    {
        WorldSimulation simulation = ShortDays.Start(ShortDays.On(day => day is 1 or 15 or 30));
        WorldState world = simulation.World;
        simulation.Run(719);
        Assert.Single(world.Events);
        Assert.Null(world.Households[0].FuelGap);
        simulation.Step();
        HistoryEvent start = Assert.Single(world.Events, e => e.Kind == SubsistenceEvents.ShortageStarted);
        Assert.Equal((2UL, 720UL, "fuel", new ShortageFacts(1, 3, 100, 0, 300)), (start.Id, start.Tick, start.Reason, start.Facts));
        Assert.Equal(new Gap(1, 2, 3, 300), world.Households[0].FuelGap);

        // Day 59 is the 29th full day in a row.
        simulation.Run(59 * 24 - world.Tick);
        Assert.Equal(2, world.Events.Count);
        simulation.Run(24);
        HistoryEvent end = world.Events[^1];
        Assert.Equal((3UL, 1_440UL, SubsistenceEvents.ShortageEnded, "fuel", new ShortageFacts(1, 3, 100, 100, 300)),
            (end.Id, end.Tick, end.Kind, end.Reason, end.Facts));
        Assert.Equal([2UL], end.Causes);
        Assert.Equal((new EntityRef("household", 1), (WorkedCamp.Camp, 0)), (end.Subject, end.Cell!.Value));
        Assert.Empty(end.Actors);
        Assert.Null(world.Households[0].FuelGap);
        Assert.Null(world.Households[0].FoodGap);
    }

    [Fact]
    public void ThreeShortDaysInThirtyOneDoNot()
    {
        WorldSimulation simulation = ShortDays.Start(ShortDays.On(day => day is 1 or 15 or 31));
        simulation.Run(65 * 24);
        Assert.Single(simulation.World.Events);
        Assert.Equal(300, simulation.World.Households[0].Accounts.Lifetime.FuelMissingGrams);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Saved on day 100, when the first day of the episode has left the daily accounts.
    public void AnEpisodeOutlivesItsWindow(bool isSaved)
    {
        WorldSimulation simulation = ShortDays.Start(ShortDays.Odd);
        simulation.Run(5 * 24);
        Assert.Equal(new ShortageFacts(1, 3, 100, 0, 300), simulation.World.Events[^1].Facts);
        simulation.Run(95 * 24 - 10);
        if (isSaved)
        {
            simulation = WalkMaps.With(SaveFiles.RoundTrip(simulation.World), ShortDays.Odd);
        }

        WorldState world = simulation.World;
        simulation.Run(10);
        Assert.Equal(new Gap(1, 2, 50, 5_000), world.Households[0].FuelGap);
        simulation.Run(130 * 24 - world.Tick);
        Assert.Equal(2, world.Events.Count);
        Assert.Equal(new Gap(1, 2, 51, 5_100), world.Households[0].FuelGap);
        simulation.Run(24);
        HistoryEvent end = world.Events[^1];
        Assert.Equal((3, 3_144UL, SubsistenceEvents.ShortageEnded), (world.Events.Count, end.Tick, end.Kind));
        Assert.Equal(new ShortageFacts(1, 51, 100, 100, 5_100), end.Facts);
        Assert.Equal([2UL], end.Causes);
        simulation.Run(10 * 24);
        Assert.Equal(3, world.Events.Count);
    }

    [Fact]
    public void ASecondEpisodeStartsAfterTheFirstHasEnded()
    {
        WorldSimulation simulation = ShortDays.Start(ShortDays.On(day => day is 1 or 2 or 3 or 40 or 41 or 42));
        simulation.Run(42 * 24);
        Assert.Equal([0UL, 72, 33 * 24, 42 * 24], simulation.World.Events.Select(e => e.Tick));
        Assert.Equal(new ShortageFacts(40, 3, 100, 0, 300), simulation.World.Events[^1].Facts);
    }

    [Fact]
    public void DaysMoveToMonthsAndThenToOneSum()
    {
        RecordRules rules = Catalogue.Current.Records;
        Ledger<Renewal> ledger = Ledger<Renewal>.Start;
        for (ulong day = 1; day <= 91; day++)
        {
            Assert.Equal((day, (int)day, 0), (ledger.Days[^1].Day, ledger.Days.Length, ledger.Months.Length));
            Close();
        }

        // Day 92 is open, 91 to 2 are the latest closed days, and day 1 is the first in its month.
        Assert.Equal((92UL, 2UL, 91), (ledger.Days[^1].Day, ledger.Days[0].Day, ledger.Days.Length));
        Assert.Equal([new MonthEntry<Renewal>(1, 1, Of(1))], ledger.Months);

        while (ledger.Days[^1].Day < 821)
        {
            Close();
        }

        // Day 730, the last of year 2, left when day 820 closed.
        Assert.Equal((731UL, 24, Renewal.Zero), (ledger.Days[0].Day, ledger.Months.Length, ledger.Older));
        Assert.Equal((1UL, 1, 2UL, 12), (ledger.Months[0].Year, ledger.Months[0].Month, ledger.Months[^1].Year, ledger.Months[^1].Month));
        Close();
        Assert.Equal((732UL, 24), (ledger.Days[0].Day, ledger.Months.Length));
        Assert.Equal((1UL, 2, 3UL, 1), (ledger.Months[0].Year, ledger.Months[0].Month, ledger.Months[^1].Year, ledger.Months[^1].Month));
        // Days 1 to 31 and the 32nd to 59th.
        Assert.Equal((496L, 31L), (ledger.Older.TimberGrowthGrams, ledger.Older.FishRenewalGrams));
        Assert.Equal((28 * 91 / 2L, 28L), (ledger.Months[0].Totals.TimberGrowthGrams, ledger.Months[0].Totals.FishRenewalGrams));
        Assert.Equal((821 * 822 / 2L, 821L), (ledger.Lifetime.TimberGrowthGrams, ledger.Lifetime.FishRenewalGrams));

        void Close() => ledger = ledger.Add(Of(ledger.Days[^1].Day)).CloseDay(rules);

        // The number of the day itself, so that a day counted twice or in the wrong month shows.
        static Renewal Of(ulong day) => new((long)day, 1, 0, 0);
    }
}
