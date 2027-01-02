using System.Collections.Immutable;
using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Small founded worlds for walking, with costs that can be worked out by hand.</summary>
internal static class WalkMaps
{
    /// <summary>The camp's column in <see cref="Trail"/>.</summary>
    public const int Camp = 2;

    /// <summary>Grams of wild food that take exactly an hour to gather in winter, at 432 g an hour.</summary>
    public const long Errand = 432;

    private static readonly CellView Grass = FoundingMaps.Grass;

    /// <summary>
    /// One row with a steep forest, rock, the camp on its own river, and grass to the east. The river runs west along
    /// the row, so nobody crosses it. An optional river in one of the eastern columns runs south and is crossed by the edge
    /// into that column.
    /// Going to the forest takes 133 + 181 s, because (72 + 194) / 2 = 133 and (194 + 168) / 2 = 181.
    /// </summary>
    /// <param name="edges">Grass edges east of the camp, 72 s each.</param>
    /// <param name="riverEdge">The edge with the optional river, counted from 1 at the camp. The last one if left out.</param>
    public static TerrainMap Trail(int edges, int meanFlowLps = 0, int dryFlowLps = 0, int? riverEdge = null)
    {
        int width = Camp + edges + 1;
        CellView[] cells = [FoundingMaps.SteepForest, FoundingMaps.Rock, .. Enumerable.Repeat(Grass, edges + 1)];
        var rivers = new List<RiverSegment>
        {
            new(25_000, 5_000, 15_000, 5_000, 50, 5), new(15_000, 5_000, 5_000, 5_000, 50, 5), new(5_000, 5_000, 0, 5_000, 50, 5),
        };
        if (meanFlowLps > 0)
        {
            long x = (Camp + (riverEdge ?? edges)) * 10_000L + 5_000;
            rivers.Add(new RiverSegment(x, 5_000, x, 10_000, meanFlowLps, dryFlowLps));
        }

        return TerrainMap.Create(width, 1, cells, rivers);
    }

    /// <summary>The only viable camp, with a hard river between it and the only wood.</summary>
    public static TerrainMap CutOff { get; } = TerrainMap.Create(
        3, 1, [Grass, FoundingMaps.Rock, FoundingMaps.SteepForest],
        [new RiverSegment(5_000, 5_000, 0, 5_000, 50, 5), new RiverSegment(15_000, 5_000, 15_000, 10_000, 10_000, 5)]);

    /// <summary>Gives these orders instead of the households' own choices. Days count from 1.</summary>
    public static SubsistenceOptions Script(Func<ulong, IEnumerable<WorkOrder>> orders) =>
        new((tick, _) => [.. orders(SimulationCalendar.DayAt(tick))]);

    /// <summary>Sends each person to gather for an hour in a cell of their own on day 1, and nobody afterwards.</summary>
    public static SubsistenceOptions Once(params (ulong Id, int Cell)[] people) => Script(day => day == 1 ? Errands(people) : []);

    public static SubsistenceOptions Daily(params (ulong Id, int Cell)[] people) => Script(_ => Errands(people));

    /// <summary>Six adults who share the edge east of the camp, each on the way to a cell of their own.</summary>
    public static (ulong Id, int Cell)[] Six { get; } =
        [(1, Camp + 1), (2, Camp + 2), (5, Camp + 3), (6, Camp + 4), (9, Camp + 5), (10, Camp + 6)];

    /// <summary>Each morning person 1 goes to the forest in the west and person 2 to the first grass in the east.</summary>
    public static SubsistenceOptions EastAndWest { get; } = Daily((1, 0), (2, Camp + 1));

    public static IEnumerable<WorkOrder> Errands(params (ulong Id, int Cell)[] people) =>
        people.Select(p => new WorkOrder(p.Id, Activities.Forage, p.Cell, Errand));

    public static WorldSimulation Simulation(TerrainMap map, SubsistenceOptions? options = null, Definitions? definitions = null) =>
        With(WorldState.CreateFounders(42, map, null, definitions), options ?? EastAndWest);

    public static WorldSimulation With(WorldState world, SubsistenceOptions options) => new(world, SubsistenceSystems.Create(options));

    /// <summary>The same world at the same tick with other records, without the checks of a load.</summary>
    public static WorldState Changed(
        WorldState world, IEnumerable<Person>? people = null, IEnumerable<Household>? households = null, TerrainMap? terrain = null,
        Transport? transport = null) => WorldState.Restore(
        world.Seed, world.Settings, terrain ?? world.Terrain, world.Tick, world.CommandCursor, world.NextIds, world.PendingCommands,
        world.ScheduledWork, world.Events, world.Settlements, households is null ? world.Households : [.. households],
        people is null ? world.People : [.. people], transport ?? world.Transport, world.Environment, world.Definitions);

    /// <summary>An equal map that shares no cached result with this one.</summary>
    public static TerrainMap Copy(TerrainMap map) =>
        TerrainMap.Create(map.WidthCells, map.HeightCells, map.Cells, map.Rivers, map.Deposits).AtRevision(map.Revision);

    /// <summary>Everything that walking saves and the positions away from camp, as text that shows a difference well.</summary>
    public static string Describe(WorldState world)
    {
        Transport transport = world.Transport;
        var text = new StringBuilder($"{world.Tick} {transport.DispatchTick?.ToString() ?? "-"} {transport.Outcome}");
        foreach (Walker w in transport.Walkers)
        {
            Person person = world.People.Single(p => p.Id == w.PersonId);
            text.Append($"\n{w.PersonId} {w.Activity} {w.Stage} {w.EdgeIndex?.ToString() ?? "-"} {w.EdgeElapsedSeconds} {w.WorkRemainingSeconds} "
                + $"{w.UsedSeconds} depart {w.DepartTick} [{string.Join(",", w.Cells)}] [{string.Join(",", w.EdgeSeconds)}] at {person.XCm},{person.YCm}");
        }

        foreach (Wear wear in transport.Wear)
        {
            text.Append($"\n{wear.LowCell}-{wear.HighCell} {wear.Passes}{(wear.Active ? " path" : "")}"
                + $" dawn {wear.DawnPasses}{(wear.DawnActive ? " path" : "")}");
        }

        return text.ToString();
    }

    public static string Wear(WorldState world) =>
        string.Join(" ", world.Transport.Wear.Select(w => $"{w.LowCell}-{w.HighCell}:{w.Passes}{(w.Active ? "p" : "")}"));

    public static (string Stage, int? Edge, int Elapsed, int Work, int Used, long X, long Y) State(WorldState world, ulong id)
    {
        Walker w = world.Transport.WalkerOf(id)!;
        Person person = world.People.Single(p => p.Id == id);
        Assert.Equal(id, w.PersonId);
        return (w.Stage, w.EdgeIndex, w.EdgeElapsedSeconds, w.WorkRemainingSeconds, w.UsedSeconds, person.XCm, person.YCm);
    }
}
