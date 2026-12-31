using System.Globalization;
using Society.Simulation;

// Child process for the P1.6 replay test. See docs/save-contract.md, "Fresh-process test with changing state".
// Prints one line per checkpoint and leaves final.json in the working directory after tick 168.
const ulong SaveTick = 23;
const ulong LastTick = 168;

try
{
    switch (args)
    {
        case ["control"]:
            Finish(ProbeSystem.StartWorld(), 0);
            return 0;
        case ["write", var file]:
            WorldState written = ProbeSystem.StartWorld();
            var writer = new ProbeSystem(0);
            Simulation(written, writer).Run(SaveTick);
            Report(written, writer);
            new SaveSlot(file).Write(written);
            return 0;
        case ["read", var file]:
            WorldState loaded = new SaveSlot(file).Read();
            Finish(loaded, ProbeSystem.RestoreAccumulator(loaded));
            return 0;
        default:
            Console.Error.WriteLine("Usage: Society.ReplayProbe control | write FILE | read FILE");
            return 2;
    }
}
catch (Exception error) when (error is SaveException or InvalidDataException)
{
    Console.Error.WriteLine($"error: {error.Message}");
    return 2;
}

static WorldSimulation Simulation(WorldState world, ProbeSystem system) =>
    new(world, [system], [new RecordCommand("probe-first"), new RecordCommand("probe-second")]);

static void Finish(WorldState world, ulong accumulator)
{
    var system = new ProbeSystem(accumulator);
    WorldSimulation simulation = Simulation(world, system);
    foreach (ulong tick in (ulong[])[SaveTick, 24, 25, LastTick])
    {
        simulation.Run(tick - world.Tick);
        Report(world, system);
    }

    File.WriteAllBytes("final.json", CanonicalState.Encode(world));
}

static void Report(WorldState world, ProbeSystem system)
{
    StateDigests digests = CanonicalState.Digest(world);
    ulong nextProbe = world.NextIds.Single(n => n.Key == "probe").Value;
    Console.WriteLine(string.Join(' ',
    [
        $"tick={world.Tick}",
        $"accumulator={system.Accumulator:x16}",
        $"elevationCm={world.Terrain.Cells[0].ElevationCm}",
        $"revision={world.Terrain.Revision}",
        $"nextProbe={nextProbe}",
        $"cursor={world.CommandCursor}",
        $"commands={world.PendingCommands.Count()}",
        $"work={world.ScheduledWork.Count()}",
        $"events={string.Join(',', world.Events.Where(e => e.Tick == world.Tick).Select(e => e.Kind))}",
        $"root={digests.Root}",
        .. digests.Subsystems.Select(s => $"{s.Key}={s.Value}"),
    ]));
}

/// <summary>Changes every kind of saved state. Its accumulator survives only as history events.</summary>
internal sealed class ProbeSystem(ulong accumulator) : ISimulationSystem
{
    private const string EventPrefix = "probe-xor-";

    public ulong Accumulator { get; private set; } = accumulator;

    public StepPhase Phase => StepPhase.Commit;

    public int Order => 0;

    public string Key => "replay-probe";

    public static WorldState StartWorld()
    {
        var world = new WorldState(42, WorldFixtures.CreateTinyWorld().Terrain);
        return world.TryEnqueue(new PendingCommand(25, 1, "probe-first", default))
            && world.TryEnqueue(new PendingCommand(20, 2, "probe-second", default))
            ? world : throw new InvalidOperationException("The probe commands were refused.");
    }

    public static ulong RestoreAccumulator(WorldState world)
    {
        string[] found = [.. world.Events
            .Where(e => e.Tick == world.Tick && e.Kind.StartsWith(EventPrefix, StringComparison.Ordinal))
            .Select(e => e.Kind[EventPrefix.Length..])];
        return found is [{ Length: 16 } digits] && digits.All(char.IsAsciiHexDigitLower)
            ? ulong.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : throw new InvalidDataException(
                $"missing-accumulator: tick {world.Tick} needs exactly one {EventPrefix} event, not {found.Length}.");
    }

    public void Run(StepContext context)
    {
        ulong tick = context.Boundary.Tick;
        foreach (ScheduledWork work in context.TakeWork("probe-wake"))
        {
            context.Record(work.Kind, work.Subject);
        }

        if (tick % 3 == 0)
        {
            context.IssueId("probe");
        }

        if (tick == 19)
        {
            context.Schedule(25, "probe-wake");
            CellView cell = context.Terrain.Cells[0];
            context.ReplaceTerrain(context.Terrain.WithCell(0, 0, cell with { ElevationCm = cell.ElevationCm + 1 }));
        }

        Accumulator ^= KeyedRandom.Draw(context.Seed, tick, 7, 0, 0, 0);
        context.Record($"{EventPrefix}{Accumulator:x16}");
    }
}

internal sealed class RecordCommand(string kind) : ICommandHandler
{
    public string Kind => kind;

    public void Handle(StepContext context, PendingCommand command) => context.Record(Kind, command.Target);
}
