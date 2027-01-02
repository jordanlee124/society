using System.Text;
using System.Text.Json;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Saving, continuing and refusing walks, from "Saved walking data" in docs/walking.md.</summary>
public class WalkSaveTests
{
    private const int Camp = WalkMaps.Camp;
    private const string Before = "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":1,\"lowCell\":0,\"passes\":1}";
    private const string After = "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":2,\"lowCell\":1,\"passes\":1}";
    private const string Worn = "{\"active\":true,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":3,\"lowCell\":2,\"passes\":12}";
    private const string Dawn = "{\"active\":true,\"dawnActive\":true,\"dawnPasses\":10,\"highCell\":3,\"lowCell\":2,\"passes\":10}";
    private const string East = "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":3,\"lowCell\":2,\"passes\":1}";

    [Fact]
    public void WalkIsEncodedAsDocumented()
    {
        // Both at work at 08:00. 3,286 and 3,528 s of it give 394.3 and 423.4 g, and whole grams are in the baskets.
        static string Cargo(int forage) => $"{{\"firewood\":0,\"fish\":0,\"foraged-food\":{forage},\"grain\":0,\"tools\":0}}";
        Assert.EndsWith(",\"transport\":{\"dispatchTick\":7,\"outcome\":\"assigned\",\"walkers\":["
            + $"{{\"activity\":\"forage\",\"cargo\":{Cargo(394)},\"cells\":[2,1,0],\"departTick\":7,\"edgeElapsedSeconds\":0,\"edgeIndex\":null,"
            + "\"edgeSeconds\":[133,181],\"personId\":1,\"plannedUnits\":432,\"plannedWorkSeconds\":3600,\"stage\":\"work\",\"tool\":false,"
            + "\"usedSeconds\":3600,\"workRemainingSeconds\":314},"
            + $"{{\"activity\":\"forage\",\"cargo\":{Cargo(423)},\"cells\":[2,3],\"departTick\":7,\"edgeElapsedSeconds\":0,\"edgeIndex\":null,"
            + "\"edgeSeconds\":[72],\"personId\":2,\"plannedUnits\":432,\"plannedWorkSeconds\":3600,\"stage\":\"work\",\"tool\":false,"
            + "\"usedSeconds\":3600,\"workRemainingSeconds\":72}],"
            + $"\"wear\":[{Before},{After},{East}]}}}}", Text("morning"));
    }

    [Fact]
    public void EveryHourOfSevenDaysLoadsAndContinues()
    {
        WorldSimulation control = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState resumed = SaveFiles.RoundTrip(control.World);
        for (int hour = 0; hour < 7 * 24; hour++)
        {
            control.Step();
            WalkMaps.With(resumed, WalkMaps.EastAndWest).Step();
            // Each hour goes through a save, so nothing outside it can carry the walk.
            resumed = SaveFiles.RoundTrip(resumed);
            Assert.Equal(WalkMaps.Describe(control.World), WalkMaps.Describe(resumed));
        }

        Assert.Equal(FoundingMaps.Text(control.World), FoundingMaps.Text(resumed));
    }

    [Fact]
    public void WearOfEightKeepsItsFlagThroughASave()
    {
        // Fading from 12 it is still a path. Rising to 8 it is not one yet.
        WorldSimulation fading = WalkMaps.Simulation(WalkMaps.Trail(6), WalkMaps.Once(WalkMaps.Six));
        WorldSimulation rising = WalkMaps.Simulation(WalkMaps.Trail(6), WalkMaps.Once(WalkMaps.Six[..4]));
        fading.Run(48);
        rising.Run(10);
        foreach (var (simulation, wear, planned, morning, seconds, evening) in new[]
        {
            (fading, "2-3:8p", 55UL, "2-3:8p", 62, "2-3:10p"), (rising, "2-3:8", 31UL, "2-3:6", 72, "2-3:8"),
        })
        {
            WorldState loaded = SaveFiles.RoundTrip(simulation.World);
            Assert.Equal(wear, First());
            // The next plan depends on the flag.
            WorldSimulation next = WalkMaps.With(loaded, WalkMaps.Daily((1, Camp + 1)));
            next.Run(planned - loaded.Tick);
            Assert.Equal((morning, seconds), (First(), loaded.Transport.Walkers.Single().EdgeSeconds.Single()));
            // Below 12, more traffic neither closes a path nor opens one.
            next.Run(3);
            Assert.Equal(evening, First());

            string First() => WalkMaps.Wear(loaded).Split(' ')[0];
        }
    }

