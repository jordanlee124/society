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

    private static readonly CellView Grass = FoundingMaps.Grass;

    /// <summary>
    /// One row with a steep forest, rock, the camp on its own river, and grass to the east. The river runs west along
    /// the row, so nobody crosses it. An optional river in the last column runs south and is crossed by the last edge.
    /// Going to the forest takes 133 + 181 s, because (72 + 194) / 2 = 133 and (194 + 168) / 2 = 181.
    /// </summary>
    /// <param name="edges">Grass edges east of the camp, 72 s each.</param>
    public static TerrainMap Trail(int edges, int meanFlowLps = 0, int dryFlowLps = 0)
    {
        int width = Camp + edges + 1;
        CellView[] cells = [FoundingMaps.SteepForest, FoundingMaps.Rock, .. Enumerable.Repeat(Grass, edges + 1)];
        var rivers = new List<RiverSegment>
        {
            new(25_000, 5_000, 15_000, 5_000, 50, 5), new(15_000, 5_000, 5_000, 5_000, 50, 5), new(5_000, 5_000, 0, 5_000, 50, 5),
        };
        if (meanFlowLps > 0)
        {
            long x = (width - 1) * 10_000L + 5_000;
            rivers.Add(new RiverSegment(x, 5_000, x, 10_000, meanFlowLps, dryFlowLps));
        }

        return TerrainMap.Create(width, 1, cells, rivers);
    }

    /// <summary>The only viable camp, with a hard river between it and the only wood.</summary>
    public static TerrainMap CutOff { get; } = TerrainMap.Create(
        3, 1, [Grass, FoundingMaps.Rock, FoundingMaps.SteepForest],
        [new RiverSegment(5_000, 5_000, 0, 5_000, 50, 5), new RiverSegment(15_000, 5_000, 15_000, 10_000, 10_000, 5)]);

    /// <summary>Sends these people to one cell on day 1, and nobody afterwards.</summary>
    public static WalkingSystem Once(int target, params (ulong Id, ulong Depart)[] walkers) => new((tick, _, _) =>
        new MorningOrders(tick == 7 ? [.. walkers.Select(w => new WalkOrder(w.Id, w.Depart))] : [], target));

    public static WorldSimulation Simulation(TerrainMap map, WalkingSystem? walking = null)
    {
        WorldState world = WorldState.CreateFounders(42, map, null);
        return new WorldSimulation(world, [walking ?? new WalkingSystem()]);
    }

    /// <summary>The same world at the same tick with other people, without the checks of a load.</summary>
    public static WorldState WithPeople(WorldState world, IEnumerable<Person> people) => WorldState.Restore(
        world.Seed, world.Settings, world.Terrain, world.Tick, world.CommandCursor, world.NextIds, world.PendingCommands,
        world.ScheduledWork, world.Events, world.Settlements, world.Households, [.. people], world.Transport);

    /// <summary>Everything that walking saves and the positions away from camp, as text that shows a difference well.</summary>
    public static string Describe(WorldState world)
    {
        Transport transport = world.Transport;
        var text = new StringBuilder($"{world.Tick} {transport.DispatchTick?.ToString() ?? "-"} {transport.Outcome}");
        foreach (Walker w in transport.Walkers)
        {
            Person person = world.People.Single(p => p.Id == w.PersonId);
            text.Append($"\n{w.PersonId} {w.Stage} {w.EdgeIndex?.ToString() ?? "-"} {w.EdgeElapsedSeconds} {w.SurveyRemainingSeconds} "
                + $"{w.UsedSeconds} depart {w.DepartTick} [{string.Join(",", w.Cells)}] [{string.Join(",", w.EdgeSeconds)}] at {person.XCm},{person.YCm}");
        }

        foreach (Wear wear in transport.Wear)
        {
            text.Append($"\n{wear.LowCell}-{wear.HighCell} {wear.Passes}{(wear.Active ? " path" : "")}");
        }

        return text.ToString();
    }

    public static string Wear(WorldState world) =>
        string.Join(" ", world.Transport.Wear.Select(w => $"{w.LowCell}-{w.HighCell}:{w.Passes}{(w.Active ? "p" : "")}"));

    public static (string Stage, int? Edge, int Elapsed, int Survey, int Used, long X, long Y) State(WorldState world, ulong id)
    {
        Walker w = world.Transport.WalkerOf(id)!;
        Person person = world.People.Single(p => p.Id == id);
        Assert.Equal(id, w.PersonId);
        return (w.Stage, w.EdgeIndex, w.EdgeElapsedSeconds, w.SurveyRemainingSeconds, w.UsedSeconds, person.XCm, person.YCm);
    }
}
