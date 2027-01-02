using System.Buffers.Binary;
using System.Text;
using Society.Simulation;

namespace Society.Tests;

/// <summary>Builds save files whose compression, sizes and digest are right for any payload.</summary>
internal static class SaveFiles
{
    public static WorldState Load(byte[] file, Definitions? definitions = null)
    {
        using var folder = new TemporaryFolder();
        string path = folder.File("world.society");
        File.WriteAllBytes(path, file);
        return new SaveSlot(path, definitions: definitions).Read();
    }

    public static WorldState RoundTrip(WorldState world)
    {
        using var folder = new TemporaryFolder();
        var slot = new SaveSlot(folder.File("world.society"), definitions: world.Definitions);
        slot.Write(world);
        return slot.Read();
    }

    /// <summary>A valid container around the world's state with one part of its text replaced.</summary>
    public static byte[] WithState(WorldState world, string find, string replace)
    {
        string text = Encoding.UTF8.GetString(CanonicalState.Encode(world));
        int at = text.IndexOf(find, StringComparison.Ordinal);
        Xunit.Assert.True(at >= 0, $"'{find}' is not in {text}");
        return SaveContainer.Pack(Encoding.UTF8.GetBytes(text[..at] + replace + text[(at + find.Length)..]));
    }

    public static byte[] WithUInt64(byte[] file, int offset, ulong value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteUInt64LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    /// <summary>
    /// At tick 23, with a command and work still waiting, a deposit partly mined, a changed cell and a stale target.
    /// </summary>
    public static WorldState BusyWorld()
    {
        var land = new CellView(1200, 165, 800, 800_000, Biomes.Grass, false);
        TerrainMap terrain = TerrainMap.Create(
            2, 2, [land, land, land, land with { BiomeKey = Biomes.SaltPan }],
            [new RiverSegment(5_000, 5_000, 15_000, 15_000, 900, 400), new RiverSegment(15_000, 15_000, 15_000, 20_000, 950, 400)],
            [new Deposit(1, 0, DepositResources.IronOre, 7_000)]);
        var world = new WorldState(ulong.MaxValue, terrain);
        Xunit.Assert.True(world.TryEnqueue(new PendingCommand(25, 1, "first", new EntityRef("ghost", 9))));
        Xunit.Assert.True(world.TryEnqueue(new PendingCommand(20, 2, "second", default)));
        new WorldSimulation(world, [Rule()], [Handler("first"), Handler("second")]).Run(23);
        return world;
    }

    /// <summary>The rule behind <see cref="BusyWorld"/>.</summary>
    public static RecordingSystem Rule() => new(StepPhase.Commit, "busy", context =>
    {
        foreach (ScheduledWork work in context.TakeWork("wake"))
        {
            context.Record("woke", work.Subject);
        }

        if (context.Boundary.Tick == 19)
        {
            EntityRef person = context.IssueId("person");
            context.Schedule(25, "wake", person);
            context.Schedule(26, "wake", default);
            TerrainMap map = context.Terrain;
            CellView cell = map.Cells[0];
            context.ReplaceTerrain(TerrainMap.Create(
                2, 2, map.WithCell(0, 0, cell with { ElevationCm = 1201 }).Cells, map.Rivers,
                [new Deposit(1, 0, DepositResources.IronOre, 6_500)]));
        }
    }, workKinds: "wake");

    public static RecordingHandler Handler(string kind) => new(kind, (context, command) => context.Record(kind));
}

internal sealed class TemporaryFolder : IDisposable
{
    public string FullName { get; } = Directory.CreateTempSubdirectory("society-").FullName;

    public string File(string name) => Path.Combine(FullName, name);

    public void Dispose() => Directory.Delete(FullName, recursive: true);
}
