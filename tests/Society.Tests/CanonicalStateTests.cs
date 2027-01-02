using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class CanonicalStateTests
{
    // Computed with sha256sum from the hand-written fixture, not by the encoder.
    // P2.2 changed Root and Core, through schema 6, rules 6 and the catalogue, and added Environment. The others are unchanged.
    private const string Root = "a584998c27e134b36be7ff5e562f66c3766d15552456d78d17c84ca7e9e56117";
    private const string Core = "cd1da92aad8101dfed5de35ef964023090f9f2cdacc73f7d3b9264aa49226773";
    private const string Environment = "4dc20d9470e7594eb5bce159841b06c472e01ecd237a7849100d7d59ba3809d2";
    private const string History = "fbf3277138db0d8d743f5b6d5d4708ff72f4b3b7bfb715ec953b6b5b9705f5ae";
    private const string Settlements = "00edb918461d8e7933a94944f553d262429bf454b5328c95461521905b8a7a61";
    private const string Terrain = "a8ef41a9c94aabac11da60dc5a03caeb64da38942a1cd6debb5f4bc5caf3dddb";
    private const string Transport = "cff727ad8719471f2016018fd582ea0da3b0c7d9ccc3cecff049094803ebdbe4";

    private static readonly PendingCommand Later = new(6, 3, "test-command", default);
    private static readonly PendingCommand Sooner = new(4, 7, "test-command", new EntityRef("test", 1));

    [Fact]
    public void TinyWorldMatchesHandWrittenBytes()
    {
        byte[] expected = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tiny-world-v1.json"));

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(CanonicalState.Encode(TinyWorld())));
    }

    [Fact]
    public void TinyWorldMatchesRecordedDigests()
    {
        StateDigests digests = CanonicalState.Digest(TinyWorld());

        Assert.Equal(2UL, digests.Tick);
        Assert.Equal(Root, digests.Root);
        Assert.Equal(["core", "environment", "history", "settlements", "terrain", "transport"], digests.Subsystems.Select(s => s.Key));
        Assert.Equal([Core, Environment, History, Settlements, Terrain, Transport], digests.Subsystems.Select(s => s.Value));
    }

    [Fact]
    public void CommandInsertionOrderDoesNotMatter() =>
        Assert.Equal(CanonicalState.Encode(TinyWorld(Later, Sooner)), CanonicalState.Encode(TinyWorld(Sooner, Later)));

    [Fact]
    public void ChangedCounterChangesOnlyCore()
    {
        WorldState changed = TinyWorld();
        changed.IssueId("test");

        AssertChanged("core", changed, "core.nextIds.test: 2 != 3");
    }

    [Fact]
    public void ChangedTerrainFieldChangesOnlyTerrain()
    {
        WorldState changed = TinyWorld();
        Assert.True(changed.Terrain.TryCell(1, 1, out CellView cell));
        changed.ReplaceTerrain(changed.Terrain.WithCell(1, 1, cell with { ElevationCm = 4001 }));

        AssertChanged("terrain", changed, "terrain.cells[3][0]: 4000 != 4001", "terrain.revision: 0 != 1");
    }

    [Fact]
    public void EmptyObjectMatchesPublishedDigest() =>
        Assert.Equal(
            "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a",
            CanonicalWriter.Digest(new CanonicalWriter().BeginObject().EndObject().ToArray()));

    [Fact]
    public void StringsEscapeOnlyWhatTheContractNames()
    {
        byte[] bytes = new CanonicalWriter().Text("a\"\\\n\u001f/\u007fé😀").ToArray();

        Assert.Equal("\"a\\\"\\\\\\u000a\\u001f/\u007fé😀\"", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void NumbersKeepFull64BitRange()
    {
        byte[] bytes = new CanonicalWriter().BeginArray()
            .Number(ulong.MaxValue).Number(long.MinValue).Number(0L).Bool(true).Null().EndArray().ToArray();

        Assert.Equal("[18446744073709551615,-9223372036854775808,0,true,null]", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void WriterRejectsAmbiguousDocuments()
    {
        Assert.Throws<InvalidOperationException>(() => new CanonicalWriter().BeginObject().Key("b").Null().Key("a"));
        Assert.Throws<InvalidOperationException>(() => new CanonicalWriter().BeginObject().Key("a").Null().Key("a"));
        Assert.Throws<InvalidOperationException>(() => new CanonicalWriter().BeginObject().ToArray());
        Assert.Throws<InvalidOperationException>(() => new CanonicalWriter().Null().Null());
        Assert.Throws<EncoderFallbackException>(() => new CanonicalWriter().Text("\ud800"));
        Assert.Throws<ArgumentException>(() => new CanonicalWriter().BeginObject().Key("é"));
    }

    private static void AssertChanged(string subsystem, WorldState changed, params string[] fields)
    {
        WorldState original = TinyWorld();
        StateDigests before = CanonicalState.Digest(original);
        StateDigests after = CanonicalState.Digest(changed);

        Assert.NotEqual(before.Root, after.Root);
        Assert.Equal([subsystem], before.Subsystems.Except(after.Subsystems).Select(s => s.Key));
        Assert.Equal(fields, CanonicalDiff.Compare(CanonicalState.Encode(original), CanonicalState.Encode(changed)));
    }

    private static WorldState TinyWorld(params PendingCommand[] commands)
    {
        var terrain = TerrainMap.Create(
            2, 2,
            [
                new CellView(1200, 165, 800, 800_000, "grass", false),
                new CellView(500, 170, 850, 0, "lake", true),
                new CellView(1600, 150, 920, 600_000, "forest", false),
                new CellView(4000, 125, 650, 100_000, "rock", false),
            ],
            [new RiverSegment(5000, 5000, 15000, 5000, 900, 400)]);
        var world = new WorldState(42, terrain);
        foreach (PendingCommand command in commands.Length == 0 ? [Later, Sooner] : commands)
        {
            Assert.True(world.TryEnqueue(command));
        }

        var seed = new RecordingSystem(StepPhase.Commit, "seed-fixture", context =>
        {
            if (context.Boundary.Tick == 1)
            {
                EntityRef subject = context.IssueId("test");
                context.Record("test-note", subject);
                context.Schedule(5, "test-work", subject);
            }
        });
        new WorldSimulation(world, [seed]).Run(2);
        return world;
    }
}
