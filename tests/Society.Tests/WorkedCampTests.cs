using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>The worked camp of docs/subsistence.md, its variants, and sums worked out from its table.</summary>
public class WorkedCampTests
{
    // Tick, grain at camp, loss remainder, firewood.
    private static readonly (ulong Tick, long Grain, long Remainder, long Firewood)[] Table =
    [
        (0, 144_000, 0, 24_000), (24, 143_280, 0, 32_000), (96, 141_120, 0, 0), (144, 139_680, 0, 0), (744, 119_276, 800_000, 0),
        (1_728, 45_000, 960_000, 0), (1_752, 43_080, 960_000, 0), (2_160, 35_046, 960_000, 0), (3_600, 4_544, 20_000, 0),
        (3_624, 4_499, 460_000, 0), (3_648, 2_579, 460_000, 0), (4_344, 0, 460_000, 0), (4_353, 0, 460_000, 0),
        (4_354, 9_600, 460_000, 0), (4_368, 7_680, 460_000, 0),
    ];

    [Fact]
    public void CampFollowsItsTable()
    {
        WorldSimulation simulation = WorkedCamp.Start();
        WorldState world = simulation.World;
        Assert.Equal((WorkedCamp.Camp, 0), (world.Settlements.Single().Column, world.Settlements.Single().Row));
        Assert.Equal([155, 72, 86], new[] { WorkedCamp.Wood, WorkedCamp.Field, WorkedCamp.Shore }.Select(cell =>
            CampSearch.Of(world.Terrain, WorkedCamp.Camp, [], world.Definitions.Catalogue.Walking).SecondsTo(cell)!.Value));
        foreach (var (tick, grain, remainder, firewood) in Table)
        {
            simulation.Run(tick - world.Tick);
            Household home = world.Households.Single();
            Assert.Equal((tick, new Stock(firewood, 0, 0, grain, 1), remainder), (world.Tick, home.Stock, home.LossRemainder));
            Assert.Empty(home.Lots);
            Assert.DoesNotContain(world.Transport.Wear, w => w.Active);
        }
    }

    [Fact]
    public void LandAndCropFollowTheTable()
    {
        WorldSimulation simulation = WorkedCamp.Start();
        WorldState world = simulation.World;
        simulation.Run(24);
        Assert.Equal([new Site(WorkedCamp.Shore, 87_000, 48_000, 0), new Site(WorkedCamp.Wood, 0, 48_000, 99_980_000)], world.Environment.Sites);
        DayEntry<Totals> day = world.Households[0].Accounts.Closed[0];
        // 3,000 g of fish fill two of the 3.2 rations. Out and back takes 2 × 86 s and 2 × 155 s.
        Assert.Equal((1UL, new Totals(3_200, 0, 12_000, 0, 172 + 24_000 + 310 + 14_400, 172 + 310, 0, 0, 0,
            new Stock(20_000, 3_000, 0, 0, 0), new Stock(0, 3_000, 0, 720, 0), Stock.Empty)), (day.Day, day.Totals));

        simulation.Run(96 - world.Tick);
        Assert.Equal((12_000L, 4_000L), (world.Households[0].Accounts.Closed[3].Totals.FuelDueGrams, world.Households[0].Accounts.Closed[3].Totals.FuelMissingGrams));

        // Day 30 takes the last of the fish. Day 31 burns nothing, eats 1,920 g and loses a hundredth of the rest.
        simulation.Run(744 - world.Tick);
        Assert.Equal(0, WildStocks.At(world.Records, WorkedCamp.Shore).FishGrams);
        Assert.Equal((1_920L, 1_204L), (world.Households[0].Accounts.Closed[30].Totals.Eaten.Grain, world.Households[0].Accounts.Closed[30].Totals.Spoiled.Grain));

        // Day 70 finds 661 g beside the seed, which is worth 13,220 of 38,400 parts.
        simulation.Run(70 * 24 - world.Tick);
        Assert.Equal((70UL, 2_099L, 661L), (world.Households[0].Accounts.Closed[69].Day, world.Households[0].Accounts.Closed[69].Totals.FoodMissingMilli,
            world.Households[0].Accounts.Closed[69].Totals.Eaten.Grain));

        // Spring fills both pools again. The field's forage is lost to it in the morning.
        simulation.Run(2_160 - world.Tick);
        Assert.Empty(world.Environment.Sites);
        simulation.Run(7);
        Assert.Equal(Field.Claimed(WorkedCamp.Field, 1), Assert.Single(world.Environment.Fields));
        Assert.Equal(new Stock(0, 0, 0, 1_500, 0), world.Transport.WalkerOf(1)!.Cargo);
        Assert.Equal(new Renewal(20_000, 90_000, 0, 48_000), world.Environment.Renewals.Lifetime);

        simulation.Run(4_343 - world.Tick);
        Assert.Equal(new Field(WorkedCamp.Field, 1, 100, 100, 0, null, 0, 0, 0), Assert.Single(world.Environment.Fields));
        simulation.Step();
        Assert.Equal(new Field(WorkedCamp.Field, 1, 100, 100, 0, 100, 9_600, 0, 0), Assert.Single(world.Environment.Fields));

        simulation.Run(4_353 - world.Tick);
        Walker cutter = Assert.Single(world.Transport.Walkers);
        Assert.Equal((WalkStages.Work, 7_128, Stock.Empty), (cutter.Stage, cutter.WorkedSeconds, cutter.Cargo));
        Assert.Equal(new Field(WorkedCamp.Field, 1, 100, 100, 99, 100, 9_600, 9_504, 0), Assert.Single(world.Environment.Fields));
        simulation.Step();
        Assert.Equal((WalkStages.Done, Stock.Empty), (world.Transport.Walkers[0].Stage, world.Transport.Walkers[0].Cargo));
        Assert.Equal(new Field(WorkedCamp.Field, 1, 100, 100, 100, 100, 9_600, 0, 0), Assert.Single(world.Environment.Fields));

        // October clears the crop and keeps the claim. Everything was cut, so nothing failed.
        simulation.Run(6_552 - world.Tick);
        Assert.Equal(Field.Claimed(WorkedCamp.Field, 1), Assert.Single(world.Environment.Fields));
        Assert.DoesNotContain(world.Events, e => e.Kind == SubsistenceEvents.CropFailed);
    }

