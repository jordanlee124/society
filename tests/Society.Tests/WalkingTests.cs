using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>
/// Dispatch, daily time budgets, movement and wear, from docs/walking.md. Times follow from the costs in WalkMaps, and
/// most trips are an hour of gathering, so that they can be worked out by hand.
/// </summary>
public class WalkingTests
{
    private const int Camp = WalkMaps.Camp;
    private const int WestSeconds = 2 * (133 + 181) + 3_600;
    private const int EastSeconds = 2 * 72 + 3_600;

    [Fact]
    public void EveryoneLeavesAtSevenAndIsHomeBeforeDark()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState world = simulation.World;
        simulation.Run(6);
        Assert.Equal("6 - pending", WalkMaps.Describe(world));

        simulation.Step();
        // Planned at 07:00. Nothing has been spent yet.
        Assert.Equal((7UL, "assigned"), (world.Transport.DispatchTick!.Value, world.Transport.Outcome));
        Assert.Equal([(1UL, 7UL), (2UL, 7UL)], world.Transport.Walkers.Select(w => (w.PersonId, w.DepartTick)));
        Assert.Equal([Camp, 1, 0], world.Transport.Walkers[0].Cells);
        Assert.Equal([133, 181], world.Transport.Walkers[0].EdgeSeconds);
        Assert.Equal([Camp, Camp + 1], world.Transport.Walkers[1].Cells);
        Assert.Equal([72], world.Transport.Walkers[1].EdgeSeconds);
        Assert.Equal(("outbound", 0, 0, 3_600, 0, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("outbound", 0, 0, 3_600, 0, 25_000, 5_000), WalkMaps.State(world, 2));

        simulation.Step();
        Assert.Equal(("work", null, 0, 314, 3_600, 5_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("work", null, 0, 72, 3_600, 35_000, 5_000), WalkMaps.State(world, 2));
        Assert.Equal("0-1:1 1-2:1 2-3:1", WalkMaps.Wear(world));

        simulation.Step();
        Assert.Equal(("done", null, 0, 0, WestSeconds, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(("done", null, 0, 0, EastSeconds, 25_000, 5_000), WalkMaps.State(world, 2));
        Assert.Equal("0-1:2 1-2:2 2-3:2", WalkMaps.Wear(world));

        string evening = WalkMaps.Describe(world)[1..];
        simulation.Run(14);
        // The finished day stays on show until midnight.
        Assert.Equal((23UL, evening), (world.Tick, WalkMaps.Describe(world)[2..]));
        simulation.Step();
        Assert.Equal("24 - pending", WalkMaps.Describe(world));
        simulation.Run(7);
        Assert.Equal((31UL, "assigned"), (world.Transport.DispatchTick!.Value, world.Transport.Outcome));
        Assert.All(world.Transport.Walkers, w => Assert.Equal(31UL, w.DepartTick));
    }

    [Fact]
    public void OrdersAreTakenOnceADay()
    {
        // Nobody gets a second trip on one day, and a day without orders still counts as decided.
        var asked = new List<ulong>();
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1), new SubsistenceOptions((tick, _) =>
        {
            asked.Add(tick);
            return tick == 7 ? [.. WalkMaps.Errands((1, Camp + 1))] : [];
        }));
        simulation.Run(48);
        Assert.Equal([7UL, 31], asked);
        simulation.Run(7);
        Assert.Equal("55 55 no-task", WalkMaps.Describe(simulation.World));
    }

    [Fact]
    public void RoutineTripsLeaveHistoryAndPeopleAlone()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState world = simulation.World;
        Person[] people = [.. world.People];
        var ids = world.NextIds.ToArray();
        simulation.Run(4 * 24);

        Assert.Single(world.Events);
        Assert.Equal(people, world.People);
        Assert.Equal(ids, world.NextIds);
        Assert.Empty(world.ScheduledWork);
    }

