using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Dispatch, daily time budgets, movement and wear, from docs/walking.md. Times follow from the costs in WalkMaps.</summary>
public class WalkingTests
{
    private const int Camp = WalkMaps.Camp;
    private const int TripSeconds = 2 * (133 + 181) + 3_600;

    [Fact]
    public void TwoLowestAdultsSurveyTheNearestWood()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState world = simulation.World;
        simulation.Run(6);
        Assert.Equal("6 - pending", WalkMaps.Describe(world));

        simulation.Step();
        // Planned at 07:00. Nothing has been spent, and the second adult is off duty at home.
        Assert.Equal((7UL, "assigned"), (world.Transport.DispatchTick!.Value, world.Transport.Outcome));
        Assert.Equal([(1UL, 7UL), (2UL, 8UL)], world.Transport.Walkers.Select(w => (w.PersonId, w.DepartTick)));
        Assert.All(world.Transport.Walkers, w =>
        {
            Assert.Equal([Camp, 1, 0], w.Cells);
            Assert.Equal([133, 181], w.EdgeSeconds);
        });
        Assert.Equal(("outbound", 0, 0, 3_600, 0, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("waiting", null, 0, 3_600, 0, 25_000, 5_000), WalkMaps.State(world, 2));

        simulation.Step();
        Assert.Equal(("survey", null, 0, 314, 3_600, 5_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("outbound", 0, 0, 3_600, 0, 25_000, 5_000), WalkMaps.State(world, 2));
        Assert.Equal("0-1:1 1-2:1", WalkMaps.Wear(world));

        simulation.Step();
        Assert.Equal(("done", null, 0, 0, TripSeconds, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("survey", null, 0, 314, 3_600, 5_000, 5_000), WalkMaps.State(world, 2));
        Assert.Equal("0-1:3 1-2:3", WalkMaps.Wear(world));

        simulation.Step();
        string evening = WalkMaps.Describe(world)[3..];
        simulation.Run(13);
        // The finished day stays on show until midnight.
        Assert.Equal((23UL, evening), (world.Tick, WalkMaps.Describe(world)[3..]));
        Assert.Equal(("done", null, 0, 0, TripSeconds, 25_000, 5_000), WalkMaps.State(world, 2));
        simulation.Step();
        Assert.Equal("24 - pending\n0-1 2\n1-2 2", WalkMaps.Describe(world));
        simulation.Run(7);
        Assert.Equal((31UL, "assigned", 31UL, 32UL), (world.Transport.DispatchTick!.Value, world.Transport.Outcome,
            world.Transport.Walkers[0].DepartTick, world.Transport.Walkers[1].DepartTick));
    }

    [Fact]
    public void RoutineWalksLeaveGoodsAndHistoryAlone()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState world = simulation.World;
        ImmutableArray<Household> households = world.Households;
        Person[] people = [.. world.People];
        var ids = world.NextIds.ToArray();
        simulation.Run(7 * 24);

        Assert.Single(world.Events);
        Assert.Equal(households.Select(h => (h.Id, h.SettlementId, string.Join(",", h.Stock))), world.Households.Select(h => (h.Id, h.SettlementId, string.Join(",", h.Stock))));
        Assert.Equal(people, world.People);
        Assert.Equal(ids, world.NextIds);
        Assert.Empty(world.ScheduledWork);
    }

    [Fact]
    public void FifthDayOpensThePathAndTheSixthUsesIt()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState world = simulation.World;
        for (int day = 1; day <= 6; day++)
        {
            simulation.Run((ulong)(day - 1) * 24 + 7 - world.Tick);
            // (72 + 194) × 0.425 = 113.05 and (194 + 168) × 0.425 = 153.85.
            Assert.All(world.Transport.Walkers, w => Assert.Equal(day == 6 ? [114, 154] : [133, 181], w.EdgeSeconds));
            simulation.Run(4);
            string path = day >= 5 ? "p" : "";
            int passes = day == 6 ? 14 : 2 + 2 * day;
            Assert.Equal($"0-1:{passes}{path} 1-2:{passes}{path}", WalkMaps.Wear(world));
        }

        Assert.Equal(("done", null, 0, 0, 2 * 268 + 3_600, 25_000, 5_000), WalkMaps.State(world, 1));
    }