    [Fact]
    public void HistoryHoldsTwoShortagesAndOneHarvest()
    {
        WorldSimulation simulation = WorkedCamp.Start();
        WorldState world = simulation.World;
        simulation.Run(4_368);
        Assert.Equal((1UL, 0UL, FoundingEvents.Founded), (world.Events[0].Id, world.Events[0].Tick, world.Events[0].Kind));
        AssertEvent(world.Events[1], 2, 144, SubsistenceEvents.ShortageStarted, "fuel", WorkedCamp.Camp, new ShortageFacts(4, 3, 12_000, 0, 28_000));
        AssertEvent(world.Events[2], 3, 1_728, SubsistenceEvents.ShortageStarted, "food", WorkedCamp.Camp, new ShortageFacts(70, 3, 3_200, 0, 8_499));
        // 49 of 100 m² were down by 08:00, after 3,528 s.
        AssertEvent(world.Events[3], 4, 4_352, SubsistenceEvents.FirstHarvest, "cut", WorkedCamp.Field, new HarvestFacts(100, 49, 100, 4_704), 1);
        Assert.Equal(4, world.Events.Count);

        Household home = world.Households[0];
        Assert.Equal(new Gap(70, 3, 90, 285_801), home.FoodGap);
        Assert.Equal(new Gap(4, 2, 179, 1_586_000), home.FuelGap);

        static void AssertEvent(HistoryEvent entry, ulong id, ulong tick, string kind, string reason, int column, EventFacts facts, params ulong[] people)
        {
            Assert.Equal((id, tick, kind, reason), (entry.Id, entry.Tick, entry.Kind, entry.Reason));
            Assert.Equal((new EntityRef("household", 1), (column, 0)), (entry.Subject, entry.Cell!.Value));
            Assert.Equal(people.Select(person => new EntityRef("person", person)), entry.Actors);
            Assert.Empty(entry.Causes);
            Assert.Equal(facts, entry.Facts);
        }
    }

