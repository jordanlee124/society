using Society.Simulation;

/// <summary>
/// A founded map with scripted morning orders, the same in every process. The script only depends on the tick, so a
/// resumed process needs nothing but the save for trips already under way.
/// </summary>
internal sealed class WalkFixture(TerrainMap map, Func<ulong, MorningOrders> orders, params ulong[] checkpoints)
{
    public const ulong LastTick = 168;

    // Steep forest, rock, the camp on its own river, then grass. Founding always picks cell 2, which has both water and
    // wood at hand. With a single row there is one way to every cell.
    private const int Camp = 2;

    /// <summary>
    /// Six adults make 12 passes to the grass beside the camp on day 1. From day 2 two go to the forest on the other
    /// side, so the first edge fades while the others wear in.
    /// </summary>
    private static readonly WalkFixture Repeat = new(
        Map(2, hasFord: false),
        tick => tick == 7 ? Send(Camp + 1, tick, 1, 2, 5, 6, 9, 10) : Send(null, tick, 1, 2),
        7, 8, 9, 24, 31, 32, 48, 72, 96, 120, 127, 128, 144, 151, 152, LastTick);

    /// <summary>Person 1 walks 50 grass edges on day 1. Only the last has a ford, so an hour ends 72 s into it.</summary>
    private static readonly WalkFixture Long = new(
        Map(50, hasFord: true),
        tick => tick == 7 ? Send(Camp + 50, tick, 1) : Send(null, tick),
        7, 8, 9, 10, 11, 24, 31, LastTick);

    public static WalkFixture? Find(string name) => name switch { "repeat" => Repeat, "long" => Long, _ => null };

    public WorldSimulation Start() => Simulation(WorldState.CreateFounders(42, map, null));

    public WorldSimulation Simulation(WorldState world) => new(world, [new WalkingSystem((tick, _, _) => orders(tick))]);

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
    /// One checkpoint. A walker is id:stage:edge:elapsed:surveyLeft:used@x,y and wear is low-high:passes, with a p
    /// for a path.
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
                return $"{w.PersonId}:{w.Stage}:{w.EdgeIndex?.ToString() ?? "-"}:{w.EdgeElapsedSeconds}:{w.SurveyRemainingSeconds}:{w.UsedSeconds}"
                    + $"@{person.XCm},{person.YCm}";
            })),
            "wear=" + List(transport.Wear.Select(w => $"{w.LowCell}-{w.HighCell}:{w.Passes}{(w.Active ? "p" : "")}")),
            $"root={digests.Root}",
            .. digests.Subsystems.Select(s => $"{s.Key}={s.Value}"),
        ]);

        static string List(IEnumerable<string> items) => string.Join(';', items) is { Length: > 0 } text ? text : "none";
    }

    private static MorningOrders Send(int? target, ulong tick, params ulong[] people) =>
        new([.. people.Select(id => new WalkOrder(id, tick))], target);

    private static TerrainMap Map(int edges, bool hasFord)
    {
        var grass = new CellView(100, 120, 800, 600_000, Biomes.Grass, false);
        var rock = grass with { BiomeKey = Biomes.Rock };
        var forest = grass with { BiomeKey = Biomes.Forest, ElevationCm = 2_100 };
        // The camp's river runs west along the row, so no walk crosses it. The ford's river runs south from the last cell.
        List<RiverSegment> rivers =
            [new(25_000, 5_000, 15_000, 5_000, 50, 5), new(15_000, 5_000, 5_000, 5_000, 50, 5), new(5_000, 5_000, 0, 5_000, 50, 5)];
        if (hasFord)
        {
            long x = (Camp + edges) * 10_000L + 5_000;
            rivers.Add(new RiverSegment(x, 5_000, x, 10_000, 100, 5));
        }

        return TerrainMap.Create(Camp + edges + 1, 1, [forest, rock, .. Enumerable.Repeat(grass, edges + 1)], rivers);
    }
}