    [Fact]
    public void TwelvePassesMakeAPathThatFadesOverFourNights()
    {
        // The last edge has a ford, so a path there saves 10 of its 192 seconds.
        WorldSimulation simulation = WalkMaps.Simulation(
            WalkMaps.Trail(1, 100, 5), new WalkingSystem((tick, _, _) => tick switch
            {
                7 => new MorningOrders([.. new ulong[] { 1, 2, 5, 6, 9, 10 }.Select(id => new WalkOrder(id, 7))], Camp + 1),
                _ => new MorningOrders([], null),
            }));
        WorldState world = simulation.World;
        simulation.Run(8);
        Assert.Equal("2-3:6", WalkMaps.Wear(world));
        simulation.Run(1);
        Assert.Equal("2-3:12p", WalkMaps.Wear(world));
        Assert.All(world.Transport.Walkers, w => Assert.Equal((192, 3_984, "done"), (w.EdgeSeconds.Single(), w.UsedSeconds, w.Stage)));

        foreach (string wear in new[] { "2-3:10p", "2-3:8p", "2-3:6p", "2-3:4", "2-3:2", "" })
        {
            simulation.Run(24 - world.Tick % 24);
            Assert.Equal((0UL, wear), (world.Tick % 24, WalkMaps.Wear(world)));
        }
    }

