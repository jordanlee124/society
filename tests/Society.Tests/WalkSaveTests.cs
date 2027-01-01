using System.Text;
using System.Text.Json;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Saving, continuing and refusing walks, from "Saved walking data" in docs/walking.md.</summary>
public class WalkSaveTests
{
    private const int Camp = WalkMaps.Camp;
    private const string Before = "{\"active\":false,\"highCell\":1,\"lowCell\":0,\"passes\":1}";
    private const string After = "{\"active\":false,\"highCell\":2,\"lowCell\":1,\"passes\":1}";

    [Fact]
    public void WalkIsEncodedAsDocumented()
    {
        // Two walkers at 08:00, one surveying and one about to leave.
        Assert.EndsWith(",\"transport\":{\"dispatchTick\":7,\"outcome\":\"assigned\",\"walkers\":["
            + "{\"cells\":[2,1,0],\"departTick\":7,\"edgeElapsedSeconds\":0,\"edgeIndex\":null,\"edgeSeconds\":[133,181],\"personId\":1,"
            + "\"stage\":\"survey\",\"surveyRemainingSeconds\":314,\"usedSeconds\":3600},"
            + "{\"cells\":[2,1,0],\"departTick\":8,\"edgeElapsedSeconds\":0,\"edgeIndex\":0,\"edgeSeconds\":[133,181],\"personId\":2,"
            + "\"stage\":\"outbound\",\"surveyRemainingSeconds\":3600,\"usedSeconds\":0}],"
            + $"\"wear\":[{Before},{After}]}}}}", Text("morning"));
    }