    [Fact]
    public void OtherWalkersTargetsAndOldPricesLoad()
    {
        // Several lengths of trip, caught on the way.
        WorldSimulation six = WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5),
            WalkMaps.Once((1, Camp + 50), (2, Camp + 49), (5, Camp + 30), (6, Camp + 12), (9, 0), (10, Camp + 1)));
        for (int i = 0; i < 24; i++)
        {
            six.Step();
            Assert.Equal(WalkMaps.Describe(six.World), WalkMaps.Describe(SaveFiles.RoundTrip(six.World)));
        }

        // A path opens while the seventh is out at the old price, and the wear is now heavier than the plan assumed.
        WorldSimulation mixed = WalkMaps.Simulation(WalkMaps.Trail(7), WalkMaps.Script(_ =>
            [.. WalkMaps.Errands(WalkMaps.Six), new WorkOrder(13, Activities.Forage, Camp + 7, 2 * WalkMaps.Errand)]));
        mixed.Run(9);
        WorldState loaded = SaveFiles.RoundTrip(mixed.World);
        Assert.StartsWith("2-3:13p ", WalkMaps.Wear(loaded));
        Assert.Equal(("work", 72), (loaded.Transport.WalkerOf(13)!.Stage, loaded.Transport.WalkerOf(13)!.EdgeSeconds[0]));
        // Another adult could have gone instead. This is the edit that the refusals below build on.
        Assert.Equal(5UL, SaveFiles.Load(Edited("seven", "\"personId\":2", "\"personId\":5")).Transport.Walkers[1].PersonId);
    }

    // "seven" is at 07:00 with both plans made, "one" is the same with person 2 alone. "morning" is an hour later, with
    // both at work. "ford" is at 08:00 on the last, 192 s edge, 72 s in. "worn" is at
    // 09:00 with 12 passes on the first edge. "next-day" is the 07:00 after it. "night" is a midnight.
    [Theory]
    // Wear.
    [InlineData("morning", Before, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":0,\"lowCell\":1,\"passes\":1}")]
    [InlineData("morning", Before + "," + After, Before + "," + Before + "," + After)]
    [InlineData("morning", Before + "," + After, After + "," + Before)]
    [InlineData("morning", Before, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":2,\"lowCell\":0,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":0,\"lowCell\":0,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":1,\"lowCell\":-1,\"passes\":1}")]
    [InlineData("morning", After, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":4,\"lowCell\":3,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":1,\"lowCell\":0,\"passes\":0}")]
    [InlineData("morning", Before, "{\"active\":true,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":1,\"lowCell\":0,\"passes\":5}")]
    [InlineData("morning", Before + ",", "")]
    [InlineData("worn", Worn, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":3,\"lowCell\":2,\"passes\":12}")]
    [InlineData("worn", "\"passes\":12", "\"passes\":61")]
    [InlineData("worn", "\"passes\":12", "\"passes\":13")]
    [InlineData("worn", "\"active\":true,", "")]
    // The dawn of day one is bare. Later the flags follow the same two thresholds, and today's traffic comes on top.
    [InlineData("worn", Worn, "{\"active\":true,\"dawnActive\":false,\"dawnPasses\":2,\"highCell\":3,\"lowCell\":2,\"passes\":12}")]
    [InlineData("worn", Worn, "{\"active\":true,\"dawnActive\":true,\"dawnPasses\":0,\"highCell\":3,\"lowCell\":2,\"passes\":12}")]
    [InlineData("next-day", Dawn, "{\"active\":true,\"dawnActive\":false,\"dawnPasses\":10,\"highCell\":3,\"lowCell\":2,\"passes\":10}")]
    [InlineData("next-day", Dawn, "{\"active\":false,\"dawnActive\":false,\"dawnPasses\":10,\"highCell\":3,\"lowCell\":2,\"passes\":10}")]
    [InlineData("next-day", Dawn, "{\"active\":true,\"dawnActive\":true,\"dawnPasses\":9,\"highCell\":3,\"lowCell\":2,\"passes\":10}")]
    [InlineData("next-day", Dawn, "{\"active\":true,\"dawnActive\":true,\"dawnPasses\":61,\"highCell\":3,\"lowCell\":2,\"passes\":61}")]
    [InlineData("next-day", "\"edgeSeconds\":[62]", "\"edgeSeconds\":[72]")]
    // Edge time.
    [InlineData("ford", "\"edgeElapsedSeconds\":72", "\"edgeElapsedSeconds\":71")]
    [InlineData("ford", "\"edgeElapsedSeconds\":72", "\"edgeElapsedSeconds\":192")]
    [InlineData("ford", "\"edgeElapsedSeconds\":72", "\"edgeElapsedSeconds\":-1")]
    [InlineData("ford", "72,72,192]", "72,72,191]")]
    [InlineData("ford", "72,72,192]", "72,73,192]")]
    [InlineData("ford", "72,72,192]", "72,72]")]
    [InlineData("ford", "72,72,192]", "72,72,0]")]
    [InlineData("ford", "\"edgeIndex\":49", "\"edgeIndex\":48")]
    [InlineData("ford", "\"edgeIndex\":49", "\"edgeIndex\":50")]
    [InlineData("ford", "\"edgeIndex\":49", "\"edgeIndex\":null")]
    [InlineData("ford", "\"usedSeconds\":3600", "\"usedSeconds\":3599")]
    [InlineData("ford", "\"usedSeconds\":3600", "\"usedSeconds\":0")]
    // Position. The walker is 3,750 cm along. Then a resident who should be at camp.
    [InlineData("ford", "\"xCm\":518750", "\"xCm\":518751")]
    [InlineData("ford", "\"xCm\":518750,\"yCm\":5000", "\"xCm\":518750,\"yCm\":5001")]
    [InlineData("ford", "\"xCm\":518750", "\"xCm\":25000")]
    [InlineData("morning", "\"id\":3,\"life\":\"alive\",\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":25000", "\"id\":3,\"life\":\"alive\",\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":25001")]
    // Who walks. Persons 3 and 4 are children and nobody has ID 49.
    [InlineData("seven", "\"personId\":2", "\"personId\":1")]
    [InlineData("seven", "\"personId\":1", "\"personId\":5")]
    [InlineData("seven", "\"personId\":2", "\"personId\":3")]
    [InlineData("seven", "\"personId\":2", "\"personId\":49")]
    [InlineData("seven", "\"personId\":1", "\"personId\":0")]
    // Stage against the clock.
    [InlineData("one", "\"edgeIndex\":0", "\"edgeIndex\":null", "\"stage\":\"outbound\"", "\"stage\":\"done\"")]
    [InlineData("one", "\"edgeIndex\":0", "\"edgeIndex\":null", "\"stage\":\"outbound\"", "\"stage\":\"waiting\"")]
    [InlineData("one", "\"stage\":\"outbound\"", "\"stage\":\"at-camp\"")]
    [InlineData("one", "\"edgeIndex\":0", "\"edgeIndex\":null")]
    [InlineData("one", "\"workRemainingSeconds\":3600", "\"workRemainingSeconds\":3599")]
    [InlineData("ford", "\"workRemainingSeconds\":3600", "\"workRemainingSeconds\":0")]
    [InlineData("morning", "\"workRemainingSeconds\":314", "\"workRemainingSeconds\":313")]
    [InlineData("morning", "\"workRemainingSeconds\":314", "\"workRemainingSeconds\":3601")]
    [InlineData("morning", "\"workRemainingSeconds\":314", "\"workRemainingSeconds\":-1")]
    [InlineData("one", "\"departTick\":7", "\"departTick\":6")]
    [InlineData("one", "\"departTick\":7", "\"departTick\":8")]
    // What it sets out to do. Less than an hour does not give 432 g, and more is not the least time.
    [InlineData("one", "\"plannedUnits\":432", "\"plannedUnits\":433")]
    [InlineData("one", "\"plannedUnits\":432", "\"plannedUnits\":431")]
    [InlineData("one", "\"plannedUnits\":432", "\"plannedUnits\":0")]
    [InlineData("one", "\"activity\":\"forage\"", "\"activity\":\"survey\"")]
    [InlineData("one", "\"activity\":\"forage\"", "\"activity\":\"wood\"")]
    [InlineData("one", "\"tool\":false", "\"tool\":true")]
    [InlineData("one", "\"plannedWorkSeconds\":3600", "\"plannedWorkSeconds\":3601", "\"workRemainingSeconds\":3600", "\"workRemainingSeconds\":3601")]
    // One worker for a cell. Person 1 would go east too.
    [InlineData("seven", "\"cells\":[2,1,0]", "\"cells\":[2,3]", "\"edgeSeconds\":[133,181]", "\"edgeSeconds\":[72]")]
    // The day's dispatch.
    [InlineData("seven", "\"dispatchTick\":7", "\"dispatchTick\":6")]
    [InlineData("seven", "\"dispatchTick\":7", "\"dispatchTick\":null")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"no-adult\"")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"pending\"")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"lazy\"")]
    [InlineData("night", "\"dispatchTick\":null", "\"dispatchTick\":7")]
    [InlineData("night", "\"outcome\":\"pending\"", "\"outcome\":\"no-adult\"")]
    [InlineData("cut-off", "\"outcome\":\"no-task\"", "\"outcome\":\"assigned\"")]
    [InlineData("cut-off", "\"outcome\":\"no-task\"", "\"outcome\":\"pending\"")]
    [InlineData("bare", "\"dispatchTick\":null,\"outcome\":\"pending\"", "\"dispatchTick\":7,\"outcome\":\"no-adult\"")]
    [InlineData("bare", "\"wear\":[]", "\"wear\":[{\"active\":false,\"dawnActive\":false,\"dawnPasses\":0,\"highCell\":3,\"lowCell\":2,\"passes\":1}]")]
    public void OneBrokenRuleIsRefused(string world, params string[] edits) => Refused(Edited(world, edits));

    [Theory]
    [InlineData("[2,3,4]", "[72,72]", true)] // Another legal route at the same hour.
    [InlineData("[2,3]", "[72]", true)]
    [InlineData("[2,3]", "[62]", false)] // No path can exist on the first morning.
    [InlineData("[2,4]", "[72]", false)]
    [InlineData("[3,4]", "[72]", false)] // Not from the camp.
    [InlineData("[2]", "[]", false)]
    [InlineData("[2,3,2]", "[72,72]", false)]
    [InlineData("[2,1,0,-1]", "[133,181,72]", false)]
    [InlineData("[2,3,4,5,6]", "[72,72,72,72]", false)] // Off the map.
    public void SavedRouteMustBeWalkable(string cells, string seconds, bool legal)
    {
        string text = FoundingMaps.Text(Started(WalkMaps.Trail(3), 7));
        AssertLoads(legal, Edited(text, "\"cells\":[2,3,4,5]", "\"cells\":" + cells, "\"edgeSeconds\":[72,72,72]", "\"edgeSeconds\":" + seconds));
    }

    [Fact]
    public void RouteThroughAHardRiverIsRefused()
    {
        // The same edit is legal where the last river can be waded.
        foreach (var (flow, legal) in new[] { (100, true), (10_000, false) })
        {
            WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(3, flow, 5), WalkMaps.Once((1, Camp + 2)));
            simulation.Run(7);
            string[] further = ["\"cells\":[2,3,4]", "\"cells\":[2,3,4,5]", "\"edgeSeconds\":[72,72]", "\"edgeSeconds\":[72,72,192]"];
            AssertLoads(legal, Edited(FoundingMaps.Text(simulation.World), further));
            string worn = "\"wear\":[{\"active\":false,\"dawnActive\":false,\"dawnPasses\":3,\"highCell\":5,\"lowCell\":4,\"passes\":3}]";
            // Ground is bare until the first walk, so old wear needs a later day.
            AssertLoads(false, Edited(FoundingMaps.Text(simulation.World), "\"wear\":[]", worn));
            simulation.Run(15 * 24);
            AssertLoads(legal, Edited(FoundingMaps.Text(simulation.World), "\"wear\":[]", worn), 7 + 15 * 24);
        }
    }

    [Fact]
    public void WearHoldsExactlyTodaysPasses()
    {
        string text = Text("worn");
        AssertLoads(true, Edited(text, Worn, Worn), 9);
        AssertLoads(false, Edited(text, Worn, Worn.Replace("\"passes\":12", "\"passes\":11").Replace("\"active\":true", "\"active\":false")));
        AssertLoads(false, Edited(text, Worn + ",", ""));
    }

    [Fact]
    public void AFullPathDoesNotTellHowManyPassedIt()
    {
        // 46 at dawn and 24 more on the way out stop at 60, which also has to load.
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(24),
            WalkMaps.Daily([.. Enumerable.Range(0, 24).Select(i => ((ulong)(4 * (i / 2) + 1 + i % 2), Camp + 1 + i))]));
        simulation.Run(32);
        WorldState loaded = SaveFiles.RoundTrip(simulation.World);
        Assert.Equal(new Wear(Camp, Camp + 1, 60, true, 46, true), loaded.Transport.Wear[0]);
        simulation.Run(18);
        WalkMaps.With(loaded, WalkMaps.Daily([.. Enumerable.Range(0, 24).Select(i => ((ulong)(4 * (i / 2) + 1 + i % 2), Camp + 1 + i))])).Run(18);
        Assert.Equal(FoundingMaps.Text(simulation.World), FoundingMaps.Text(loaded));
    }

    [Fact]
    public void RefusedWalkLeavesTheLiveHostAlone()
    {
        using var folder = new TemporaryFolder();
        string path = folder.File("world.society");
        byte[] bad = Edited("ford", "\"xCm\":518750", "\"xCm\":518751");
        File.WriteAllBytes(path, bad);
        var host = new WorldHost(WalkMaps.Simulation(WalkMaps.Trail(1)));
        for (int i = 0; i < 8; i++)
        {
            host.TryStep();
        }

        host.Watch(2);
        IWorldView view = host.Current;
        string before = host.Digest().Root;
        Assert.Equal(SaveErrors.InvalidState, Assert.Throws<SaveException>(() => new SaveSlot(path).Resume()).Code);

        Assert.Same(view, host.Current);
        Assert.Equal((before, 2UL, true), (host.Digest().Root, host.Watching!.Value, host.IsPaused));
        Assert.Equal(2, view.WalksThrough(new BoundsCm(0, 0, 40_000, 10_000), 0, 256).Rows.Count);
        Assert.Equal(bad, File.ReadAllBytes(path));
        Assert.True(host.TryStep());
        Assert.Equal(2UL, host.Stop!.Walk.Id);
    }

    private static WorldState Started(TerrainMap map, ulong ticks)
    {
        WorldSimulation simulation = WalkMaps.Simulation(map, WalkMaps.Once((1, map.WidthCells - 1)));
        simulation.Run(ticks);
        return simulation.World;
    }

    private static string Text(string world)
    {
        WorldSimulation simulation = world switch
        {
            "ford" => WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once((1, Camp + 50))),
            "worn" => WalkMaps.Simulation(WalkMaps.Trail(6), WalkMaps.Once(WalkMaps.Six)),
            "next-day" => WalkMaps.Simulation(WalkMaps.Trail(6), WalkMaps.Script(day => WalkMaps.Errands(day == 1 ? WalkMaps.Six : [(1, Camp + 1)]))),
            "one" => WalkMaps.Simulation(WalkMaps.Trail(1), WalkMaps.Once((2, Camp + 1))),
            "cut-off" => WalkMaps.Simulation(WalkMaps.CutOff),
            "bare" => WorldSimulation.CreateStandard(new WorldState(42, WalkMaps.Trail(1))),
            _ => WalkMaps.Simulation(WalkMaps.Trail(1)),
        };
        simulation.Run(world switch { "seven" or "one" => 7, "worn" => 9, "night" => 24, "next-day" => 31, _ => 8 });
        return FoundingMaps.Text(simulation.World);
    }

    private static byte[] Edited(string nameOrState, params string[] edits)
    {
        string text = nameOrState.StartsWith('{') ? nameOrState : Text(nameOrState);
        foreach (string[] edit in edits.Chunk(2))
        {
            Assert.True(text.Split(edit[0]).Length == 2, $"'{edit[0]}' must appear once in {text}");
            text = text.Replace(edit[0], edit[1]);
        }

        // A slip in an edit would be refused for the wrong reason.
        using JsonDocument parsed = JsonDocument.Parse(text);
        return SaveContainer.Pack(Encoding.UTF8.GetBytes(text));
    }

    private static void AssertLoads(bool legal, byte[] file, ulong tick = 7)
    {
        if (legal)
        {
            Assert.Equal(tick, SaveFiles.Load(file).Tick);
        }
        else
        {
            Refused(file);
        }
    }

    private static void Refused(byte[] file)
    {
        Exception? error = Record.Exception(() => SaveFiles.Load(file));
        Assert.True(error is SaveException { Code: SaveErrors.InvalidState }, $"Expected invalid-state but got: {error?.Message ?? "a loaded world"}");
        Assert.Contains("transport", error!.Message);
    }
}
