using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Walks that cross between processes, through the replay probe's scripted orders and the normal runner.</summary>
public sealed class WalkProcessTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Each save falls where a loader could lose something: trips just planned, people on the way, a path fading at 8,
    // and a discounted trip under way.
    [Theory]
    [InlineData("repeat", 7, 8, 48, 152)]
    [InlineData("long", 8, 10)]
    public async Task ResumedWalkMatchesAnUninterruptedRun(string name, params int[] ticks)
    {
        var control = await Probe("control", "walk-control", name);
        Assert.Equal((0, ""), (control.ExitCode, control.Error));
        string[] expected = Lines(control.Output);
        byte[] final = await Final("control");

        await Task.WhenAll(ticks.Select(async tick =>
        {
            string save = _folder.File($"{tick}.society");
            var writer = await Probe($"writer-{tick}", "walk-write", name, $"{tick}", save);
            var reader = await Probe($"reader-{tick}", "walk-read", name, save);
            Assert.Equal((0, "", 0, ""), (writer.ExitCode, writer.Error, reader.ExitCode, reader.Error));
            int from = Array.FindIndex(expected, line => line.StartsWith($"tick={tick} "));
            Assert.Equal(expected[from], Lines(writer.Output).Single());
            Assert.Equal(expected[from..], Lines(reader.Output));
            Assert.Equal(final, await Final($"reader-{tick}"));
        }));

        // Worked out by hand from 72 s for an edge, 192 s with the ford, and 133 + 181 s to the forest, or 114 + 154 s by path.
        string[] facts = [.. expected.Select(line => line[..line.IndexOf(" root=")])];
        Assert.Equal(name == "long" ? LongFacts() : RepeatFacts(), facts);
        Assert.All(expected, line => Assert.Matches(" root=[0-9a-f]{64} core=\\S+ history=\\S+ settlements=\\S+ terrain=\\S+ transport=[0-9a-f]{64}$", line));
    }

    [Fact]
    public async Task ProbeRefusesUnknownWalks()
    {
        foreach (string[] arguments in new string[][] { ["walk-control", "sideways"], ["walk-write", "long", "x", "a.society"], ["walk-write", "long", "169", "a.society"], ["walk-read", "long"] })
        {
            var result = await Probe("usage", arguments);
            Assert.Equal((2, ""), (result.ExitCode, result.Output));
            Assert.Contains("walk-control NAME", result.Error);
        }
    }

    [Fact]
    public async Task RunnerShowsAPersonBeforeAndAfterASave()
    {
        string save = _folder.File("walk.society");
        new SaveSlot(save).Write(FoundingMaps.Founded(WalkMaps.Trail(1), ticks: 8));
        var surveying = await HeadlessRunnerTests.RunAsync("--load", save, "--person", "1");
        var home = await HeadlessRunnerTests.RunAsync("--load", save, "--ticks", "9", "--person", "1");
        var child = await HeadlessRunnerTests.RunAsync("--load", save, "--person", "3");
        var nobody = await HeadlessRunnerTests.RunAsync("--load", save, "--person", "49");

        Assert.Equal(
        [
            "dispatch=assigned tick=8 dispatchTick=7 walkers=1,2",
            "person=1 activity=survey position=5000,5000 household=1 camp=2,0",
            "walk=0,0 departTick=7 route=25000,5000;15000,5000;5000,5000 remaining=5000,5000;15000,5000;25000,5000",
            "seconds outward=314 survey=3600 trip=4228 travelled=314 surveyed=3286 used=3600 left=628 daily=28800",
        ], Lines(surveying.Output)[^4..]);
        Assert.Contains("person=1 activity=done position=25000,5000 ", home.Output);
        Assert.Contains(" remaining=none", home.Output);
        Assert.Contains(" travelled=628 surveyed=3600 used=4228 left=0 ", home.Output);
        Assert.Equal(["person=3 activity=at-camp position=25000,5000 household=1 camp=2,0", "walk=none"], Lines(child.Output)[^2..]);
        Assert.Equal("person=49 absent", Lines(nobody.Output)[^1]);
    }

    [Fact]
    public async Task TerrainScenarioIsTheRunnersDefault()
    {
        string[] region = ["--seed", "42", "--width", "64", "--height", "48", "--ticks", "24", "--founding", "--person", "1"];
        var implicitly = await HeadlessRunnerTests.RunAsync(region);
        var terrain = await HeadlessRunnerTests.RunAsync([.. region, "--scenario", "terrain"]);
        Assert.Equal((0, ""), (terrain.ExitCode, terrain.Error));
        Assert.Equal(implicitly, terrain);
        Assert.Equal(["founding=no-attempt", "dispatch=pending tick=24 dispatchTick=none walkers=none", "person=1 absent"], Lines(terrain.Output)[^3..]);
    }

    private static string[] LongFacts()
    {
        string once = string.Join(";", Enumerable.Range(2, 49).Select(c => $"{c}-{c + 1}:1"));
        string home = string.Join(";", Enumerable.Range(2, 50).Select(c => $"{c}-{c + 1}:2"));
        string away = string.Join(";", Enumerable.Range(2, 50).Select(c => $"{c}-{c + 1}:{(c <= 5 ? 1 : 2)}"));
        return
        [
            "tick=7 outcome=assigned walkers=1:outbound:0:0:3600:0@25000,5000 wear=none",
            $"tick=8 outcome=assigned walkers=1:outbound:49:72:3600:3600@518750,5000 wear={once}",
            $"tick=9 outcome=assigned walkers=1:survey:-:0:120:7200@525000,5000 wear={once};51-52:1",
            $"tick=10 outcome=assigned walkers=1:return:3:48:0:10800@58334,5000 wear={away}",
            $"tick=11 outcome=assigned walkers=1:done:-:0:0:11040@25000,5000 wear={home}",
            "tick=24 outcome=pending walkers=none wear=none",
            "tick=31 outcome=no-adult walkers=none wear=none",
            "tick=168 outcome=pending walkers=none wear=none",
        ];
    }

    private static string[] RepeatFacts()
    {
        return
        [
            $"tick=7 outcome=assigned walkers={Six("outbound:0:0:3600:0@25000,5000")} wear=none",
            $"tick=8 outcome=assigned walkers={Six("survey:-:0:72:3600@35000,5000")} wear=2-3:6",
            $"tick=9 outcome=assigned walkers={Six("done:-:0:0:3744@25000,5000")} wear=2-3:12p",
            "tick=24 outcome=pending walkers=none wear=2-3:10p",
            $"tick=31 outcome=assigned walkers={Two("outbound:0:0:3600:0@25000,5000")} wear=2-3:10p",
            $"tick=32 outcome=assigned walkers={Two("survey:-:0:314:3600@5000,5000")} wear=0-1:2;1-2:2;2-3:10p",
            "tick=48 outcome=pending walkers=none wear=0-1:2;1-2:2;2-3:8p",
            "tick=72 outcome=pending walkers=none wear=0-1:4;1-2:4;2-3:6p",
            "tick=96 outcome=pending walkers=none wear=0-1:6;1-2:6;2-3:4",
            "tick=120 outcome=pending walkers=none wear=0-1:8;1-2:8;2-3:2",
            $"tick=127 outcome=assigned walkers={Two("outbound:0:0:3600:0@25000,5000")} wear=0-1:8;1-2:8;2-3:2",
            $"tick=128 outcome=assigned walkers={Two("survey:-:0:314:3600@5000,5000")} wear=0-1:10;1-2:10;2-3:2",
            "tick=144 outcome=pending walkers=none wear=0-1:10p;1-2:10p",
            $"tick=151 outcome=assigned walkers={Two("outbound:0:0:3600:0@25000,5000")} wear=0-1:10p;1-2:10p",
            $"tick=152 outcome=assigned walkers={Two("survey:-:0:268:3600@5000,5000")} wear=0-1:12p;1-2:12p",
            "tick=168 outcome=pending walkers=none wear=0-1:12p;1-2:12p",
        ];

        static string Six(string state) => string.Join(";", new[] { 1, 2, 5, 6, 9, 10 }.Select(id => $"{id}:{state}"));
        static string Two(string state) => $"1:{state};2:{state}";
    }

    private Task<byte[]> Final(string folder) =>
        File.ReadAllBytesAsync(_folder.File($"{folder}/final.json"), TestContext.Current.CancellationToken);

    private Task<(int ExitCode, string Output, string Error)> Probe(string folder, params string[] arguments) =>
        HeadlessRunnerTests.RunAsync(
            "Society.ReplayProbe.dll", Directory.CreateDirectory(_folder.File(folder)).FullName, arguments);

    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