    [Fact]
    public void AccountsExplainEveryGram()
    {
        WorldSimulation simulation = WorkedCamp.Start();
        WorldState world = simulation.World;
        simulation.Run(4_368);
        Ledger<Totals> accounts = world.Households[0].Accounts;
        Totals sum = accounts.Lifetime;
        // 90 winter days, 91 in spring and the first of July.
        Assert.Equal((182 * 3_200L, 285_801L), (sum.FoodDueMilli, sum.FoodMissingMilli));
        Assert.Equal((90 * 12_000L + 91 * 6_000 + 4_000, 1_586_000L), (sum.FuelDueGrams, sum.FuelMissingGrams));
        Assert.Equal(24_000 + 20_000, sum.FuelDueGrams - sum.FuelMissingGrams);
        Assert.Equal((1_500L, 9_600L, 0L), (sum.SeedGrams, sum.CutGrams, sum.UncutLossGrams));
        Assert.Equal(new Stock(20_000, 90_000, 0, 0, 0), sum.Extracted);
        Assert.Equal((90_000L, 0L, 0L), (sum.Eaten.Fish, sum.Eaten.ForagedFood, sum.Eaten.Firewood));
        Assert.Equal(144_000 + 9_600 - 1_500 - 7_680, sum.Eaten.Grain + sum.Spoiled.Grain);
        int travel = 30 * 172 + 310 + 3 * 144;
        Assert.Equal((travel + 30 * 24_000 + 14_400 + 9_000 + 1_800 + 7_200L, (long)travel), (sum.LabourSeconds, sum.TravelSeconds));

        // Days 93 to 182 are closed and day 183 is open. Days 1 to 92 are in January to April.
        Assert.Equal((91, 93UL, 183UL), (accounts.Days.Length, accounts.Days[0].Day, accounts.Days[^1].Day));
        Assert.Equal([(1UL, 1), (1, 2), (1, 3), (1, 4)], accounts.Months.Select(m => (m.Year, m.Month)));
        Assert.Equal([31 * 3_200L, 28 * 3_200, 31 * 3_200, 2 * 3_200], accounts.Months.Select(m => m.Totals.FoodDueMilli));
        Assert.Equal(Totals.Zero, accounts.Older);
    }

    [Fact]
    public void ADrySpringHalvesTheCropAndNothingElse()
    {
        WorldSimulation normal = WorkedCamp.Start();
        WorldSimulation dry = WorkedCamp.Start(WorkedCamp.DrySpring);
        while (dry.World.Tick < 4_344)
        {
            normal.Run(181);
            dry.Run(181);
            string[] differences = Differences(FoundingMaps.Text(normal.World), FoundingMaps.Text(dry.World));
            Assert.Equal(dry.World.Tick is >= 2_160 and < 4_344 ? ["environment.weather.rainPercent: 100 != 50"]
                : dry.World.Tick < 2_160 ? [] : ["environment.fields[0].ripeGrams: 9600 != 4800", "environment.fields[0].springRainPercent: 100 != 50"], differences);
        }

        Assert.Equal(4_344UL, dry.World.Tick);
        Assert.Equal(4_800, dry.World.Environment.Fields[0].RipeGrams);
        dry.Run(10);
        Assert.Equal(4_800, dry.World.Households[0].Stock.Grain);
        dry.Run(14);
        Assert.Equal(2_880, dry.World.Households[0].Stock.Grain);
    }

    [Fact]
    public void AReliableFloodplainIgnoresTheDrySpring()
    {
        WorldSimulation simulation = WorkedCamp.Start(WorkedCamp.DrySpring, map: WorkedCamp.Floodplain);
        Assert.Equal(WorkedCamp.Camp, simulation.World.Settlements.Single().Column);
        Assert.True(CropYield.IsReliable(WorkedCamp.Floodplain, WorkedCamp.Field));
        Assert.False(CropYield.IsReliable(WorkedCamp.Map, WorkedCamp.Field));
        simulation.Run(4_344);
        Assert.Equal((9_600L, 50), (simulation.World.Environment.Fields[0].RipeGrams, simulation.World.Environment.Fields[0].SpringRainPercent!.Value));
        simulation.Run(24);
        Assert.Equal(7_680, simulation.World.Households[0].Stock.Grain);
    }

