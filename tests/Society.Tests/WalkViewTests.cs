using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Reads by area, committed views and the watch, from "Request visible people by area" in docs/walking.md.</summary>
public class WalkViewTests(ITestOutputHelper output)
{
    private const int Camp = WalkMaps.Camp;
    private static readonly BoundsCm Everything = new(long.MinValue, long.MinValue, long.MaxValue, long.MaxValue);

    [Fact]
    public void PagesCoverEveryoneOnceInOrder()
    {
        IWorldView view = Crowd(64, [.. Enumerable.Range(0, 257).Select(i => new PointCm(i * 2_000, 7))]);
        QueryPage<PersonRow> first = view.PeopleIn(Everything, 0, 256);
        QueryPage<PersonRow> second = view.PeopleIn(Everything, first.Next!.Value, 256);
        Assert.Equal(Enumerable.Range(1, 256).Select(i => (ulong)i), first.Rows.Select(p => p.Id));
        Assert.Equal((256UL, 257UL, null), (first.Next!.Value, second.Rows.Single().Id, second.Next));
        Assert.Equal(new PersonRow(257, 1, 512_000, 7, "at-camp"), second.Rows.Single());

        // An exact fit has no next page, and a cursor is a position in the ID order and not an existing row.
        Assert.Null(view.PeopleIn(Everything, 1, 256).Next);
        Assert.Empty(view.PeopleIn(Everything, 257, 256).Rows);
        Assert.Empty(view.PeopleIn(Everything, ulong.MaxValue, 1).Rows);
        var ids = new List<ulong>();
        ulong? cursor = 0;
        for (int pages = 1; cursor is { } after; pages++)
        {
            QueryPage<PersonRow> page = view.PeopleIn(Everything, after, 10);
            ids.AddRange(page.Rows.Select(p => p.Id));
            cursor = page.Next;
            Assert.Equal((pages == 26 ? 7 : 10, pages == 26), (page.Rows.Count, cursor is null));
        }

        Assert.Equal(Enumerable.Range(1, 257).Select(i => (ulong)i), ids);
        foreach (int limit in new[] { -1, 0, 257 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => view.PeopleIn(Everything, 0, limit));
            Assert.Throws<ArgumentOutOfRangeException>(() => view.WalksThrough(Everything, 0, limit));
        }
    }

    [Fact]
    public void BoundsAreHalfOpenAndClipped()
    {
        // Four corners of a 10 m square, its middle, the far corner of the map and the first centimetre of it.
        IWorldView view = Crowd(40, [
            new(200_000, 200_000), new(201_000, 200_000), new(200_000, 201_000), new(201_000, 201_000), new(200_500, 200_500),
            new(399_999, 399_999), new(0, 0)]);
        Assert.Equal([1UL, 5], Ids(new BoundsCm(200_000, 200_000, 201_000, 201_000)));
        Assert.Equal([1UL, 2, 3, 4, 5], Ids(new BoundsCm(200_000, 200_000, 201_001, 201_001)));
        Assert.Equal([2UL, 4], Ids(new BoundsCm(201_000, 200_000, 202_000, 202_000)));
        Assert.Equal([5UL], Ids(new BoundsCm(200_001, 200_001, 201_000, 201_000)));
        Assert.Equal([6UL], Ids(new BoundsCm(399_999, 399_999, long.MaxValue, long.MaxValue)));
        Assert.Equal([7UL], Ids(new BoundsCm(-5, long.MinValue, 1, 1)));
        // Outside the map, without width or height, and turned round.
        Assert.Empty(Ids(new BoundsCm(400_000, 0, 500_000, 400_000)));
        Assert.Empty(Ids(new BoundsCm(-10, -10, 0, 0)));
        Assert.Empty(Ids(new BoundsCm(200_000, 200_000, 200_000, 201_000)));
        Assert.Empty(Ids(new BoundsCm(201_000, 201_000, 200_000, 200_000)));
        // The camp stands at (5,000, 5,000).
        Assert.Equal(new CampRow(1, 0, 0, 5_000, 5_000, 7), Assert.Single(view.CampsIn(new BoundsCm(5_000, 5_000, 5_001, 5_001))));
        Assert.Empty(view.CampsIn(new BoundsCm(0, 0, 5_000, 10_000)));
        Assert.Empty(view.CampsIn(new BoundsCm(0, 5_001, 10_000, 10_000)));

        ulong[] Ids(BoundsCm bounds) => [.. view.PeopleIn(bounds, 0, 256).Rows.Select(p => p.Id)];
    }

