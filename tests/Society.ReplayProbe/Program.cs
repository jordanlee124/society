using System.Globalization;
using Society.Simulation;

// Child process for the P1.6 replay test. See docs/save-contract.md, "Fresh-process test with changing state".
// The walk commands are the replay test of one WalkFixture, for P2.4 walks and P2.2 camps. See docs/walking.md,
// "Test-only orders", and docs/subsistence.md, "Worked camp". Trial has the long P2.2 runs, which no test starts.
// Prints one line per checkpoint and leaves final.json in the working directory after tick 168.
const ulong SaveTick = 23;
const ulong LastTick = 168;

try
{
    switch (args)
    {
        case ["control"]:
            Finish(Simulation(ProbeSystem.StartWorld(), 0));
            return 0;
        case ["write", var file]:
            WorldSimulation writer = Simulation(ProbeSystem.StartWorld(), 0);
            writer.Run(SaveTick);
            Report(writer.World);
            new SaveSlot(file, Restore).Write(writer.World);
            return 0;
        case ["read", var file]:
            Finish(new SaveSlot(file, Restore).Resume());
            return 0;
        case ["walk-control", var name] when WalkFixture.Find(name) is { } walk:
            walk.Finish(walk.Start(), Console.Out);
            return 0;
        case ["walk-write", var name, var tick, var file]
            when WalkFixture.Find(name) is { } walk && TryNumber(tick, out ulong savedTick)
                && savedTick <= walk.LastTick:
            WorldSimulation walker = walk.Start();
            walker.Run(savedTick);
            Console.WriteLine(WalkFixture.Describe(walker.World));
            walk.Slot(file).Write(walker.World);
            return 0;
        case ["walk-read", var name, var file] when WalkFixture.Find(name) is { } walk:
            walk.Finish(walk.Slot(file).Resume(), Console.Out);
            return 0;
        case ["trial", var number, "normal" or "unsown", "keyed" or "dry"] when TryNumber(number, out ulong seed):
            Trial.Run(seed, args[2] == "normal", args[3] == "dry", Console.Out);
            return 0;
        case ["search", var number] when TryNumber(number, out ulong seed):
            Trial.Search(seed, Console.Out);
            return 0;
        default:
            Console.Error.WriteLine($"""
                Usage: Society.ReplayProbe control | write FILE | read FILE
                       Society.ReplayProbe walk-control NAME | walk-write NAME TICK FILE | walk-read NAME FILE
                       Society.ReplayProbe trial SEED normal|unsown keyed|dry | search SEED
                NAME is {string.Join(", ", WalkFixture.Names)}. TICK is at most the last tick of NAME, and only a checkpoint of
                NAME has a line in walk-control to match.
                """);
            return 2;
    }
}
catch (SaveException error)
{
    Console.Error.WriteLine($"error: {error.Message}");
    return 2;
}

static bool TryNumber(string text, out ulong number) =>
    ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

static WorldSimulation Restore(WorldState world) => Simulation(world, ProbeSystem.RestoreAccumulator(world));

static WorldSimulation Simulation(WorldState world, ulong accumulator) =>
    new(world, [new ProbeSystem(accumulator)], [new RecordCommand("probe-first"), new RecordCommand("probe-second")]);

static void Finish(WorldSimulation simulation)
{
    WorldState world = simulation.World;
    foreach (ulong tick in (ulong[])[SaveTick, 24, 25, LastTick])
    {
        simulation.Run(tick - world.Tick);
        Report(world);
    }

    File.WriteAllBytes("final.json", CanonicalState.Encode(world));
}

static void Report(WorldState world)
{
    StateDigests digests = CanonicalState.Digest(world);
    ulong nextProbe = world.NextIds.Single(n => n.Key == "probe").Value;
    Console.WriteLine(string.Join(' ',
    [
        $"tick={world.Tick}",
        $"accumulator={ProbeSystem.RestoreAccumulator(world):x16}",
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

    private ulong _accumulator = accumulator;

    public StepPhase Phase => StepPhase.Commit;

    public int Order => 0;

    public string Key => "replay-probe";

    public IReadOnlyCollection<string> WorkKinds => ["probe-wake"];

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
            : throw new SaveException(SaveErrors.InvalidState,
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

        _accumulator ^= KeyedRandom.Draw(context.Seed, tick, 7, 0, 0, 0);
        context.Record($"{EventPrefix}{_accumulator:x16}");
    }
}

internal sealed class RecordCommand(string kind) : ICommandHandler
{
    public string Kind => kind;

    public void Handle(StepContext context, PendingCommand command) => context.Record(Kind, command.Target);
}
