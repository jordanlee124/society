using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class WorldHostTests
{
    [Fact]
    public void FixtureHasTheFourPublishedCellsAndOneRiver()
    {
        IWorldView view = WorldFixtures.CreateTiny().Current;

        Assert.Equal((0UL, 2, 2, 0UL), (view.Tick, view.WidthCells, view.HeightCells, view.TerrainRevision));
        Assert.Equal(new CellView(1200, 165, 800, 800_000, "grass", false), CellAt(view, 0, 0));
        Assert.Equal(new CellView(500, 170, 850, 0, "lake", true), CellAt(view, 1, 0));
        Assert.Equal(new CellView(1600, 150, 920, 600_000, "forest", false), CellAt(view, 0, 1));
        Assert.Equal(new CellView(4000, 125, 650, 100_000, "rock", false), CellAt(view, 1, 1));
        Assert.Equal([new RiverSegment(5000, 5000, 15000, 5000, 900, 400)], view.Rivers);
    }

    [Theory]
    [InlineData(9999, 0, "grass")]
    [InlineData(10000, 0, "lake")]
    [InlineData(0, 10000, "forest")]
    [InlineData(19999, 19999, "rock")]
    [InlineData(20000, 0, null)]
    [InlineData(-1, 0, null)]
    [InlineData(0, 20000, null)]
    [InlineData(0, -1, null)]
    public void EdgePositionsResolveToTheContractCells(long x, long y, string? biome)
    {
        IWorldView view = WorldFixtures.CreateTiny().Current;

        Assert.Equal(biome is not null, view.TryCellAtCm(x, y, out int column, out int row));
        Assert.Equal(biome ?? "grass", CellAt(view, column, row).BiomeKey);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(2, 0)]
    [InlineData(0, 2)]
    public void InvalidCellsReturnFalseAndDefault(int column, int row)
    {
        Assert.False(WorldFixtures.CreateTiny().Current.TryCell(column, row, out CellView value));
        Assert.Equal(default, value);
    }

    [Fact]
    public void PriorViewSurvivesAStepThatChangesTerrain()
    {
        var flood = new RecordingSystem(StepPhase.Commit, "flood", context =>
            context.ReplaceTerrain(context.Terrain.WithCell(0, 0, new CellView(0, 165, 800, 0, "sea", true))));
        var host = new WorldHost(new WorldSimulation(WorldFixtures.CreateTinyWorld(), [flood]));
        IWorldView before = host.Current;

        Assert.True(host.TryStep());

        Assert.Equal((0UL, 0UL, "grass"), (before.Tick, before.TerrainRevision, CellAt(before, 0, 0).BiomeKey));
        Assert.Equal((1UL, 1UL, "sea"), (host.Current.Tick, host.Current.TerrainRevision, CellAt(host.Current, 0, 0).BiomeKey));
    }

    [Fact]
    public void EveryTerrainChangeRaisesTheRevision()
    {
        // A map built from scratch starts at revision 0, so the world must assign the next one.
        var system = new RecordingSystem(StepPhase.Commit, "rebuild", context =>
        {
            TerrainMap old = context.Terrain;
            context.ReplaceTerrain(old);
            context.ReplaceTerrain(TerrainMap.Create(2, 2, old.Cells, []));
            Assert.Throws<ArgumentException>(() => context.ReplaceTerrain(TerrainMap.CreateFlat(1, 1)));
        });
        var host = new WorldHost(new WorldSimulation(WorldFixtures.CreateTinyWorld(), [system]));

        host.TryStep();
        Assert.Equal((1UL, 0), (host.Current.TerrainRevision, host.Current.Rivers.Count));
        host.TryStep();
        Assert.Equal(2UL, host.Current.TerrainRevision);
    }

    [Fact]
    public void ViewCollectionsCannotBeMutated()
    {
        IWorldView view = WorldFixtures.CreateTiny().Current;

        Assert.Throws<NotSupportedException>(() => ((IList<RiverSegment>)view.Rivers)[0] = default);
    }

    [Fact]
    public void HostsStartPausedAndIndependent()
    {
        IWorldHost first = WorldFixtures.CreateTiny();
        IWorldHost second = WorldFixtures.CreateTiny();

        Assert.True(first.IsPaused);
        Assert.Equal(0, first.AdvanceFrame(TimeSpan.FromSeconds(10)));
        Assert.True(first.TryStep());
        Assert.True(first.IsPaused);
        Assert.Equal((1UL, 0UL), (first.Current.Tick, second.Current.Tick));
    }

    [Fact]
    public void CatchUpIsLimitedAndPauseDiscardsOutstandingTime()
    {
        IWorldHost host = WorldFixtures.CreateTiny();
        host.SetPaused(false);

        Assert.False(host.TryStep());
        Assert.Equal(4, host.AdvanceFrame(TimeSpan.FromSeconds(5.5)));
        Assert.Equal(1, host.AdvanceFrame(TimeSpan.Zero));
        host.SetPaused(false);
        host.SetPaused(true);
        host.SetPaused(false);
        Assert.Equal(0, host.AdvanceFrame(TimeSpan.FromSeconds(0.5)));
        Assert.Equal(5UL, host.Current.Tick);
        Assert.Equal(1, host.AdvanceFrame(TimeSpan.FromSeconds(0.5)));
    }

    [Fact]
    public void RepeatedRunningStateKeepsPartialTime()
    {
        IWorldHost host = WorldFixtures.CreateTiny();
        host.SetPaused(false);
        host.AdvanceFrame(TimeSpan.FromSeconds(0.5));
        host.SetPaused(false);

        Assert.Equal(1, host.AdvanceFrame(TimeSpan.FromSeconds(0.5)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NegativeTimeIsRejected(bool paused)
    {
        IWorldHost host = WorldFixtures.CreateTiny();
        host.SetPaused(paused);

        Assert.Throws<ArgumentOutOfRangeException>(() => host.AdvanceFrame(TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void PacingDoesNotAffectState()
    {
        WorldHost Create() => new(new WorldSimulation(WorldFixtures.CreateTinyWorld(), [new RecordingSystem(
            StepPhase.MovementAndWork, "noise", context =>
            {
                if (KeyedRandom.Below(3, context.Seed, context.Boundary.Tick, 7, RandomDomain.Test, 0) == 0)
                {
                    context.Record("test-note", context.IssueId("test"));
                }
            })]));
        WorldHost stepped = Create();
        WorldHost smooth = Create();
        WorldHost jerky = Create();
        smooth.SetPaused(false);
        jerky.SetPaused(false);

        for (int i = 0; i < 48; i++)
        {
            stepped.TryStep();
        }

        while (smooth.Current.Tick < 48)
        {
            smooth.AdvanceFrame(TimeSpan.FromMilliseconds(16));
        }

        while (jerky.Current.Tick < 48)
        {
            jerky.AdvanceFrame(TimeSpan.FromSeconds(6));
        }

        Assert.Equal(48UL, stepped.Digest().Tick);
        Assert.Equal(stepped.Digest().Root, smooth.Digest().Root);
        Assert.Equal(stepped.Digest().Root, jerky.Digest().Root);
    }

    private static CellView CellAt(IWorldView view, int column, int row)
    {
        Assert.True(view.TryCell(column, row, out CellView value));
        return value;
    }
}