    [Fact]
    public void WalkerIsSeenWhereTheyOnlyPassedThrough()
    {
        // In one hour the walker goes from cell 2 to cell 52, along y = 5,000.
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(60), WalkMaps.Once((1, Camp + 60))));
        Steps(host, 8);
        IWorldView view = host.Current;
        BoundsCm middle = BoundsCm.OfCells(20, 0, 22, 1);
        Assert.Empty(view.PeopleIn(middle, 0, 256).Rows);
        WalkRow walk = Assert.Single(view.WalksThrough(middle, 0, 256).Rows);
        Assert.Equal((1UL, 51, 0, 3_600), (walk.Id, walk.Waypoints.Length, walk.Waypoints[0].Second, walk.Waypoints[^1].Second));
        Assert.Equal(new TimedWaypoint(18 * 72, 205_000, 5_000), walk.Waypoints[18]);

        // The line lies on the top edge, just above it, and just below the bottom edge. Ends count like any other point.
        Assert.Single(view.WalksThrough(new BoundsCm(203_000, 5_000, 203_001, 5_001), 0, 1).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(203_000, 5_001, 203_001, 6_000), 0, 1).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(203_000, 4_000, 203_001, 5_000), 0, 1).Rows);
        Assert.Single(view.WalksThrough(new BoundsCm(525_000, 0, 530_000, 10_000), 0, 1).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(525_001, 0, 530_000, 10_000), 0, 1).Rows);
        Assert.Single(view.WalksThrough(new BoundsCm(0, 0, 25_001, 10_000), 0, 1).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(0, 0, 25_000, 10_000), 0, 1).Rows);
        Assert.Empty(view.WalksThrough(middle, 1, 256).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(210_000, 0, 200_000, 10_000), 0, 1).Rows);

        // The worn ground under the walk answers to the same bounds.
        Assert.Equal([(19, 20), (20, 21), (21, 22)], view.WearIn(middle).Select(w => (w.LowCell, w.HighCell)));
        Assert.All(view.WearIn(middle), w => Assert.Equal((1, false), (w.Passes, w.IsPath)));
    }

    [Fact]
    public void DiagonalWalkMissesTheCornerItsBoxCovers()
    {
        // Straight from (5,000, 5,000) to (395,000, 395,000). Its bounding box holds every cell.
        IWorldView view = Moved(40, [(1, new PointCm(5_000, 5_000), new PointCm(395_000, 395_000))]);
        Assert.Empty(view.WalksThrough(BoundsCm.OfCells(20, 0, 40, 20), 0, 256).Rows);
        Assert.Empty(view.WalksThrough(new BoundsCm(200_001, 199_000, 201_000, 200_001), 0, 256).Rows);
        Assert.Single(view.WalksThrough(new BoundsCm(200_000, 199_000, 201_000, 200_001), 0, 256).Rows);
        Assert.Single(view.WalksThrough(BoundsCm.OfCells(39, 39, 40, 40), 0, 256).Rows);
    }

    [Fact]
    public void WalksPageAcross257MovingPeople()
    {
        IWorldView view = Moved(64, [.. Enumerable.Range(1, 257).Select(i => ((ulong)i, new PointCm(0, i), new PointCm(639_999, i)))]);
        BoundsCm strip = BoundsCm.OfCells(30, 0, 31, 1);
        QueryPage<WalkRow> first = view.WalksThrough(strip, 0, 256);
        Assert.Equal(Enumerable.Range(1, 256).Select(i => (ulong)i), first.Rows.Select(w => w.Id));
        QueryPage<WalkRow> second = view.WalksThrough(strip, first.Next!.Value, 256);
        Assert.Equal((257UL, null), (second.Rows.Single().Id, second.Next));
        Assert.Empty(view.PeopleIn(strip, 0, 256).Rows);
    }

    [Fact]
    public void OldViewsStayAsTheyWere()
    {
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(1)));
        var held = new List<(IWorldView View, string Seen)>();
        for (int i = 0; i < 48; i++)
        {
            held.Add((host.Current, Seen(host.Current)));
            Assert.True(host.TryStep());
        }

        Assert.All(held, h => Assert.Equal(h.Seen, Seen(h.View)));
        // The comparison would mean little if nothing had moved.
        Assert.True(held.Select(h => h.Seen[h.Seen.IndexOf(' ')..]).Distinct().Count() > 6);

        static string Seen(IWorldView view)
        {
            view.TryPerson(1, out PersonView? person);
            return $"{view.Tick} {view.Dispatch.Tick} {view.Dispatch.Outcome} {string.Join(",", view.Dispatch.WalkerIds)} "
                + string.Join(";", view.PeopleIn(Everything, 0, 256).Rows) + string.Join(";", view.WearIn(Everything))
                + string.Join(";", view.WalksThrough(Everything, 0, 256).Rows.Select(w => w.Id + ":" + string.Join(",", w.Waypoints)))
                + string.Join(";", view.CampsIn(Everything)) + person!.Stage + person.Walk?.UsedSeconds + string.Join(",", person.LastHour);
        }
    }

    [Fact]
    public void PersonShowsTheTripAndItsBudget()
    {
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once((1, Camp + 50), (2, Camp + 1))));
        Steps(host, 7);
        Assert.Equal((7UL, "assigned"), (host.Current.Dispatch.Tick!.Value, host.Current.Dispatch.Outcome));
        Assert.Equal([1UL, 2], host.Current.Dispatch.WalkerIds);
        Assert.Equal(("outbound", 0), (Person(2).Stage, Person(2).LastHour.Length));
        Assert.Equal(("at-camp", null), (Person(3).Stage, Person(3).Walk));
        Assert.False(host.Current.TryPerson(49, out PersonView? nobody));
        Assert.Null(nobody);

        Steps(host, 1);
        PersonView person = Person(1);
        WalkView walk = person.Walk!;
        Assert.Equal(("outbound", 518_750L, 5_000L), (person.Stage, person.Person.XCm, person.Person.YCm));
        Assert.Equal((Camp, 0), (person.Camp.Column, person.Camp.Row));
        Assert.Equal((52, 0, 7UL), (walk.DestinationColumn, walk.DestinationRow, walk.DepartTick));
        Assert.Equal((3_720L, 3_600L, 11_040L), (walk.OutwardSeconds, walk.WorkSeconds, walk.TripSeconds));
        Assert.Equal((3_600L, 0L, 3_600L, 7_440L, 28_800L), (walk.TravelledSeconds, walk.WorkedSeconds, walk.UsedSeconds, walk.LeftSeconds, walk.DailySeconds));
        Assert.Equal(51, walk.Route.Length);
        Assert.Equal((Activities.Forage, 432L, 0L, false, Stock.Empty), (walk.Activity, walk.PlannedUnits, walk.DoneUnits, walk.Tool, walk.Cargo));
        // From here to the destination, then all the way back.
        Assert.Equal([new(518_750, 5_000), new(525_000, 5_000), new(515_000, 5_000)], walk.Remaining.Take(3));
        Assert.Equal((52, new PointCm(25_000, 5_000)), (walk.Remaining.Length, walk.Remaining[^1]));

        // Those away still belong to the camp.
        CampRow camp = Assert.Single(host.Current.CampsIn(Everything));
        Assert.Equal((1UL, 25_000L, 5_000L, 48), (camp.Id, camp.XCm, camp.YCm, camp.Residents));
        Assert.Equal("outbound", host.Current.PeopleIn(BoundsCm.OfCells(51, 0, 52, 1), 0, 1).Rows.Single().Stage);

        Steps(host, 1);
        Assert.Equal((3_720L, 3_480L, "work"), (Person(1).Walk!.TravelledSeconds, Person(1).Walk!.WorkedSeconds, Person(1).Stage));
        // 3,480 of 3,600 s give 417.6 g, and only whole grams are in the basket.
        Assert.Equal((417L, 417L), (Person(1).Walk!.DoneUnits, Person(1).Walk!.Cargo.ForagedFood));
        Steps(host, 2);
        Assert.Equal((432L, Stock.Empty), (Person(1).Walk!.DoneUnits, Person(1).Walk!.Cargo));
        Assert.Equal(("done", 0, 0L), (Person(1).Stage, Person(1).Walk!.Remaining.Length, Person(1).Walk!.LeftSeconds));
        Steps(host, 1);
        Assert.Empty(Person(1).LastHour);

        PersonView Person(ulong id)
        {
            Assert.True(host.Current.TryPerson(id, out PersonView? found));
            return found;
        }
    }

    [Fact]
    public void LoadedWorldRemembersPlacesButNotTheLastWalk()
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once((1, Camp + 50)));
        var live = new WorldHost(simulation);
        Steps(live, 8);
        Assert.Single(live.Current.WalksThrough(Everything, 0, 256).Rows);

        IWorldView loaded = new WorldHost(WorldSimulation.CreateStandard(SaveFiles.RoundTrip(simulation.World))).Current;
        Assert.Empty(loaded.WalksThrough(Everything, 0, 256).Rows);
        Assert.True(loaded.TryPerson(1, out PersonView? person));
        Assert.Empty(person.LastHour);
        Assert.Equal(live.Current.PeopleIn(Everything, 0, 256).Rows, loaded.PeopleIn(Everything, 0, 256).Rows);
        Assert.Equal(live.Current.WearIn(Everything), loaded.WearIn(Everything));
        Assert.Equal(live.Current.Dispatch.WalkerIds, loaded.Dispatch.WalkerIds);
    }

    [Fact]
    public void DistantPeopleCostALocalReadNothing()
    {
        // A viewport of 32 × 32 cells holds 256 residents, 200 of whom move. Others live or move at least 64 cells away.
        BoundsCm here = BoundsCm.OfCells(0, 0, 32, 32);
        (long[] People, long[] Walks)[] measured = [.. new[] { 0, 1_000, 10_000 }.Select(distant =>
        {
            var people = new List<(ulong Id, PointCm From, PointCm To)>();
            for (int i = 0; i < 256 + distant; i++)
            {
                bool local = i < 256;
                int column = local ? i % 16 * 2 : 96 + (i - 256) % 400;
                int row = local ? i / 16 * 2 : 96 + (i - 256) / 400 * 16;
                PointCm home = PointCm.CentreOf(column, row);
                people.Add(((ulong)i + 1, home, local && i % 32 >= 25 ? home : home with { XCm = home.XCm + 4_000 }));
            }

            IWorldView view = Moved(512, people);
            (QueryPage<PersonRow> Page, long Bytes) near = Measure(() => view.PeopleIn(here, 0, 256));
            (QueryPage<WalkRow> Page, long Bytes) moving = Measure(() => view.WalksThrough(here, 0, 256));
            Assert.Equal((256, 200), (near.Page.Rows.Count, moving.Page.Rows.Count));
            output.WriteLine($"{distant} distant: people visited={near.Page.BucketsVisited} examined={near.Page.CandidatesExamined} bytes={near.Bytes}, "
                + $"walks visited={moving.Page.BucketsVisited} examined={moving.Page.CandidatesExamined} bytes={moving.Bytes}");
            return (new[] { near.Page.BucketsVisited, near.Page.CandidatesExamined, near.Bytes },
                new[] { moving.Page.BucketsVisited, moving.Page.CandidatesExamined, moving.Bytes });
        })];

        Assert.All(measured, m =>
        {
            Assert.Equal(measured[0].People[..2], m.People[..2]);
            Assert.Equal(measured[0].Walks[..2], m.Walks[..2]);
            // The same allocations within a hundredth, where a scan of the distant people would cost far more.
            Assert.InRange(m.People[2], 0, measured[0].People[2] * 101 / 100);
            Assert.InRange(m.Walks[2], 0, measured[0].Walks[2] * 101 / 100);
        });
        Assert.InRange(measured[0].People[1], 256, 512);

        static (T, long) Measure<T>(Func<T> read)
        {
            read();
            long before = GC.GetAllocatedBytesForCurrentThread();
            T page = read();
            return (page, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }

    [Fact]
    public void WatchStopsAPausedStepAndARunningFrame()
    {
        // Person 1 walks for four hours. Person 2 works close by for most of the day.
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Script(_ =>
            [.. WalkMaps.Errands((1, Camp + 50)), new WorkOrder(2, Activities.Forage, Camp + 1, long.MaxValue)])));
        Steps(host, 8);
        host.Watch(2);
        Assert.Equal((2UL, null), (host.Watching, host.Stop));
        Steps(host, 6);
        Assert.Equal((14UL, 2UL, null), (host.Current.Tick, host.Watching, host.Stop));
        // 72 s out and 28,650 s of work end in the eighth hour.
        Assert.True(host.TryStep());
        Assert.Equal((15UL, 2UL), (host.Stop!.Tick, host.Stop.Walk.Id));
        Assert.Null(host.Watching);
        Assert.True(host.IsPaused);
        Assert.True(host.TryStep());
        Assert.Null(host.Stop);

        // Anyone: the first mover.
        WorldHost any = Morning();
        any.Watch(0);
        any.SetPaused(false);
        Assert.Equal(2, any.AdvanceFrame(TimeSpan.FromSeconds(9)));
        Assert.Equal((8UL, 1UL, true), (any.Current.Tick, any.Stop!.Walk.Id, any.IsPaused));
        Assert.Equal(0, any.AdvanceFrame(TimeSpan.FromSeconds(9)));
    }

    [Fact]
    public void WatchEndsWithoutAWalk()
    {
        // Cancelled by the player.
        WorldHost cancelled = Morning();
        cancelled.Watch(1);
        cancelled.CancelWatch();
        Assert.Null(cancelled.Watching);
        cancelled.SetPaused(false);
        Assert.Equal(4, cancelled.AdvanceFrame(TimeSpan.FromSeconds(5.5)));
        Assert.Null(cancelled.Stop);

        // Person 3 stays home today, so the dispatch at 07:00 ends the watch and the frame goes on.
        WorldHost child = Morning();
        child.Watch(3);
        child.SetPaused(false);
        Assert.Equal(4, child.AdvanceFrame(TimeSpan.FromSeconds(5.5)));
        Assert.Equal((null, null), (child.Watching, child.Stop));

        // Nobody goes at all. Until 07:00 the watch waits.
        foreach (ulong id in new ulong[] { 0, 1 })
        {
            var stuck = new WorldHost(WalkMaps.Simulation(WalkMaps.CutOff));
            stuck.Watch(id);
            Steps(stuck, 6);
            Assert.Equal(id, stuck.Watching);
            Steps(stuck, 1);
            Assert.Equal((null, null), (stuck.Watching, stuck.Stop));
        }
    }

    [Fact]
    public void WatchIsNeverSavedAndChangesNothing()
    {
        using var folder = new TemporaryFolder();
        WorldHost watched = Morning();
        WorldHost plain = Morning();
        watched.Watch(2);
        Steps(watched, 1);
        Steps(plain, 1);
        Assert.Equal(2UL, watched.Watching);
        watched.Save(new SaveSlot(folder.File("watched.society")));
        plain.Save(new SaveSlot(folder.File("plain.society")));
        Assert.Equal(File.ReadAllBytes(folder.File("plain.society")), File.ReadAllBytes(folder.File("watched.society")));

        var loaded = new WorldHost(new SaveSlot(folder.File("watched.society")).Resume());
        Assert.Equal((null, null), (loaded.Watching, loaded.Stop));
        Steps(loaded, 3);
        Steps(watched, 3);
        Steps(plain, 3);
        Assert.Null(loaded.Stop);
        Assert.Equal((plain.Digest().Root, plain.Digest().Root), (watched.Digest().Root, loaded.Digest().Root));
    }

    [Fact]
    public void WaypointsKeepTheTimesOfTheWalk()
    {
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(1)));
        Steps(host, 8);
        Assert.Equal([new(0, 25_000, 5_000), new(133, 15_000, 5_000), new(314, 5_000, 5_000), new(3_600, 5_000, 5_000)], Way());
        Steps(host, 1);
        // Still at the wood for the last 314 s of the work.
        Assert.Equal(
            [new(0, 5_000, 5_000), new(314, 5_000, 5_000), new(495, 15_000, 5_000), new(628, 25_000, 5_000), new(3_600, 25_000, 5_000)], Way());

        ImmutableArray<TimedWaypoint> Way()
        {
            Assert.True(host.Current.TryPerson(1, out PersonView? person));
            return person.LastHour;
        }
    }

    /// <summary>A paused host at tick 6 of a day when person 1 goes west and person 2 goes east.</summary>
    private static WorldHost Morning()
    {
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(1)));
        Steps(host, 6);
        return host;
    }

    private static void Steps(WorldHost host, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Assert.True(host.TryStep());
        }
    }

    /// <summary>A view of one household, with person i + 1 at position i.</summary>
    private static IWorldView Crowd(int side, IReadOnlyList<PointCm> positions) =>
        new WorldHost(new WorldSimulation(CrowdWorld(side, positions))).Current;

    /// <summary>A view after an hour in which each person went straight from one place to another, or stayed.</summary>
    private static IWorldView Moved(int side, IReadOnlyList<(ulong Id, PointCm From, PointCm To)> people)
    {
        WorldState world = CrowdWorld(side, [.. people.Select(p => p.From)]);
        var move = new RecordingSystem(StepPhase.MovementAndWork, "move", context => context.Move(
            context.Transport,
            [.. context.People.Zip(people, (person, p) => person with { XCm = p.To.XCm, YCm = p.To.YCm })],
            [.. people.Where(p => p.From != p.To).Select(p => new WalkRow(
                p.Id, [new TimedWaypoint(0, p.From.XCm, p.From.YCm), new TimedWaypoint(3_600, p.To.XCm, p.To.YCm)]))]));
        var host = new WorldHost(new WorldSimulation(world, [move]));
        Assert.True(host.TryStep());
        return host.Current;
    }

    private static WorldState CrowdWorld(int side, IReadOnlyList<PointCm> positions) => WorldState.Restore(
        42, null, TerrainMap.CreateFlat(side, side), 0, 0, [], [], [], [], [new Settlement(1, 0, 0, 0)],
        [new Household(1, 1, Stock.Empty)],
        [.. positions.Select((at, i) => new Person(
            (ulong)i + 1, 1, "female", "alive", 200_000, 0, null, null, null, null, 1_000_000, at.XCm, at.YCm))],
        Transport.Empty, WorldEnvironment.Start(new Weather(0, 100)), Definitions.Standard);
}