    [Fact]
    public void PlansAfterTwelvePassesCostSixtyTwoAndOneHundredAndEightyTwo()
    {
        foreach (var (flow, plain, discounted) in new[] { (0, 72, 62), (100, 192, 182) })
        {
            WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1, flow, flow == 0 ? 0 : 5), new WalkingSystem((tick, _, _) =>
                new MorningOrders([.. (tick == 7 ? new ulong[] { 1, 2, 5, 6, 9, 10 } : [1]).Select(id => new WalkOrder(id, tick))], Camp + 1)));
            simulation.Run(7);
            Assert.Equal(plain, simulation.World.Transport.Walkers[0].EdgeSeconds.Single());
            simulation.Run(24);
            Assert.Equal(("2-3:10p", discounted), (WalkMaps.Wear(simulation.World), simulation.World.Transport.Walkers[0].EdgeSeconds.Single()));
        }
    }

    [Fact]
    public void APathThatOpensMidTripLeavesTheTripAsPlanned()
    {
        // Five early walkers bring the edge to 10 passes. The sixth is out when two more arrive behind them.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1),
            WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7), (9, 7), (10, 8), (13, 8)));
        WorldState world = simulation.World;
        simulation.Run(9);
        Assert.Equal("2-3:12p", WalkMaps.Wear(world));
        Assert.Equal(("survey", null, 0, 72, 3_600, 35_000, 5_000), WalkMaps.State(world, 10));
        simulation.Run(1);
        Assert.Equal(("done", null, 0, 0, 3_744, 25_000, 5_000), WalkMaps.State(world, 10));
        Assert.Equal(72, world.Transport.WalkerOf(10)!.EdgeSeconds.Single());
        Assert.Equal("2-3:14p", WalkMaps.Wear(world));
    }

    [Fact]
    public void WearStopsAtSixty()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1), new WalkingSystem((tick, _, people) => new MorningOrders(
            [.. people.Where(p => p.AgeYearsAt(tick) >= 18).Select(p => new WalkOrder(p.Id, tick))], Camp + 1)));
        WorldState world = simulation.World;
        simulation.Run(9);
        Assert.Equal((24, "2-3:48p"), (world.Transport.Walkers.Length, WalkMaps.Wear(world)));
        simulation.Run(15 + 8);
        // 46 after one night, then 24 more passes on the way out reach 70.
        Assert.Equal((32UL, "2-3:60p"), (world.Tick, WalkMaps.Wear(world)));
        simulation.Run(1);
        Assert.Equal("2-3:60p", WalkMaps.Wear(world));
        simulation.Run(15);
        Assert.Equal((48UL, "2-3:58p"), (world.Tick, WalkMaps.Wear(world)));
    }

    [Fact]
    public void LongWalkSpendsWholeHoursAcrossEdgesAndStages()
    {
        // 49 edges of 72 s and one of 192 s. Three hours and 240 s in all.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once(Camp + 50, (1, 7)));
        WorldState world = simulation.World;
        simulation.Run(8);
        Assert.Equal(("outbound", 49, 72, 3_600, 3_600, 515_000 + 3_750, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(49, world.Transport.Wear.Length);
        simulation.Step();
        // Finishing the ford takes 120 s, so 3,480 s of the survey fit in this hour.
        Assert.Equal(("survey", null, 0, 120, 7_200, 525_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal((50, 1), (world.Transport.Wear.Length, world.Transport.Wear[^1].Passes));
        simulation.Step();
        // 120 s of survey, the ford, 45 plain edges, then 48 s from cell 6 towards 5. The offset truncates to −6,666.
        Assert.Equal(("return", 3, 48, 0, 10_800, 65_000 - 6_666, 5_000), WalkMaps.State(world, 1));
        simulation.Step();
        Assert.Equal(("done", null, 0, 0, 11_040, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.All(world.Transport.Wear, w => Assert.Equal((2, false), (w.Passes, w.Active)));
        simulation.Run(13);
        Assert.Equal("24 - pending", WalkMaps.Describe(world));
    }

    // 72 s edges. Out, back and the survey take 144 s an edge and one hour.
    [Theory]
    [InlineData(50, 14, true)] // Exactly the three hours before 17:00.
    [InlineData(51, 14, false)]
    [InlineData(25, 15, true)]
    [InlineData(1, 16, false)] // Not even the shortest trip fits the last hour.
    [InlineData(175, 7, true)] // Exactly the eight hours of a day.
    [InlineData(176, 7, false)] // Well inside the ten hours of the window.
    public void TripMustFitTheDayAndTheWindow(int edges, int hour, bool fits)
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(edges), WalkMaps.Once(Camp + edges, (1, (ulong)hour)));
        WorldState world = simulation.World;
        simulation.Run(7);
        Assert.Equal(fits ? "assigned" : "no-reachable-wood", world.Transport.Outcome);
        Assert.Equal((7UL, fits ? 1 : 0), (world.Transport.DispatchTick!.Value, world.Transport.Walkers.Length));
        simulation.Run(10);
        if (fits)
        {
            Assert.Equal(("done", null, 0, 0, edges * 144 + 3_600, 25_000, 5_000), WalkMaps.State(world, 1));
        }

        Assert.Equal(fits ? edges : 0, world.Transport.Wear.Length);
        Assert.All(world.People, p => Assert.Equal((25_000L, 5_000L), (p.XCm, p.YCm)));
    }

    [Fact]
    public void OneLateWalkerKeepsBothAtHome()
    {
        // The plan is shared, so a trip that fits only the first departure sends nobody.
        foreach (var (second, outcome) in new[] { (14UL, "assigned"), (15UL, "no-reachable-wood") })
        {
            WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(50), WalkMaps.Once(Camp + 50, (1, 7), (2, second)));
            simulation.Run(7);
            Assert.Equal((outcome, outcome == "assigned" ? 2 : 0), (simulation.World.Transport.Outcome, simulation.World.Transport.Walkers.Length));
        }
    }

    [Fact]
    public void WoodBehindAHardRiverKeepsEveryoneHome()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.CutOff);
        WorldState world = simulation.World;
        Assert.Equal((0, 0), (world.Settlements.Single().Column, world.Settlements.Single().Row));
        simulation.Run(7);
        Assert.Equal("7 7 no-reachable-wood", WalkMaps.Describe(world));
        simulation.Run(16);
        Assert.Equal("23 7 no-reachable-wood", WalkMaps.Describe(world));
        simulation.Run(8);
        Assert.Equal("31 31 no-reachable-wood", WalkMaps.Describe(world));
        Assert.All(world.People, p => Assert.Equal((5_000L, 5_000L), (p.XCm, p.YCm)));
        Assert.Single(world.Events);
    }

    [Fact]
    public void AdultsAreCountedInCompletedYearsAtSevenOClock()
    {
        const long Eighteen = 18 * 8_760;
        // Nobody of age by a single hour, one who turns 18 at 07:00, and one adult beside the dead.
        Assert.Equal("7 7 no-adult", After(p => p with { AgeAtEntryHours = Math.Min(p.AgeAtEntryHours, Eighteen - 8) }));
        Assert.StartsWith("7 7 assigned\n3 outbound ", After(p => p with { AgeAtEntryHours = p.Id == 3 ? Eighteen - 7 : Eighteen - 8 }));
        Assert.Equal(2, After(p => p with { AgeAtEntryHours = p.Id == 3 ? Eighteen - 7 : Eighteen - 8 }).Split('\n').Length);
        Assert.Equal([5UL, 6UL], Sent(p => p.Id < 5 ? p with { Life = "dead" } : p));
        Assert.Equal([2UL, 5UL], Sent(p => p.Id == 1 ? p with { XCm = p.XCm + 10_000 } : p));
        Assert.Equal([9UL, 48UL], Sent(p => p with { AgeAtEntryHours = p.Id is 9 or 48 ? Eighteen : 0 }));

        string After(Func<Person, Person> change) => WalkMaps.Describe(Morning(change));
        ulong[] Sent(Func<Person, Person> change) => [.. Morning(change).Transport.Walkers.Select(w => w.PersonId)];

        WorldState Morning(Func<Person, Person> change)
        {
            WorldState world = WalkMaps.Simulation(WalkMaps.Trail(1)).World;
            world = WalkMaps.WithPeople(world, world.People.Select(change));
            WorldSimulation.CreateStandard(world).Run(7);
            return world;
        }
    }

    [Fact]
    public void WorldsWithoutACampNeverDispatch()
    {
        foreach (WorldState world in new[]
        {
            new WorldState(42, WalkMaps.Trail(1)), WorldState.CreateFounders(42, FoundingMaps.AllSea, null), WorldFixtures.CreateTinyWorld(),
        })
        {
            WorldSimulation simulation = WorldSimulation.CreateStandard(world);
            foreach (ulong tick in new ulong[] { 7, 8, 24, 31, 168 })
            {
                simulation.Run(tick - world.Tick);
                Assert.Equal($"{tick} - pending", WalkMaps.Describe(world));
            }
        }
    }

    [Fact]
    public void SearchSkipsTheCampCell()
    {
        // The camp itself stands in forest, so the walk goes to the next one.
        TerrainMap map = FoundingMaps.Row(50, 5, FoundingMaps.Forest, FoundingMaps.Grass, FoundingMaps.Forest);
        WorldSimulation simulation = WalkMaps.Simulation(map);
        simulation.Run(7);
        int camp = simulation.World.Settlements.Single().Column;
        Assert.Equal(0, camp);
        Assert.Equal([0, 1, 2], simulation.World.Transport.Walkers[0].Cells);
    }
}

