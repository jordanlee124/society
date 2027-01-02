using System.Diagnostics.CodeAnalysis;
using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class WalkPresentationTests
{
    /// <summary>East for 40 s, north for 50 s, then waiting for the rest of the hour.</summary>
    private static readonly TimedWaypoint[] Bend =
        [new(0, 5_000, 15_000), new(40, 15_000, 15_000), new(90, 15_000, 5_000), new(3_600, 15_000, 5_000)];

    /// <summary>Waits, reaches a bridge half-way along an edge, is held there, goes on and then waits again.</summary>
    private static readonly TimedWaypoint[] Cart =
        [new(0, 0, 0), new(1_000, 0, 0), new(1_060, 6_000, 0), new(1_180, 6_000, 0), new(1_240, 12_000, 0), new(3_600, 12_000, 0)];

    [Theory]
    [InlineData(0, 5_000, 15_000, true)]
    [InlineData(20, 10_000, 15_000, true)]
    [InlineData(40, 15_000, 15_000, true)] // The corner itself, never cut.
    [InlineData(65, 15_000, 10_000, true)]
    [InlineData(90, 15_000, 5_000, false)]
    [InlineData(2_000, 15_000, 5_000, false)]
    [InlineData(3_600, 15_000, 5_000, false)]
    [InlineData(9_999, 15_000, 5_000, false)] // Never goes on past the hour.
    [InlineData(-1, 5_000, 15_000, false)]
    public void AWalkFollowsItsBendAndThenWaits(double second, double x, double y, bool isMoving) =>
        Assert.Equal(new WalkSample(x, y, isMoving), WalkTrack.At(Bend, second));

    [Theory]
    [InlineData(500, 0, false)]
    [InlineData(1_030, 3_000, true)]
    [InlineData(1_060, 6_000, false)]
    [InlineData(1_179, 6_000, false)]
    [InlineData(1_210, 9_000, true)]
    public void ACartHaltsAtABridge(double second, double x, bool isMoving) =>
        Assert.Equal(new WalkSample(x, 0, isMoving), WalkTrack.At(Cart, second));

    [Fact]
    public void AReplayTrimsOnlyTheWaitsAtBothEnds()
    {
        var replay = new WalkReplay(new WatchStop(8, new WalkRow(1, [.. Cart])));
        Assert.Equal((1_000, new WalkSample(0, 0, true)), (replay.Second, replay.Position));

        // 240 recorded seconds take six, so a quarter of the recording takes a quarter of the replay.
        replay.Advance(1.5);
        Assert.Equal((1_060, new WalkSample(6_000, 0, false)), (replay.Second, replay.Position));
        replay.Advance(2.25);
        Assert.Equal((1_150, new WalkSample(6_000, 0, false)), (replay.Second, replay.Position));
        replay.Advance(1.5);
        Assert.Equal((1_210, new WalkSample(9_000, 0, true)), (replay.Second, replay.Position));
        Assert.False(replay.IsOver);

        replay.Advance(60);
        Assert.Equal((true, 1_240, new WalkSample(12_000, 0, false)), (replay.IsOver, replay.Second, replay.Position));
    }

    [Fact]
    public void AReplayPassesThroughTheCorner()
    {
        var replay = new WalkReplay(new WatchStop(8, new WalkRow(1, [.. Bend])));
        replay.Advance(WalkReplay.DurationSeconds * 40 / 90);

        Assert.Equal(15_000, replay.Position.XCm, 6);
        Assert.Equal(15_000, replay.Position.YCm, 6);
    }

    [Fact]
    public void AnHourWithoutMovementHasNoReplay()
    {
        TimedWaypoint[] still = [new(0, 5, 5), new(3_600, 5, 5)];

        Assert.Null(WalkTrack.MovingPart(still));
        Assert.Throws<ArgumentException>(() => new WalkReplay(new WatchStop(8, new WalkRow(1, [.. still]))));
    }

    [Fact]
    public void TheIntervalFollowsTheHostAndCommittedPositionsShowWhilePaused()
    {
        var clock = new IntervalClock();
        clock.Reset(7);
        clock.Sample(0.5, 7, true);
        Assert.Null(clock.Fraction);

        // After resuming nobody jumps back to the start of an hour that was already shown.
        clock.Sample(0.75, 7, false);
        Assert.Null(clock.Fraction);
        clock.Sample(0.5, 8, false);
        Assert.Equal(0.25, clock.Fraction);
        clock.Sample(0.5, 8, false);
        Assert.Equal(0.75, clock.Fraction);

        // The host has not stepped although it is time. The picture waits at the end of the hour.
        clock.Sample(2, 8, false);
        Assert.Equal(1, clock.Fraction);

        clock.Sample(0, 9, true);
        Assert.Null(clock.Fraction);
    }

    [Fact]
    public void TheIntervalMatchesTheHostThroughCatchUpAndLostTime()
    {
        IWorldHost host = WorldFixtures.CreateTiny();
        host.SetPaused(false);
        var clock = new IntervalClock();
        clock.Reset(0);

        // Four ticks leave 1.5 seconds outstanding, then one tick leaves half a second.
        Assert.Equal(4, host.AdvanceFrame(TimeSpan.FromSeconds(5.5)));
        clock.Sample(5.5, host.Current.Tick, host.IsPaused);
        Assert.Equal(1, clock.Fraction);
        Assert.Equal(1, host.AdvanceFrame(TimeSpan.Zero));
        clock.Sample(0, host.Current.Tick, host.IsPaused);
        Assert.Equal(0, clock.Fraction!.Value, 9);

        // The main scene hides the time that a save took from the host. The next tick puts the clock right.
        host.AdvanceFrame(TimeSpan.Zero);
        clock.Sample(0.3, host.Current.Tick, host.IsPaused);
        Assert.Equal(1, host.AdvanceFrame(TimeSpan.FromSeconds(0.6)));
        clock.Sample(0.6, host.Current.Tick, host.IsPaused);
        Assert.InRange(clock.Fraction!.Value, 0, 0.6);
    }

    [Fact]
    public void APickTakesTheNearestHitThenTheLowestId()
    {
        HitBox[] boxes = [new(9, 10, 10, 20, 20), new(4, 30, 10, 30, 20), new(3, 10, 10, 20, 20)];

        Assert.Equal(3UL, Picking.Nearest(boxes, 11, 10));
        Assert.Equal(3UL, Picking.Nearest(boxes, 19, 10)); // Inside 4 as well, but nearer to 3.
        Assert.Equal(4UL, Picking.Nearest(boxes, 45, 10));
        Assert.Null(Picking.Nearest(boxes, 46, 10));
        Assert.Null(Picking.Nearest([], 0, 0));
    }

    [Fact]
    public void TheFittedMapReadsCampsOnlyAndAFrameReadsNothing()
    {
        IWorldView view = Camp();
        var scene = new LocalScene();
        BoundsCm all = BoundsCm.OfCells(0, 0, view.WidthCells, view.HeightCells);

        Assert.True(scene.Update(view, all, false));
        Assert.Equal(48, Assert.Single(scene.Camps).Residents);
        Assert.Empty(scene.Figures(null, null));
        Assert.False(scene.Update(view, all, false));
        Assert.Equal(1, scene.Reads);

        Assert.True(scene.Update(view, all, true));
        Assert.True(scene.Update(view, BoundsCm.OfCells(0, 0, 1, 1), true));
        Assert.Equal(3, scene.Reads);
    }

    [Fact]
    public void PeopleStandingTogetherAreOneFigureAndAWalkerLeavesIt()
    {
        WorldHost host = CampHost();
        var scene = new LocalScene();
        scene.Update(host.Current, All(host.Current), true);
        Figure group = Assert.Single(scene.Figures(null, null));
        Assert.Equal(Enumerable.Range(1, 48).Select(id => (ulong)id), group.Ids);
        Assert.Equal(scene.Camps[0].Id, group.CampId);

        host.Watch(1);
        while (host.Stop is null)
        {
            Assert.True(host.Current.Tick < 24);
            host.TryStep();
        }

        scene.Update(host.Current, All(host.Current), true);
        Assert.True(scene.HasWalks);
        Figure walker = Assert.Single(scene.Figures(0.005, null), f => f.IsMoving);
        Assert.Equal([1UL], walker.Ids);
        Assert.Equal(WalkTrack.At(host.Stop.Walk.Waypoints, 18), new WalkSample(walker.XCm, walker.YCm, true));

        // A replay moves that person only, and leaving it restores the committed position.
        var replay = new WalkReplay(host.Stop);
        replay.Advance(0.1);
        Assert.Equal(replay.Position.XCm, Assert.Single(scene.Figures(null, replay), f => f.IsMoving).XCm);
        Assert.True(host.Current.TryPerson(1, out PersonView? person));
        Figure arrived = scene.Figures(null, null).Single(f => f.Ids[0] == 1);
        Assert.Equal((person.Person.XCm, person.Person.YCm, false), (arrived.XCm, arrived.YCm, arrived.IsMoving));
        Assert.Equal(48, scene.Figures(null, null).Sum(f => f.Ids.Count));

        scene.Clear();
        Assert.Empty(scene.Figures(0.5, null));
        Assert.Empty(scene.Camps);
    }

    [Fact]
    public void InspectorsExplainTheTripAndTheDay()
    {
        // The wording belongs to the client. What has to be there are the people, the places and the times.
        WorldHost host = CampHost();
        CampRow camp = host.Current.CampsIn(All(host.Current))[0];
        InspectorText early = WalkReadout.Describe(host.Current, camp);
        Assert.Contains("07:00", early.Sentence);
        Assert.DoesNotContain(early.Links, l => l.Kind == LinkKind.Person);
        Assert.True(host.Current.TryPerson(3, out PersonView? child));
        Assert.Contains("no trip", WalkReadout.Describe(child, 0).Sentence);

        while (host.Current.Tick < 8)
        {
            host.TryStep();
        }

        InspectorText sent = WalkReadout.Describe(host.Current, camp);
        Assert.NotEqual(early.Sentence, sent.Sentence);
        // The camp leads to its households, and a household to its people.
        Assert.Equal(host.Current.Founding!.Households.Select(h => h.Id), sent.Links.Where(l => l.Kind == LinkKind.Household).Select(l => l.Id));
        Assert.True(host.Current.TryHousehold(1, out HouseholdView? home));
        Assert.Equal(home.Members, HouseholdReadout.Describe(host.Current, home).Links.Where(l => l.Kind == LinkKind.Person).Select(l => l.Id));

        Assert.True(host.Current.TryPerson(1, out PersonView? person));
        WalkView walk = person.Walk!;
        InspectorText text = WalkReadout.Describe(person, 8);
        Assert.Equal("Person 1", text.Title);
        string[] values = [.. text.Rows.Select(row => row.Value)];
        Assert.Contains("07:00", values);
        Assert.Contains(WalkReadout.Duration(walk.OutwardSeconds), values);
        Assert.Contains("1 h", values);
        Assert.Contains(WalkReadout.Duration(walk.LeftSeconds), values);
        Assert.DoesNotContain(WalkReadout.Wear(host.Current, 2, 0), r => r.Value.Contains("path"));
        Assert.Contains(("Worn to 1, 0", "1 pass"), WalkReadout.Wear(host.Current, 2, 0));
    }

    [Fact]
    public void ACampExplainsWhyNobodyWent()
    {
        string[] sentences = [.. new[] { WalkOutcomes.NoAdult, WalkOutcomes.NoTask }.Select(outcome =>
        {
            var view = new StubView([], []) { Dispatch = new DispatchView(7, outcome, []) };
            InspectorText text = WalkReadout.Describe(view, new CampRow(1, 0, 0, 5_000, 5_000, 4));
            Assert.DoesNotContain(text.Links, l => l.Kind == LinkKind.Person);
            return text.Sentence;
        })];
        Assert.All(sentences, Assert.NotEmpty);
        Assert.NotEqual(sentences[0], sentences[1]);
    }

    [Fact]
    public void EveryPageIsReadFromOneViewAndRowsMergeById()
    {
        // 300 people in a row, the last of whom walked, and person 301, who passed through and ended the hour elsewhere.
        WalkRow[] walks = [.. new ulong[] { 300, 301 }.Select(id =>
            new WalkRow(id, [new(0, 1_000, 1_000), new(1_800, 2_000, 1_000), new(3_600, 99_000, 1_000)]))];
        var view = new StubView(
            [.. Enumerable.Range(1, 300).Select(id => new PersonRow((ulong)id, 1, id, 7, WalkStages.AtCamp))], walks);
        var scene = new LocalScene();

        Assert.True(scene.Update(view, new BoundsCm(0, 0, 10_000, 10_000), true));
        Assert.Equal([0UL, 256UL, 0UL], view.Cursors);
        Assert.Equal(300, scene.Figures(null, null).Count);
        IReadOnlyList<Figure> moving = [.. scene.Figures(0.25, null).Where(f => f.IsMoving)];
        Assert.Equal([300UL, 301UL], moving.Select(f => f.Ids[0]));
        Assert.All(moving, f => Assert.Equal(1_500, f.XCm));
        Assert.Equal(301, scene.Figures(0.25, null).Count);
        Assert.Equal(3, view.Cursors.Count);
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(169, "2 min 49 s")]
    [InlineData(3_600, "1 h")]
    [InlineData(3_938, "1 h 5 min 38 s")]
    [InlineData(28_800, "8 h")]
    public void DurationsAreExact(long seconds, string expected) => Assert.Equal(expected, WalkReadout.Duration(seconds));

    [Fact]
    public void LocalZoomStartsAt12PixelsAndAboveTheFittedMap()
    {
        var camera = new MapCamera(512, 512);
        camera.Resize(900, 600);
        camera.LookAt(100.5, 50.5, 11.9);
        Assert.False(camera.IsLocal);
        camera.LookAt(100.5, 50.5, 12);
        Assert.True(camera.IsLocal);
        (double x, double y) = camera.CellToScreen(100.5, 50.5);
        Assert.Equal((450, 300), (Math.Round(x, 6), Math.Round(y, 6)));

        var small = new MapCamera(2, 2);
        small.Resize(900, 600);
        Assert.False(small.IsLocal);
        small.ZoomAt(1, 1, 1.1);
        Assert.True(small.IsLocal);
    }

    private static BoundsCm All(IWorldView view) => BoundsCm.OfCells(0, 0, view.WidthCells, view.HeightCells);

    private static IWorldView Camp() => CampHost().Current;

    private static WorldHost CampHost() => new(WalkMaps.Simulation(FoundingMaps.SmallRiver, WalkMaps.Once((1, 2))));

    /// <summary>Fixed rows, and a record of the pages asked for.</summary>
    private sealed class StubView(PersonRow[] people, WalkRow[] walks) : IWorldView
    {
        public List<ulong> Cursors { get; } = [];

        public ulong Tick => 8;

        public int WidthCells => 10;

        public int HeightCells => 1;

        public ulong TerrainRevision => 0;

        public IReadOnlyList<RiverSegment> Rivers => [];

        public FoundingView? Founding => null;

        public DispatchView Dispatch { get; init; } = new(null, WalkOutcomes.Pending, []);

        public bool TryCell(int column, int row, out CellView value)
        {
            value = default;
            return false;
        }

        public bool TryCellAtCm(long xCm, long yCm, out int column, out int row) => throw new NotSupportedException();

        public QueryPage<PersonRow> PeopleIn(BoundsCm bounds, ulong afterId, int limit) => Page(people, p => p.Id, afterId, limit);

        public QueryPage<WalkRow> WalksThrough(BoundsCm bounds, ulong afterId, int limit) => Page(walks, w => w.Id, afterId, limit);

        public bool TryPerson(ulong id, [NotNullWhen(true)] out PersonView? person) => throw new NotSupportedException();

        public IReadOnlyList<CampRow> CampsIn(BoundsCm bounds) => [];

        public IReadOnlyList<WearRow> WearIn(BoundsCm bounds) => [];

        public WeatherView Weather => new(Season.Winter, 0, 100, -80, 25);

        public bool TryHousehold(ulong id, [NotNullWhen(true)] out HouseholdView? household)
        {
            household = null;
            return false;
        }

        public QueryPage<HouseholdView> HouseholdsOf(ulong settlementId, ulong afterId, int limit) => new([], null, 0, 0);

        public bool TrySite(int column, int row, [NotNullWhen(true)] out SiteStockView? site)
        {
            site = null;
            return false;
        }

        public IReadOnlyList<FieldView> FieldsIn(BoundsCm bounds) => [];

        public IReadOnlyList<HistoryEvent> RecentEvents(int limit) => [];

        private QueryPage<T> Page<T>(T[] all, Func<T, ulong> id, ulong afterId, int limit)
        {
            Cursors.Add(afterId);
            T[] left = [.. all.Where(row => id(row) > afterId)];
            T[] rows = [.. left.Take(limit)];
            return new QueryPage<T>(rows, left.Length > limit ? id(rows[^1]) : null, 0, 0);
        }
    }
}