    [Fact]
    public void EveryHourOfSevenDaysLoadsAndContinues()
    {
        WorldSimulation control = WalkMaps.Simulation(WalkMaps.Trail(1));
        WorldState resumed = SaveFiles.RoundTrip(control.World);
        for (int hour = 0; hour < 7 * 24; hour++)
        {
            control.Step();
            WorldSimulation.CreateStandard(resumed).Step();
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
        WorldSimulation fading = WalkMaps.Simulation(WalkMaps.Trail(1),
            WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7), (9, 7), (10, 7)));
        WorldSimulation rising = WalkMaps.Simulation(WalkMaps.Trail(1),
            WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7)));
        fading.Run(48);
        rising.Run(10);
        foreach (var (simulation, wear, planned, morning, seconds, evening) in new[]
        {
            (fading, "2-3:8p", 55UL, "2-3:8p", 62, "2-3:10p"), (rising, "2-3:8", 31UL, "2-3:6", 72, "2-3:8"),
        })
        {
            WorldState loaded = SaveFiles.RoundTrip(simulation.World);
            Assert.Equal(wear, WalkMaps.Wear(loaded));
            // The next plan depends on the flag.
            var next = new WorldSimulation(loaded, [new WalkingSystem((tick, _, _) => new MorningOrders([new WalkOrder(1, tick)], Camp + 1))]);
            next.Run(planned - loaded.Tick);
            Assert.Equal((morning, seconds), (WalkMaps.Wear(loaded), loaded.Transport.Walkers.Single().EdgeSeconds.Single()));
            // Below 12, more traffic neither closes a path nor opens one.
            next.Run(3);
            Assert.Equal(evening, WalkMaps.Wear(loaded));
        }
    }

    [Fact]
    public void OtherWalkersTargetsAndOldPricesLoad()
    {
        // Six walkers to grass, caught on the way.
        WorldSimulation six = WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5),
            WalkMaps.Once(Camp + 50, (1, 7), (2, 7), (5, 7), (6, 8), (9, 8), (10, 9)));
        for (int i = 0; i < 24; i++)
        {
            six.Step();
            Assert.Equal(WalkMaps.Describe(six.World), WalkMaps.Describe(SaveFiles.RoundTrip(six.World)));
        }

        // A path opens while the sixth is out at the old price, and the wear is now heavier than the plan assumed.
        WorldSimulation mixed = WalkMaps.Simulation(WalkMaps.Trail(1),
            WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7), (9, 7), (10, 8), (13, 8)));
        mixed.Run(9);
        Assert.Equal("2-3:12p", WalkMaps.Wear(SaveFiles.RoundTrip(mixed.World)));
        // Another adult could have gone instead. This is the edit that the refusals below build on.
        Assert.Equal(5UL, SaveFiles.Load(Edited("seven", "\"personId\":2", "\"personId\":5")).Transport.Walkers[1].PersonId);
    }

    // "seven" is at 07:00 with both plans made. "morning" is an hour later. "ford" is at 08:00 on the last, 192 s edge,
    // 72 s in. "worn" is at 09:00 with 12 passes. "night" is the midnight after.
    [Theory]
    // Wear.
    [InlineData("morning", Before, "{\"active\":false,\"highCell\":0,\"lowCell\":1,\"passes\":1}")]
    [InlineData("morning", Before + "," + After, Before + "," + Before + "," + After)]
    [InlineData("morning", Before + "," + After, After + "," + Before)]
    [InlineData("morning", Before, "{\"active\":false,\"highCell\":2,\"lowCell\":0,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"highCell\":0,\"lowCell\":0,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"highCell\":1,\"lowCell\":-1,\"passes\":1}")]
    [InlineData("morning", After, "{\"active\":false,\"highCell\":4,\"lowCell\":3,\"passes\":1}")]
    [InlineData("morning", Before, "{\"active\":false,\"highCell\":1,\"lowCell\":0,\"passes\":0}")]
    [InlineData("morning", Before, "{\"active\":true,\"highCell\":1,\"lowCell\":0,\"passes\":5}")]
    [InlineData("worn", "\"active\":true", "\"active\":false")]
    [InlineData("worn", "\"passes\":12", "\"passes\":61")]
    [InlineData("worn", "\"active\":true,", "")]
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
    [InlineData("seven", "\"edgeIndex\":null", "\"edgeIndex\":0", "\"stage\":\"waiting\"", "\"stage\":\"outbound\"")]
    [InlineData("seven", "\"edgeIndex\":0", "\"edgeIndex\":null", "\"stage\":\"outbound\"", "\"stage\":\"waiting\"")]
    [InlineData("seven", "\"stage\":\"waiting\"", "\"stage\":\"done\"")]
    [InlineData("seven", "\"stage\":\"waiting\"", "\"stage\":\"at-camp\"")]
    [InlineData("morning", "\"stage\":\"survey\"", "\"stage\":\"return\"")]
    [InlineData("morning", "\"surveyRemainingSeconds\":314", "\"surveyRemainingSeconds\":313")]
    [InlineData("morning", "\"edgeIndex\":0", "\"edgeIndex\":null", "\"stage\":\"outbound\"", "\"stage\":\"waiting\"")]
    [InlineData("seven", "\"departTick\":8", "\"departTick\":6")]
    [InlineData("seven", "\"departTick\":8", "\"departTick\":16")] // Two trips of an hour fit, this one does not.
    // The day's dispatch.
    [InlineData("seven", "\"dispatchTick\":7", "\"dispatchTick\":6")]
    [InlineData("seven", "\"dispatchTick\":7", "\"dispatchTick\":null")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"no-adult\"")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"pending\"")]
    [InlineData("seven", "\"outcome\":\"assigned\"", "\"outcome\":\"lazy\"")]
    [InlineData("night", "\"dispatchTick\":null", "\"dispatchTick\":7")]
    [InlineData("night", "\"outcome\":\"pending\"", "\"outcome\":\"no-adult\"")]
    [InlineData("cut-off", "\"outcome\":\"no-reachable-wood\"", "\"outcome\":\"assigned\"")]
    [InlineData("cut-off", "\"outcome\":\"no-reachable-wood\"", "\"outcome\":\"pending\"")]
    [InlineData("bare", "\"dispatchTick\":null,\"outcome\":\"pending\"", "\"dispatchTick\":7,\"outcome\":\"no-adult\"")]
    [InlineData("bare", "\"wear\":[]", "\"wear\":[{\"active\":false,\"highCell\":3,\"lowCell\":2,\"passes\":1}]")]
    public void OneBrokenRuleIsRefused(string world, params string[] edits) => Refused(Edited(world, edits));

    [Theory]
    [InlineData("[2,3,4]", "[72,72]", true)] // Another legal route at the same hour.
    [InlineData("[2,3]", "[72]", true)]
    [InlineData("[2,3]", "[62]", true)] // The price of a path, which may have faded since.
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
            WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(3, flow, 5), WalkMaps.Once(Camp + 2, (1, 7)));
            simulation.Run(7);
            string[] further = ["\"cells\":[2,3,4]", "\"cells\":[2,3,4,5]", "\"edgeSeconds\":[72,72]", "\"edgeSeconds\":[72,72,192]"];
            AssertLoads(legal, Edited(FoundingMaps.Text(simulation.World), further));
            string worn = "\"wear\":[{\"active\":false,\"highCell\":5,\"lowCell\":4,\"passes\":3}]";
            // Ground is bare until the first walk, so old wear needs a later day.
            AssertLoads(false, Edited(FoundingMaps.Text(simulation.World), "\"wear\":[]", worn));
            simulation.Run(15 * 24);
            AssertLoads(legal, Edited(FoundingMaps.Text(simulation.World), "\"wear\":[]", worn), 7 + 15 * 24);
        }
    }

    [Theory]
    [InlineData("\"wear\":[{\"active\":true,\"highCell\":3,\"lowCell\":2,\"passes\":12}]", true)]
    [InlineData("\"wear\":[{\"active\":false,\"highCell\":3,\"lowCell\":2,\"passes\":11}]", false)]
    [InlineData("\"wear\":[]", false)]
    public void WearHoldsAtLeastTodaysPasses(string wear, bool legal)
    {
        WorldSimulation simulation = WalkMaps.Simulation(WalkMaps.Trail(1),
            WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7), (9, 7), (10, 7)));
        simulation.Run(9);
        AssertLoads(legal, Edited(FoundingMaps.Text(simulation.World),
            "\"wear\":[{\"active\":true,\"highCell\":3,\"lowCell\":2,\"passes\":12}]", wear), 9);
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
        Assert.Single(view.WalksThrough(new BoundsCm(0, 0, 40_000, 10_000), 0, 256).Rows);
        Assert.Equal(bad, File.ReadAllBytes(path));
        Assert.True(host.TryStep());
        Assert.Equal(2UL, host.Stop!.Walk.Id);
    }

    private static WorldState Started(TerrainMap map, ulong ticks)
    {
        WorldSimulation simulation = WalkMaps.Simulation(map, WalkMaps.Once(map.WidthCells - 1, (1, 7)));
        simulation.Run(ticks);
        return simulation.World;
    }

    private static string Text(string world)
    {
        WorldSimulation simulation = world switch
        {
            "ford" => WalkMaps.Simulation(WalkMaps.Trail(50, 100, 5), WalkMaps.Once(Camp + 50, (1, 7))),
            "worn" => WalkMaps.Simulation(WalkMaps.Trail(1), WalkMaps.Once(Camp + 1, (1, 7), (2, 7), (5, 7), (6, 7), (9, 7), (10, 7))),
            "cut-off" => WalkMaps.Simulation(WalkMaps.CutOff),
            "bare" => WorldSimulation.CreateStandard(new WorldState(42, WalkMaps.Trail(1))),
            _ => WalkMaps.Simulation(WalkMaps.Trail(1)),
        };
        simulation.Run(world switch { "seven" => 7, "worn" => 9, "night" => 24, _ => 8 });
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