/// <summary>Full-size regions of docs/testing.md, generated once in parallel for the classes that walk on them.</summary>
public sealed class ReferenceRegions
{
    public static readonly ulong[] Seeds = [0, 7, 16, 42, 8760];

    public ReferenceRegions() => Parallel.ForEach(Seeds, seed => RegionalMaps.Of(seed));
}

/// <summary>The reference walks of docs/walking.md. A class of its own, so that it runs beside the others.</summary>
public class WalkReferenceTests(ReferenceRegions regions) : IClassFixture<ReferenceRegions>
{
    [Theory]
    [InlineData(0, 244, 219, 243, 218, 124, 3_848)]
    [InlineData(7, 192, 55, 193, 54, 169, 3_938)]
    [InlineData(16, 198, 479, 199, 478, 133, 3_866)]
    [InlineData(42, 263, 259, 263, 258, 100, 3_800)]
    [InlineData(8760, 148, 351, 149, 347, 368, 4_336)]
    public void FirstDayMatchesTheReferenceWalk(ulong seed, int column, int row, int toColumn, int toRow, long outward, long trip)
    {
        Assert.NotNull(regions);
        TerrainMap map = RegionalMaps.Of(seed);
        WorldState world = WorldState.CreateFounders(seed, map, new TerrainSettings());
        WorldSimulation simulation = WorldSimulation.CreateStandard(world);
        Assert.Equal((column, row), (world.Settlements.Single().Column, world.Settlements.Single().Row));
        simulation.Run(7);
        var oracle = new WalkOracle(map);
        int[] expected = oracle.Route(row * 512 + column, oracle.IsForest, (_, _) => false, 2_000)!;
        Assert.Equal(toRow * 512 + toColumn, expected[^1]);
        Assert.Equal([1UL, 2UL], world.Transport.Walkers.Select(w => w.PersonId));
        Assert.All(world.Transport.Walkers, w =>
        {
            Assert.Equal(expected, w.Cells);
            Assert.Equal(expected.Zip(expected.Skip(1), (a, b) => oracle.Seconds(a, b, false)!.Value), w.EdgeSeconds);
            Assert.Equal(outward, w.EdgeSeconds.Sum());
        });

        simulation.Run(4);
        Assert.All(world.Transport.Walkers, w => Assert.Equal(("done", trip), (w.Stage, (long)w.UsedSeconds)));
    }