    [Fact]
    public void FifthDayOpensThePathAndTheSixthUsesIt()
    {
        // Two people share the first edge, so it gains four passes a day and loses two a night.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(2), WalkMaps.Daily((1, Camp + 1), (2, Camp + 2)));
        WorldState world = simulation.World;
        for (int day = 1; day <= 6; day++)
        {
            simulation.Run((ulong)(day - 1) * 24 + 7 - world.Tick);
            int first = day == 6 ? 62 : 72;
            Assert.Equal([first], world.Transport.Walkers[0].EdgeSeconds);
            Assert.Equal([first, 72], world.Transport.Walkers[1].EdgeSeconds);
            simulation.Run(4);
            string path = day >= 5 ? "p" : "";
            Assert.Equal($"2-3:{2 + 2 * day}{path} 3-4:2", WalkMaps.Wear(world));
        }

        Assert.Equal(("done", null, 0, 0, 2 * (62 + 72) + 3_600, 25_000, 5_000), WalkMaps.State(world, 2));
    }

    [Fact]
    public void AWornForestTrackCostsLess()
    {
        // One worker a cell never wears this way in, so the wear is put there by hand.
        WorldState world = WalkMaps.Simulation(WalkMaps.Trail(1)).World;
        world = WalkMaps.Changed(world, transport: Transport.Empty with { Wear = [new Wear(0, 1, 12, true, 12, true), new Wear(1, 2, 12, true, 12, true)] });
        WalkMaps.With(world, WalkMaps.EastAndWest).Run(7);
        // (72 + 194) × 0.425 = 113.05 and (194 + 168) × 0.425 = 153.85.
        Assert.Equal([114, 154], world.Transport.Walkers[0].EdgeSeconds);
    }

