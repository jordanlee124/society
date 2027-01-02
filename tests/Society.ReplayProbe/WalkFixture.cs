using System.Collections.Immutable;
using Society.Simulation;

/// <summary>
/// A founded world with scripted morning orders, the same in every process. The script only depends on the tick, so a
/// resumed process needs nothing but the save for trips already under way.
/// </summary>
internal sealed class WalkFixture(Func<WorldState> world, Definitions definitions, SubsistenceOptions options, params ulong[] checkpoints)
{
    // Steep forest, closed ground, the camp on its own river, then grass. Founding always picks cell 2, which has both
    // water and wood at hand. With a single row there is one way to every cell.
    private const int Camp = 2;

    /// <summary>An hour's foraging in winter.</summary>
    private const long Errand = 432;

    /// <summary>
    /// Six adults make 12 passes over the edge east of the camp on day 1, each on the way to a cell of their own. From day
    /// 2 two go west, so that the first edge fades while the one they share wears in.
    /// </summary>
    private static readonly WalkFixture Repeat = Walks(
        Map(6, hasFord: false),
        tick => tick == 7
            ? Forage((1, Camp + 1), (2, Camp + 2), (5, Camp + 3), (6, Camp + 4), (9, Camp + 5), (10, Camp + 6))
            : Forage((1, 0), (2, 1)),
        7, 8, 9, 24, 31, 32, 48, 72, 96, 120, 127, 128, 144, 151, 152, 168);

    /// <summary>Person 1 walks 50 grass edges on day 1. Only the last has a ford, so an hour ends 72 s into it.</summary>
    private static readonly WalkFixture Long = Walks(
        Map(50, hasFord: true), tick => tick == 7 ? Forage((1, Camp + 50)) : [], 7, 8, 9, 10, 11, 24, 31, 168);

    public static IReadOnlyList<string> Names { get; } = ["repeat", "long", "worked", "worked-dry", "worked-fish", "shortage"];

    public ulong LastTick => checkpoints[^1];

    public static WalkFixture? Find(string name) => name switch
    {
        "repeat" => Repeat,
        "long" => Long,
        "worked" => Worked(WorkedCamp.Normal, WorkedCamp.Planted),
        "worked-dry" => Worked(WorkedCamp.DrySpring, WorkedCamp.Planted),
        "worked-fish" => Worked(WorkedCamp.Normal, WorkedCamp.SmallCatch),
        "shortage" => new WalkFixture(
            () => ShortDays.Start(ShortDays.Odd).World, ShortDays.Definitions, ShortDays.Odd,
            96, 120, 2_390, 2_400, 2_424, 3_120, 3_144, 3_168),
        _ => null,
    };

    public WorldSimulation Start() => Simulation(world());

    /// <summary>The save, loaded with the definitions that this fixture always uses.</summary>
    public SaveSlot Slot(string file) => new(file, Simulation, definitions);

    /// <summary>Reports the current tick and every later checkpoint, and leaves the final state.</summary>
    public void Finish(WorldSimulation simulation, TextWriter output)
    {
        WorldState world = simulation.World;
        if (world.Tick > 0)
        {
            output.WriteLine(Describe(world));
        }

        foreach (ulong tick in checkpoints.Where(t => t > world.Tick).ToArray())
        {
            simulation.Run(tick - world.Tick);
            output.WriteLine(Describe(world));
        }

        File.WriteAllBytes("final.json", CanonicalState.Encode(world));
    }

    /// <summary>
    /// One checkpoint. A walker is id:stage:edge:elapsed:workLeft:used@x,y and wear is low-high:passes, with a p for a
    /// path. Stock is the goods at camp in the order of the catalogue, and events are id:kind:reason.
    /// </summary>
    public static string Describe(WorldState world)
    {
        StateDigests digests = CanonicalState.Digest(world);
        Transport transport = world.Transport;
        return string.Join(' ',
        [
            $"tick={world.Tick}",
            $"outcome={transport.Outcome}",
            "walkers=" + List(transport.Walkers.Select(w =>
            {
                Person person = world.People.Single(p => p.Id == w.PersonId);
                return $"{w.PersonId}:{w.Stage}:{w.EdgeIndex?.ToString() ?? "-"}:{w.EdgeElapsedSeconds}:{w.WorkRemainingSeconds}:{w.UsedSeconds}"
                    + $"@{person.XCm},{person.YCm}";
            })),
            "wear=" + List(transport.Wear.Select(w => $"{w.LowCell}-{w.HighCell}:{w.Passes}{(w.Active ? "p" : "")}")),
            "stock=" + string.Join(',', WorldState.TotalStock(world.Households).Select(item => item.Value)),
            "events=" + List(world.Events.Select(e => $"{e.Id}:{e.Kind}:{e.Reason}")),
            $"root={digests.Root}",
            .. digests.Subsystems.Select(s => $"{s.Key}={s.Value}"),
        ]);

        static string List(IEnumerable<string> items) => string.Join(';', items) is { Length: > 0 } text ? text : "none";
    }

    private WorldSimulation Simulation(WorldState world) => new(world, SubsistenceSystems.Create(options));

    private static WalkFixture Worked(Definitions definitions, SubsistenceOptions options) => new(
        () => WorkedCamp.Start(definitions, options).World, definitions, options,
        10, 11, 24, 96, 144, 744, 1_728, 1_752, 2_160, 3_600, 3_624, 3_648, 4_343, 4_344, 4_353, 4_354, 4_368, 6_551, 6_552, 6_576);

    private static WalkFixture Walks(TerrainMap map, Func<ulong, ImmutableArray<WorkOrder>> orders, params ulong[] checkpoints) => new(
        () => WorldState.CreateFounders(42, map, null), Definitions.Standard, new SubsistenceOptions((tick, _) => orders(tick)), checkpoints);

    private static ImmutableArray<WorkOrder> Forage(params (ulong Id, int Cell)[] people) =>
        [.. people.Select(p => new WorkOrder(p.Id, Activities.Forage, p.Cell, Errand))];

    private static TerrainMap Map(int edges, bool hasFord)
    {
        var grass = new CellView(100, 120, 800, 600_000, Biomes.Grass, false);
        var wetland = grass with { BiomeKey = Biomes.Wetland };
        var forest = grass with { BiomeKey = Biomes.Forest, ElevationCm = 2_100 };
        // The camp's river runs west along the row, so no walk crosses it. The ford's river runs south from the last cell.
        List<RiverSegment> rivers =
            [new(25_000, 5_000, 15_000, 5_000, 50, 5), new(15_000, 5_000, 5_000, 5_000, 50, 5), new(5_000, 5_000, 0, 5_000, 50, 5)];
        if (hasFord)
        {
            long x = (Camp + edges) * 10_000L + 5_000;
            rivers.Add(new RiverSegment(x, 5_000, x, 10_000, 100, 5));
        }

        return TerrainMap.Create(Camp + edges + 1, 1, [forest, wetland, .. Enumerable.Repeat(grass, edges + 1)], rivers);
    }
}