    [Fact]
    public void SeedSevenWearsInItsPathOnTheFifthDay()
    {
        WorldState world = Seven();
        WorldSimulation simulation = WorldSimulation.CreateStandard(world);
        // East, then north.
        string[] edges = [$"{55 * 512 + 192}-{55 * 512 + 193}", $"{54 * 512 + 193}-{55 * 512 + 193}"];
        simulation.Run(8);
        Assert.Equal([55 * 512 + 192, 55 * 512 + 193, 54 * 512 + 193], world.Transport.Walkers[0].Cells);
        Assert.Equal(("survey", null, 0, 169, 3_600, 1_935_000, 545_000), WalkMaps.State(world, 1));
        Assert.Equal(("outbound", 0, 0, 3_600, 0, 1_925_000, 555_000), WalkMaps.State(world, 2));
        for (int day = 1; day <= 5; day++)
        {
            simulation.Run((ulong)day * 24 - 1 - world.Tick);
            AssertWear(2 + 2 * day, day == 5);
            simulation.Step();
            AssertWear(2 * day, day == 5);
            if (day == 4)
            {
                simulation.Run(105 - world.Tick);
                AssertWear(11, false);
                simulation.Step();
                AssertWear(12, true);
            }
        }

        Assert.Equal(120UL, world.Tick);
        simulation.Run(7);
        var oracle = new WalkOracle(world.Terrain);
        Walker first = world.Transport.Walkers[0];
        int[] expected = oracle.Route(55 * 512 + 192, oracle.IsForest, (low, high) => edges.Contains($"{low}-{high}"), 2_000)!;
        Assert.Equal(expected, first.Cells);
        Assert.Equal(expected.Zip(expected.Skip(1), (a, b) => oracle.Seconds(a, b, true)!.Value), first.EdgeSeconds);
        Assert.True(first.EdgeSeconds.Sum() < 169);

        void AssertWear(int passes, bool path) => Assert.Equal(
            string.Join(" ", edges.Order(StringComparer.Ordinal).Select(e => $"{e}:{passes}{(path ? "p" : "")}")), WalkMaps.Wear(world));
    }