    [Fact]
    public void TwelvePassesMakeAPathThatFadesOverFourNights()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(6), WalkMaps.Once(WalkMaps.Six));
        WorldState world = simulation.World;
        simulation.Run(8);
        Assert.Equal("2-3:6 3-4:5 4-5:4 5-6:3 6-7:2 7-8:1", WalkMaps.Wear(world));
        simulation.Run(1);
        Assert.Equal("2-3:12p 3-4:10 4-5:8 5-6:6 6-7:4 7-8:2", WalkMaps.Wear(world));
        Assert.Equal(Enumerable.Range(1, 6).Select(edges => edges * 144 + 3_600), world.Transport.Walkers.Select(w => w.UsedSeconds));

        foreach (string wear in new[]
        {
            "2-3:10p 3-4:8 4-5:6 5-6:4 6-7:2", "2-3:8p 3-4:6 4-5:4 5-6:2", "2-3:6p 3-4:4 4-5:2", "2-3:4 3-4:2", "2-3:2", "",
        })
        {
            simulation.Run(24 - world.Tick % 24);
            Assert.Equal((0UL, wear), (world.Tick % 24, WalkMaps.Wear(world)));
        }
    }

    [Fact]
    public void PlansAfterTwelvePassesCostSixtyTwoAndOneHundredAndEightyTwo()
    {
        // With a river in the first column the worn edge has a ford, and a path there saves 10 of its 192 seconds.
        foreach (var (flow, plain, discounted) in new[] { (0, 72, 62), (100, 192, 182) })
        {
            WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(6, flow, flow == 0 ? 0 : 5, riverEdge: 1),
                WalkMaps.Script(day => WalkMaps.Errands(day == 1 ? WalkMaps.Six : [(1, Camp + 1)])));
            simulation.Run(7);
            Assert.Equal(plain, simulation.World.Transport.Walkers[0].EdgeSeconds.Single());
            simulation.Run(24);
            Assert.StartsWith("2-3:10p ", WalkMaps.Wear(simulation.World));
            Assert.Equal(discounted, simulation.World.Transport.Walkers[0].EdgeSeconds.Single());
        }
    }

    [Fact]
    public void APathThatOpensMidTripLeavesTheTripAsPlanned()
    {
        // Six short trips bring the first edge to 13 passes while the seventh, twice as long, is still at work.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(7), WalkMaps.Script(day =>
            day == 1 ? [.. WalkMaps.Errands(WalkMaps.Six), new WorkOrder(13, Activities.Forage, Camp + 7, 2 * WalkMaps.Errand)] : []));
        WorldState world = simulation.World;
        simulation.Run(9);
        Assert.StartsWith("2-3:13p ", WalkMaps.Wear(world));
        Assert.Equal(("work", null, 0, 504, 7_200, 95_000, 5_000), WalkMaps.State(world, 13));
        simulation.Run(1);
        Assert.Equal(("done", null, 0, 0, 7_200 + 2 * 504, 25_000, 5_000), WalkMaps.State(world, 13));
        Assert.Equal(Enumerable.Repeat(72, 7), world.Transport.WalkerOf(13)!.EdgeSeconds);
        Assert.StartsWith("2-3:14p ", WalkMaps.Wear(world));
    }

    [Fact]
    public void WearStopsAtSixty()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(24),
            WalkMaps.Daily([.. Enumerable.Range(0, 24).Select(i => ((ulong)(4 * (i / 2) + 1 + i % 2), Camp + 1 + i))]));
        WorldState world = simulation.World;
        simulation.Run(9);
        Assert.Equal((24, 48, true), (world.Transport.Walkers.Length, First().Passes, First().Active));
        simulation.Run(15);
        Assert.Equal((46, 46, true), (First().Passes, First().DawnPasses, First().DawnActive));
        simulation.Run(8);
        // 24 more passes on the way out reach 70. What was there at dawn stays on record.
        Assert.Equal((32UL, 60, 46), (world.Tick, First().Passes, First().DawnPasses));
        Assert.All(world.Transport.Walkers, w => Assert.Equal(62, w.EdgeSeconds[0]));
        simulation.Run(1);
        Assert.Equal(60, First().Passes);
        simulation.Run(15);
        Assert.Equal((48UL, 58), (world.Tick, First().Passes));

        Wear First() => world.Transport.Wear[0];
    }

    [Fact]
    public void LongWalkSpendsWholeHoursAcrossEdgesAndStages()
    {
        // 49 edges of 72 s and one of 192 s. Three hours and 240 s in all.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once((1, Camp + 50)));
        WorldState world = simulation.World;
        simulation.Run(8);
        Assert.Equal(("outbound", 49, 72, 3_600, 3_600, 515_000 + 3_750, 5_000), WalkMaps.State(world, 1));
        Assert.Equal(49, world.Transport.Wear.Length);
        simulation.Step();
        // Finishing the ford takes 120 s, so 3,480 s of the work fit in this hour.
        Assert.Equal(("work", null, 0, 120, 7_200, 525_000, 5_000), WalkMaps.State(world, 1));
        Assert.Equal((50, 1), (world.Transport.Wear.Length, world.Transport.Wear[^1].Passes));
        simulation.Step();
        // 120 s of work, the ford, 45 plain edges, then 48 s from cell 6 towards 5. The offset truncates to −6,666.
        Assert.Equal(("return", 3, 48, 0, 10_800, 65_000 - 6_666, 5_000), WalkMaps.State(world, 1));
        simulation.Step();
        Assert.Equal(("done", null, 0, 0, 11_040, 25_000, 5_000), WalkMaps.State(world, 1));
        Assert.All(world.Transport.Wear, w => Assert.Equal((2, false), (w.Passes, w.Active)));
        simulation.Run(13);
        Assert.Equal("24 - pending", WalkMaps.Describe(world));
    }

    // 72 s edges, so the way there and back takes 144 s an edge out of 28,800 s. Winter forage is 432 g an hour.
    [Theory]
    [InlineData(1, 3_438)] // 28,656 s of work would give 3,438.7 g.
    [InlineData(175, 432)] // Exactly an hour is left.
    [InlineData(199, 17)] // 144 s give 17.28 g.
    [InlineData(200, 0)] // The way alone takes the day, so nobody leaves.
    public void TheDayLimitsWhatIsPlanned(int edges, int grams)
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(edges), WalkMaps.Script(day =>
            day == 1 ? [new WorkOrder(1, Activities.Forage, Camp + edges, long.MaxValue)] : []));
        WorldState world = simulation.World;
        simulation.Run(7);
        Assert.Equal((7UL, grams > 0 ? "assigned" : "no-task"), (world.Transport.DispatchTick!.Value, world.Transport.Outcome));
        Assert.Equal(grams > 0 ? [(long)grams] : [], world.Transport.Walkers.Select(w => w.PlannedUnits));
        simulation.Run(10);
        if (grams > 0)
        {
            // A gram takes 8⅓ s, and the last second is rounded up.
            int used = edges * 144 + (grams * 25 + 2) / 3;
            Assert.InRange(used, 1, 28_800);
            Assert.Equal(("done", null, 0, 0, used, 25_000, 5_000), WalkMaps.State(world, 1));
        }

        Assert.Equal(grams > 0 ? edges : 0, world.Transport.Wear.Length);
        Assert.All(world.People, p => Assert.Equal((25_000L, 5_000L), (p.XCm, p.YCm)));
    }

    [Fact]
    public void AnImpossibleOrderKeepsOnlyThatPersonHome()
    {
        // The camp's own cell, rock, a cell off the map, and one that is too far away. The sixth person goes.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(201), WalkMaps.Once(
            (1, Camp), (2, 1), (5, Camp + 202), (6, -1), (9, Camp + 201), (10, Camp + 1)));
        simulation.Run(7);
        Assert.Equal([10UL], simulation.World.Transport.Walkers.Select(w => w.PersonId));
        Assert.Equal("assigned", simulation.World.Transport.Outcome);
    }

    [Fact]
    public void WorkBehindAHardRiverKeepsEveryoneHome()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.CutOff, WalkMaps.Daily((1, 2)));
        WorldState world = simulation.World;
        Assert.Equal((0, 0), (world.Settlements.Single().Column, world.Settlements.Single().Row));
        simulation.Run(7);
        Assert.Equal("7 7 no-task", WalkMaps.Describe(world));
        simulation.Run(16);
        Assert.Equal("23 7 no-task", WalkMaps.Describe(world));
        simulation.Run(8);
        Assert.Equal("31 31 no-task", WalkMaps.Describe(world));
        Assert.All(world.People, p => Assert.Equal((5_000L, 5_000L), (p.XCm, p.YCm)));
        Assert.Single(world.Events);
    }

    [Fact]
    public void AdultsAreCountedInCompletedYearsAtSevenOClock()
    {
        const long Eighteen = 18 * 8_760;
        // Nobody of age by a single hour, one who turns 18 at 07:00, one dead, one who is not at the camp.
        Assert.Equal("7 7 no-adult", WalkMaps.Describe(Morning(p => p with { AgeAtEntryHours = Math.Min(p.AgeAtEntryHours, Eighteen - 8) })));
        Assert.Equal([3UL], Sent(p => p with { AgeAtEntryHours = p.Id == 3 ? Eighteen - 7 : Eighteen - 8 }));
        ulong[] adults = [.. Enumerable.Range(0, 12).SelectMany(i => new[] { 4UL * (ulong)i + 1, 4UL * (ulong)i + 2 })];
        Assert.Equal(adults, Sent(p => p));
        Assert.Equal(adults[1..], Sent(p => p.Id == 1 ? p with { Life = "dead" } : p));
        Assert.Equal(adults[1..], Sent(p => p.Id == 1 ? p with { XCm = p.XCm + 10_000 } : p));

        ulong[] Sent(Func<Person, Person> change) => [.. Morning(change).Transport.Walkers.Select(w => w.PersonId)];

        // Everyone gets an order of their own, children too.
        static WorldState Morning(Func<Person, Person> change)
        {
            WorldState world = WalkMaps.Simulation(WalkMaps.Trail(48)).World;
            world = WalkMaps.Changed(world, world.People.Select(change));
            WalkMaps.With(world, WalkMaps.Once([.. Enumerable.Range(1, 48).Select(i => ((ulong)i, Camp + i))])).Run(7);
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
}

/// <summary>Full-size regions of docs/testing.md, generated once in parallel for the classes that walk on them.</summary>
public sealed class ReferenceRegions
{
    public static readonly ulong[] Seeds = [0, 7, 16, 42, 8760];

    public ReferenceRegions() => Parallel.ForEach(Seeds, seed => RegionalMaps.Of(seed));
}

/// <summary>The reference routes of docs/walking.md, walked for an hour of cutting wood. A class of its own, so that it runs beside the others.</summary>
public class WalkReferenceTests(ReferenceRegions regions) : IClassFixture<ReferenceRegions>
{
    [Theory]
    [InlineData(0, 244, 219, 243, 218, 124, 3_848)]
    [InlineData(7, 192, 55, 193, 54, 169, 3_938)]
    [InlineData(16, 198, 479, 199, 478, 133, 3_866)]
    [InlineData(42, 263, 259, 263, 258, 100, 3_800)]
    [InlineData(8760, 148, 351, 149, 347, 368, 4_336)]
    public void WayToTheNearestWoodMatchesTheReferenceWalk(ulong seed, int column, int row, int toColumn, int toRow, long outward, long trip)
    {
        Assert.NotNull(regions);
        TerrainMap map = RegionalMaps.Of(seed);
        var oracle = new WalkOracle(map);
        int camp = row * 512 + column;
        int[] expected = oracle.Route(camp, oracle.IsForest, (_, _) => false, 2_000)!;
        Assert.Equal(toRow * 512 + toColumn, expected[^1]);

        WorldSimulation simulation = WalkMaps.With(WorldState.CreateFounders(seed, map, new TerrainSettings()), ToWood(expected[^1]));
        WorldState world = simulation.World;
        Assert.Equal((column, row), (world.Settlements.Single().Column, world.Settlements.Single().Row));
        CampSearch search = CampSearch.Of(map, camp, world.Transport.Wear, world.Definitions.Catalogue.Walking);
        Assert.Equal(outward, (long)search.SecondsTo(expected[^1])!.Value);
        simulation.Run(7);
        Walker walker = Assert.Single(world.Transport.Walkers);
        Assert.Equal(expected, walker.Cells);
        Assert.Equal(expected.Zip(expected.Skip(1), (a, b) => oracle.Seconds(a, b, false)!.Value), walker.EdgeSeconds);

        simulation.Run(4);
        Assert.Equal(("done", trip), (world.Transport.Walkers[0].Stage, (long)world.Transport.Walkers[0].UsedSeconds));
        Assert.Equal(5_000, world.Transport.Walkers[0].PlannedUnits);
    }

    [Fact]
    public void SeedSevenRoutesOverItsWornPath()
    {
        // East, then north.
        int camp = 55 * 512 + 192;
        string[] edges = [$"{camp}-{camp + 1}", $"{54 * 512 + 193}-{camp + 1}"];
        WorldState world = WalkMaps.Changed(Seven(), transport: Transport.Empty with
        {
            Wear = [new Wear(54 * 512 + 193, camp + 1, 12, true, 12, true), new Wear(camp, camp + 1, 12, true, 12, true)],
        });
        WalkMaps.With(world, ToWood(54 * 512 + 193)).Run(7);
        var oracle = new WalkOracle(world.Terrain);
        Walker first = world.Transport.Walkers[0];
        int[] expected = oracle.Route(camp, oracle.IsForest, (low, high) => edges.Contains($"{low}-{high}"), 2_000)!;
        Assert.Equal(expected, first.Cells);
        Assert.Equal(expected.Zip(expected.Skip(1), (a, b) => oracle.Seconds(a, b, true)!.Value), first.EdgeSeconds);
        Assert.True(first.EdgeSeconds.Sum() < 169);
    }

    // The households choose for themselves here. At 7 the trips are planned, and at 9 people are out.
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
                Assert.NotEmpty(control.Transport.Walkers);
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
        var single = new WorldHost(WalkMaps.With(Seven(), ToWood(54 * 512 + 193)));
        var free = new WorldHost(WalkMaps.With(Seven(), ToWood(54 * 512 + 193)));
        var watched = new WorldHost(WalkMaps.With(Seven(), ToWood(54 * 512 + 193)));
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

    /// <summary>Person 1 cuts 5,000 g of wood there each day, which takes exactly an hour with a tool.</summary>
    private static SubsistenceOptions ToWood(int cell) => WalkMaps.Script(_ => [new WorkOrder(1, Activities.Wood, cell, 5_000)]);

    private static WorldState Seven() => WorldState.CreateFounders(7, RegionalMaps.Of(7), new TerrainSettings());
}
