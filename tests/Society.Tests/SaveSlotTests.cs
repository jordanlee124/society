using Society.Simulation;
using Xunit;

namespace Society.Tests;

public sealed class SaveSlotTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    private string SavePath => _folder.File("world.society");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void RestoredWorldContinuesLikeTheOriginal()
    {
        WorldState original = SaveFiles.BusyWorld();
        WorldState restored = SaveFiles.RoundTrip(original);

        Assert.Equal(CanonicalState.Encode(original), CanonicalState.Encode(restored));
        Assert.Equal(6_500, restored.Terrain.Deposits[0].RemainingGrams);
        Assert.Equal((1201, 1UL), (restored.Terrain.Cells[0].ElevationCm, restored.Terrain.Revision));
        Assert.Null(restored.Settings);
        // Sequence 1 is below the cursor but still waiting. Neither number can be used again.
        Assert.Equal((2UL, 1UL), (restored.CommandCursor, restored.PendingCommands.Single().Sequence));
        Assert.False(restored.TryEnqueue(new PendingCommand(30, 1, "first", default)));
        Assert.False(restored.TryEnqueue(new PendingCommand(30, 2, "first", default)));

        foreach (WorldState world in new[] { original, restored })
        {
            new WorldSimulation(world, [SaveFiles.Rule()], [SaveFiles.Handler("first"), SaveFiles.Handler("second")]).Run(5);
        }

        Assert.Equal(CanonicalState.Encode(original), CanonicalState.Encode(restored));
        Assert.Equal([(20UL, "second"), (25UL, "command-rejected"), (25UL, "woke"), (26UL, "woke")],
            restored.Events.Select(e => (e.Tick, e.Kind)));
    }

    [Theory]
    [InlineData(42, true)]
    [InlineData(42, false)]
    [InlineData(0, true)]
    [InlineData(8760, true)]
    public void GeneratedMapsRoundTripWithTheirDerivedData(ulong seed, bool coast)
    {
        TerrainMap map = RegionalMaps.Of(seed, coast);
        int mined = map.Deposits.Length / 2;
        map = TerrainMap.Create(512, 512, map.Cells, map.Rivers,
            map.Deposits.Select((d, i) => i == mined ? d with { RemainingGrams = d.RemainingGrams - 1 } : d));
        // Rivers stay as saved after ground moves, although drainage would now run elsewhere.
        RiverSegment river = map.Rivers.MaxBy(r => r.MeanFlowLps);
        (int column, int row) = ((int)(river.X1Cm / 10_000), (int)(river.Y1Cm / 10_000));
        map.TryCell(column, row, out CellView cell);
        map = map.WithCell(column, row, cell with { ElevationCm = cell.ElevationCm + 5_000 });
        var world = new WorldState(seed, map, new TerrainSettings(coast));

        WorldState restored = SaveFiles.RoundTrip(world);

        Assert.Equal(coast, restored.Settings!.HasCoastline);
        Assert.Equal(CanonicalState.Digest(world).Root, CanonicalState.Digest(restored).Root);
        Assert.Equal(map.Rivers, restored.Terrain.Rivers);
        Assert.Equal(map.Deposits, restored.Terrain.Deposits);
        SiteMap before = SiteMap.Of(map);
        SiteMap after = SiteMap.Of(restored.Terrain);
        for (int index = 0; index < map.Cells.Length; index++)
        {
            before.TryCell(index % 512, index / 512, out SiteView expected);
            after.TryCell(index % 512, index / 512, out SiteView actual);
            Assert.True(expected.Equals(actual), $"site {index % 512},{index / 512}");
        }
    }

    [Fact]
    public void TickZeroAndTheLargestCountersSurvive()
    {
        var world = new WorldState(7, TerrainMap.CreateFlat(3, 1));
        Assert.True(world.TryEnqueue(new PendingCommand(ulong.MaxValue, ulong.MaxValue, "last", default)));
        WorldState restored = SaveFiles.RoundTrip(world);
        Assert.Equal((0UL, world.PendingCommands.Single()), (restored.Tick, restored.PendingCommands.Single()));
    }

    [Fact]
    public void FailedStepCannotBeSaved()
    {
        Slot().Write(WorldAt(3));
        byte[] saved = File.ReadAllBytes(SavePath);
        WorldState world = WorldAt(4);
        var simulation = new WorldSimulation(world,
            [new RecordingSystem(StepPhase.Commit, "attempt", _ => Assert.Throws<InvalidOperationException>(() => Slot().Write(world))),
             new RecordingSystem(StepPhase.Commit, "fail", _ => throw new InvalidDataException("broken"))]);

        Assert.Throws<InvalidDataException>(simulation.Step);
        Assert.Throws<InvalidOperationException>(() => Slot().Write(world));

        Assert.Equal(saved, File.ReadAllBytes(SavePath));
        Assert.Equal(["world.society"], FileNames());
    }

    [Fact]
    public void EachSaveKeepsTheOneBefore()
    {
        foreach (ulong tick in (ulong[])[1, 2, 3])
        {
            Slot().Write(WorldAt(tick));
        }

        Assert.Equal((3UL, 2UL), (Slot().Read().Tick, Slot().ResumeBackup().World.Tick));
        Assert.Equal(["world.society", "world.society.bak"], FileNames());
    }

    [Fact]
    public void InterruptedWriteLeavesTheEarlierFiles()
    {
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        var failing = new SaveSlot(SavePath) { BeforeReplace = _ => throw new IOException("disk full") };

        var error = Assert.Throws<SaveException>(() => failing.Write(WorldAt(3)));

        Assert.Equal((SaveErrors.Io, "disk full"), (error.Code, error.Detail));
        Assert.Equal((2UL, 1UL), (Slot().Read().Tick, Slot().ResumeBackup().World.Tick));
        Assert.Equal(["world.society", "world.society.bak"], FileNames());
    }

    [Fact]
    public void InterruptionBetweenTheRenamesKeepsTheLastSave()
    {
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        var failing = new SaveSlot(SavePath)
        {
            BeforeReplace = target =>
            {
                if (target == SavePath)
                {
                    throw new IOException("power cut");
                }
            },
        };

        Assert.Throws<SaveException>(() => failing.Write(WorldAt(3)));

        Assert.Equal((2UL, 2UL), (Slot().Read().Tick, Slot().ResumeBackup().World.Tick));
    }

    [Fact]
    public void CorruptSaveNeverReplacesAGoodBackup()
    {
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        File.WriteAllBytes(SavePath, File.ReadAllBytes(SavePath)[..^2]);

        // The failure is reported, and the older tick is offered instead of loaded.
        Assert.Equal(SaveErrors.CorruptSave, Assert.Throws<SaveException>(() => Slot().Read()).Code);
        Assert.Equal(1UL, Slot().BackupTick());

        Slot().Write(WorldAt(5));
        Assert.Equal((5UL, 1UL), (Slot().Read().Tick, Slot().ResumeBackup().World.Tick));
    }

    [Fact]
    public void SavesFromAnotherBuildAreSetAside()
    {
        static byte[] Newer(ulong tick) => SaveFiles.WithState(WorldAt(tick),
            $"\"rulesVersion\":{SimulationInfo.RulesVersion}", $"\"rulesVersion\":{SimulationInfo.RulesVersion + 1}");
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        foreach (ulong tick in (ulong[])[3, 4])
        {
            File.WriteAllBytes(SavePath, Newer(tick + 10));
            Slot().Write(WorldAt(tick));
            Assert.Equal((tick, 1UL), (Slot().Read().Tick, Slot().BackupTick()));
        }

        Slot().Write(WorldAt(5));
        Assert.Equal(Newer(13), File.ReadAllBytes(SavePath + ".other-build-1"));
        Assert.Equal(Newer(14), File.ReadAllBytes(SavePath + ".other-build-2"));
        Assert.Equal((5UL, 4UL), (Slot().Read().Tick, Slot().BackupTick()));
    }

    [Fact]
    public void BackupFromAnotherBuildIsSetAsideBeforeItIsReplaced()
    {
        byte[] newer = SaveFiles.WithState(WorldAt(9),
            $"\"rulesVersion\":{SimulationInfo.RulesVersion}", $"\"rulesVersion\":{SimulationInfo.RulesVersion + 1}");
        File.WriteAllText(SavePath, "damaged");
        File.WriteAllBytes(Slot().BackupPath, newer);

        Slot().Write(WorldAt(1));
        Assert.Equal(newer, File.ReadAllBytes(Slot().BackupPath));
        Slot().Write(WorldAt(2));

        Assert.Equal((2UL, 1UL), (Slot().Read().Tick, Slot().BackupTick()));
        Assert.Equal(newer, File.ReadAllBytes(SavePath + ".other-build-1"));
    }

    [Fact]
    public void RepeatedFailuresSetOneCopyAside()
    {
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        byte[] newer = SaveFiles.WithState(WorldAt(9),
            $"\"rulesVersion\":{SimulationInfo.RulesVersion}", $"\"rulesVersion\":{SimulationInfo.RulesVersion + 1}");
        File.WriteAllBytes(SavePath, newer);
        var failing = new SaveSlot(SavePath) { BeforeReplace = target => { if (target == SavePath) throw new IOException("locked"); } };

        Assert.Throws<SaveException>(() => failing.Write(WorldAt(3)));
        Assert.Throws<SaveException>(() => failing.Write(WorldAt(3)));

        Assert.Equal(newer, File.ReadAllBytes(SavePath));
        Assert.Equal(1UL, Slot().BackupTick());
        Assert.Equal(["world.society", "world.society.bak", "world.society.other-build-1"], FileNames());
    }

    [Fact]
    public void UnusablePathsAreInputOutputErrors()
    {
        var missing = new SaveSlot(_folder.File("none/world.society"));
        Assert.Equal(SaveErrors.Io, Assert.Throws<SaveException>(() => missing.Read()).Code);
        Assert.Equal(SaveErrors.Io, Assert.Throws<SaveException>(() => missing.Write(WorldAt(0))).Code);
        Assert.Equal(SaveErrors.Io, Assert.Throws<SaveException>(() => new SaveSlot(_folder.FullName).Write(WorldAt(0))).Code);
        Assert.Null(missing.BackupTick());
        Assert.Empty(FileNames());
    }

    [Fact]
    public void OrphanTemporariesAreIgnored()
    {
        File.WriteAllText(SavePath + ".0123.tmp", "half a save");
        Slot().Write(WorldAt(1));
        Slot().Write(WorldAt(2));
        Assert.Equal((2UL, 1UL), (Slot().Read().Tick, Slot().BackupTick()));
    }

    [Fact]
    public void SavingLeavesTheHostAsItWas()
    {
        var host = new WorldHost(new WorldSimulation(new WorldState(0, TerrainMap.CreateFlat(1, 1))));
        host.SetPaused(false);
        host.AdvanceFrame(TimeSpan.FromSeconds(1.5));
        IWorldView view = host.Current;

        host.Save(Slot());

        Assert.False(host.IsPaused);
        Assert.Same(view, host.Current);
        Assert.Equal(1, host.AdvanceFrame(TimeSpan.FromSeconds(0.5)));
        Assert.Equal(1UL, Slot().Read().Tick);
    }

    [Theory]
    // Off a centre, no movement, two cells away, off the map, a side that is not an edge, and a cut corner.
    [InlineData(5_001, 5_000, 15_000, 5_000)]
    [InlineData(5_000, 5_000, 5_000, 5_000)]
    [InlineData(5_000, 5_000, 25_000, 5_000)]
    [InlineData(25_000, 5_000, 35_000, 5_000)]
    [InlineData(5_000, 5_000, 10_000, 5_000)]
    [InlineData(5_000, 5_000, 0, 0)]
    [InlineData(-5_000, 5_000, 5_000, 5_000)]
    [InlineData(long.MinValue, 5_000, long.MaxValue, 5_000)]
    public void RiversMustLinkNeighboursOrLeaveByTheEdge(long x1, long y1, long x2, long y2) =>
        Assert.Throws<ArgumentException>(() => Map(new RiverSegment(x1, y1, x2, y2, 1, 1)));

    [Theory]
    [InlineData(5_000, 5_000, 15_000, 15_000)]
    [InlineData(5_000, 5_000, 0, 5_000)]
    [InlineData(5_000, 5_000, 5_000, 0)]
    [InlineData(25_000, 15_000, 30_000, 15_000)]
    [InlineData(25_000, 15_000, 25_000, 20_000)]
    public void RiversMayLeaveByAnyEdge(long x1, long y1, long x2, long y2) =>
        Assert.Single(Map(new RiverSegment(x1, y1, x2, y2, 1, 1)).Rivers);

    [Fact]
    public void ACellStartsOneRiver()
    {
        var river = new RiverSegment(5_000, 5_000, 15_000, 5_000, 1, 1);
        Assert.Throws<ArgumentException>(() => TerrainMap.Create(
            3, 2, TerrainMap.CreateFlat(3, 2).Cells, [river, river with { X2Cm = 0 }]));
    }

    private static TerrainMap Map(RiverSegment river) => TerrainMap.Create(3, 2, TerrainMap.CreateFlat(3, 2).Cells, [river]);

    private static WorldState WorldAt(ulong tick)
    {
        var world = new WorldState(0, TerrainMap.CreateFlat(2, 2));
        new WorldSimulation(world).Run(tick);
        return world;
    }

    private SaveSlot Slot() => new(SavePath);

    private string[] FileNames() =>
        [.. Directory.GetFiles(_folder.FullName).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
}