    // At 7 the second departure is pending. At 9 the first walker is home and the second is out.
    [Fact]
    public void SeedSevenResumedMidMorningMatchesAnUninterruptedRun()
    {
        WorldState control = Seven();
        WorldSimulation simulation = WorldSimulation.CreateStandard(control);
        var resumed = new List<WorldSimulation>();
        while (control.Tick < 145)
        {
            simulation.Step();
            foreach (WorldSimulation other in resumed)
            {
                other.Step();
                Assert.Equal(WalkMaps.Describe(control), WalkMaps.Describe(other.World));
            }

            if (control.Tick is 7 or 9)
            {
                resumed.Add(WorldSimulation.CreateStandard(SaveFiles.RoundTrip(control)));
                Assert.Equal(WalkMaps.Describe(control), WalkMaps.Describe(resumed[^1].World));
            }
        }

        Assert.Equal(2, resumed.Count);
        byte[] expected = CanonicalState.Encode(control);
        Assert.All(resumed, other => Assert.True(expected.AsSpan().SequenceEqual(CanonicalState.Encode(other.World))));
    }

    [Fact]
    public void WatchingTheFirstWalkerStopsAtTheBend()
    {
        var single = new WorldHost(WorldSimulation.CreateStandard(Seven()));
        var free = new WorldHost(WorldSimulation.CreateStandard(Seven()));
        var watched = new WorldHost(WorldSimulation.CreateStandard(Seven()));
        foreach (WorldHost host in new[] { single, free, watched })
        {
            for (int i = 0; i < 6; i++)
            {
                Assert.True(host.TryStep());
            }
        }

        free.SetPaused(false);
        Assert.Equal(4, free.AdvanceFrame(TimeSpan.FromSeconds(5.5)));

        watched.Watch(1);
        watched.SetPaused(false);
        Assert.Equal(2, watched.AdvanceFrame(TimeSpan.FromSeconds(5.5)));
        Assert.Equal((8UL, true, null), (watched.Current.Tick, watched.IsPaused, watched.Watching));
        WatchStop stop = watched.Stop!;
        Assert.Equal((8UL, 1UL), (stop.Tick, stop.Walk.Id));
        TimedWaypoint[] way = [.. stop.Walk.Waypoints];
        Assert.Equal([(1_925_000L, 555_000L), (1_935_000, 555_000), (1_935_000, 545_000), (1_935_000, 545_000)], way.Select(p => (p.XCm, p.YCm)));
        Assert.Equal((0, 169, 3_600), (way[0].Second, way[2].Second, way[3].Second));
        watched.SetPaused(false);
        Assert.Equal(0, watched.AdvanceFrame(TimeSpan.Zero));

        single.TryStep();
        single.TryStep();
        Assert.Equal(single.Digest().Root, watched.Digest().Root);

        // Armed again, it shows the return: still until 169 s, home at 338 s.
        watched.Watch(1);
        Assert.Equal(1, watched.AdvanceFrame(TimeSpan.FromSeconds(1)));
        TimedWaypoint[] home = [.. watched.Stop!.Walk.Waypoints];
        Assert.Equal((0, 169, 338, 3_600), (home[0].Second, home[1].Second, home[^2].Second, home[^1].Second));
        Assert.Equal((home[0].XCm, home[0].YCm), (home[1].XCm, home[1].YCm));
        Assert.Equal((1_925_000L, 555_000L), (home[^2].XCm, home[^2].YCm));
    }

    private static WorldState Seven() => WorldState.CreateFounders(7, RegionalMaps.Of(7), new TerrainSettings());
}