    [Fact]
    public void WithoutToolsTheSameWorkTakesLonger()
    {
        WorldSimulation simulation = WorkedCamp.Start(WorkedCamp.WithoutTools);
        WorldState world = simulation.World;
        simulation.Run(7);
        Assert.Equal((false, 20_000L, 24_000), (world.Transport.WalkerOf(2)!.Tool, world.Transport.WalkerOf(2)!.PlannedUnits, world.Transport.WalkerOf(2)!.PlannedWorkSeconds));
        simulation.Run(17);
        Assert.Equal(new Stock(32_000, 0, 0, 143_280, 0), world.Households[0].Stock);
        Assert.Equal(172 + 24_000 + 310 + 24_000, world.Households[0].Accounts.Closed[0].Totals.LabourSeconds);

        // 7,128 s of cutting at 120 s for a square metre.
        simulation.Run(4_353 - world.Tick);
        Assert.Equal((59, 5_664L), (world.Environment.Fields[0].CutM2, world.Environment.Fields[0].StoredGrams));
        simulation.Step();
        Assert.Equal(0, world.Households[0].Stock.Grain);
        simulation.Step();
        Assert.Equal(9_600, world.Households[0].Stock.Grain);
        simulation.Run(4_368 - world.Tick);
        Assert.Equal(7_680, world.Households[0].Stock.Grain);
    }

    [Fact]
    public void WithoutSowingTheTableStaysEmpty()
    {
        WorldSimulation simulation = WorkedCamp.Start(options: WorkedCamp.Unsown);
        WorldState world = simulation.World;
        simulation.Run(4_368);
        Totals sum = world.Households[0].Accounts.Lifetime;
        Assert.Equal((0L, 0L, 0L), (world.Households[0].Stock.Grain, sum.SeedGrams, sum.CutGrams));
        Assert.Equal(3_200, world.Households[0].Accounts.Closed[^1].Totals.FoodMissingMilli);
        Assert.Empty(world.Environment.Fields);
        Assert.DoesNotContain(world.Events, e => e.Kind is SubsistenceEvents.FirstHarvest or SubsistenceEvents.CropFailed);
        // No seed was kept back, so the store lasted past day 73, when the planted camp first went without.
        Assert.True(world.Households[0].FoodGap!.FirstDay > 73);
    }

    [Fact]
    public void EveryHourOfTheBusyDaysCanBeSaved()
    {
        // The days around each kind of trip, both shortages and every season. Each hour goes through a file.
        WorldSimulation control = WorkedCamp.Start();
        WorldState resumed = SaveFiles.RoundTrip(control.World);
        foreach (ulong day in new ulong[] { 1, 6, 30, 31, 72, 73, 90, 91, 92, 120, 151, 152, 181, 182, 183, 273, 274 })
        {
            ulong skip = SimulationCalendar.DayStart(day) - control.World.Tick;
            control.Run(skip);
            WalkMaps.With(resumed, WorkedCamp.Planted).Run(skip);
            for (int hour = 0; hour < 24; hour++)
            {
                control.Step();
                WalkMaps.With(resumed, WorkedCamp.Planted).Step();
                resumed = SaveFiles.RoundTrip(resumed);
            }

            Assert.Equal(FoundingMaps.Text(control.World), FoundingMaps.Text(resumed));
        }
    }

    /// <summary>Every value that differs between two states of one shape, by path.</summary>
    private static string[] Differences(string left, string right)
    {
        var found = new List<string>();
        Compare(JsonNode.Parse(left), JsonNode.Parse(right), "");
        return [.. found];

        void Compare(JsonNode? a, JsonNode? b, string path)
        {
            if (a is JsonObject first && b is JsonObject second)
            {
                Assert.Equal(first.Select(p => p.Key), second.Select(p => p.Key));
                foreach (var (key, value) in first)
                {
                    Compare(value, second[key], path.Length == 0 ? key : $"{path}.{key}");
                }
            }
            else if (a is JsonArray items && b is JsonArray others && items.Count == others.Count)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Compare(items[i], others[i], $"{path}[{i}]");
                }
            }
            else if ((a?.ToJsonString() ?? "null") != (b?.ToJsonString() ?? "null"))
            {
                found.Add($"{path}: {a?.ToJsonString() ?? "null"} != {b?.ToJsonString() ?? "null"}");
            }
        }
    }
}
