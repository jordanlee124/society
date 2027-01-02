using System.Text.RegularExpressions;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Walks that cross between processes, through the replay probe's scripted orders and the normal runner.</summary>
public sealed class WalkProcessTests : IDisposable
{
    private static readonly int[] Six = [1, 2, 5, 6, 9, 10];

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Each save falls where a loader could lose something: trips just planned, people on the way, a path fading at 8, and a
    // discounted trip under way. The worked camp is saved before and on the July and October boundaries, in the middle of
    // the harvest and with a catch on the way home, and the shortage on day 100 of its episode.
    [Theory]
    [InlineData("repeat", 7, 8, 48, 152)]
    [InlineData("long", 8, 10)]
    [InlineData("worked", 1752, 3624, 4343, 4344, 4353, 6551, 6552)]
    [InlineData("worked-dry", 4343, 4344)]
    [InlineData("worked-fish", 10)]
    [InlineData("shortage", 2400)]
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
        // The worked camp follows its table.
        string[] facts = name switch
        {
            "repeat" => RepeatFacts(),
            "long" => LongFacts(),
            "worked" =>
            [
                "tick=24 .* stock=32000,0,0,143280,1 events=1:settlement-founded:best-viable-site root", "tick=144 .* stock=0,0,0,139680,1 events=1:settlement-founded:best-viable-site;2:shortage-started:fuel ",
                "tick=1728 .* stock=0,0,0,45000,1 .*;3:shortage-started:food ", "tick=1752 .* stock=0,0,0,43080,1 ", "tick=3624 .* stock=0,0,0,4499,1 ",
                "tick=3648 .* stock=0,0,0,2579,1 ", "tick=4344 .* stock=0,0,0,0,1 ", "tick=4353 .* stock=0,0,0,0,1 .*;4:first-harvest:cut ",
                "tick=4354 .* stock=0,0,0,9600,1 ", "tick=4368 .* stock=0,0,0,7680,1 ",
            ],
            "worked-dry" => ["tick=4354 .* stock=0,0,0,4800,1 ", "tick=4368 .* stock=0,0,0,2880,1 "],
            // 74 of 86 s along the edge from the shore at 15,000.
            "worked-fish" => ["tick=10 outcome=assigned walkers=1:return:0:74:0:10800@23604,5000;", "tick=11 .* stock=\\d+,1330,0,"],
            _ =>
            [
                "tick=96 .* events=1:settlement-founded:best-viable-site root", "tick=120 .*;2:shortage-started:fuel root", "tick=3120 .*;2:shortage-started:fuel root",
                "tick=3144 .*;2:shortage-started:fuel;3:shortage-ended:fuel root",
            ],
        };
        if (name is "repeat" or "long")
        {
            Assert.Equal(facts, expected.Select(line => line[..line.IndexOf(" stock=")]));
        }
        else
        {
            Assert.All(facts, fact => Assert.Single(expected, line => Regex.IsMatch(line, "^" + fact)));
        }

        Assert.All(expected, line => Assert.Matches(" root=[0-9a-f]{64} core=\\S+ environment=\\S+ history=\\S+ settlements=\\S+ terrain=\\S+ transport=[0-9a-f]{64}$", line));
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
        WorldSimulation morning = WalkMaps.Simulation(WalkMaps.Trail(1));
        morning.Run(8);
        new SaveSlot(save).Write(morning.World);
        string[] person = ["--load", save, "--person"];
        var working = await HeadlessRunnerTests.RunAsync([.. person, "1"]);
        var child = await HeadlessRunnerTests.RunAsync([.. person, "3"]);
        var nobody = await HeadlessRunnerTests.RunAsync([.. person, "49"]);
        // Continued by the standard rules, which finish trips that somebody else planned.
        var home = await HeadlessRunnerTests.RunAsync("--load", save, "--ticks", "9", "--person", "1");

        Assert.Equal((0, ""), (working.ExitCode, working.Error));
        Assert.Contains("dispatch=assigned tick=8 dispatchTick=7 walkers=1,2", Lines(working.Output));
        string trip = string.Join(' ', Lines(working.Output)[^3..]);
        foreach (string part in new[]
        {
            "person=1", "stage=work", "activity=forage", "position=5000,5000", "household=1", "camp=2,0", "walk=0,0", "departTick=7",
            "route=25000,5000;15000,5000;5000,5000", "remaining=5000,5000;15000,5000;25000,5000",
            "outward=314", "work=3600", "trip=4228", "travelled=314", "worked=3286", "used=3600", "left=628", "daily=28800",
        })
        {
            Assert.Contains(part, trip.Split(' '));
        }

        string done = string.Join(' ', Lines(home.Output)[^3..]);
        foreach (string part in new[] { "stage=done", "position=25000,5000", "remaining=none", "travelled=628", "worked=3600", "used=4228", "left=0" })
        {
            Assert.Contains(part, done.Split(' '));
        }

        Assert.StartsWith("person=3 ", Lines(child.Output)[^2]);
        Assert.Contains("stage=at-camp", Lines(child.Output)[^2].Split(' '));
        Assert.Equal("walk=none", Lines(child.Output)[^1]);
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
            $"tick=9 outcome=assigned walkers=1:work:-:0:120:7200@525000,5000 wear={once};51-52:1",
            $"tick=10 outcome=assigned walkers=1:return:3:48:0:10800@58334,5000 wear={away}",
            $"tick=11 outcome=assigned walkers=1:done:-:0:0:11040@25000,5000 wear={home}",
            "tick=24 outcome=pending walkers=none wear=none",
            "tick=31 outcome=no-task walkers=none wear=none",
            "tick=168 outcome=pending walkers=none wear=none",
        ];
    }

    private static string[] RepeatFacts()
    {
        string[] first = [.. Enumerable.Range(1, 6).Select(edges => Six[edges - 1] + ":done:-:0:0:" + (edges * 144 + 3_600) + "@25000,5000")];
        string[] working = [.. Enumerable.Range(1, 6).Select(edges => $"{Six[edges - 1]}:work:-:0:{edges * 72}:3600@{25_000 + edges * 10_000},5000")];
        string leaving = "walkers=1:outbound:0:0:3600:0@25000,5000;2:outbound:0:0:3600:0@25000,5000";
        return
        [
            $"tick=7 outcome=assigned walkers={string.Join(";", Six.Select(id => id + ":outbound:0:0:3600:0@25000,5000"))} wear=none",
            $"tick=8 outcome=assigned walkers={string.Join(";", working)} wear=2-3:6;3-4:5;4-5:4;5-6:3;6-7:2;7-8:1",
            $"tick=9 outcome=assigned walkers={string.Join(";", first)} wear=2-3:12p;3-4:10;4-5:8;5-6:6;6-7:4;7-8:2",
            "tick=24 outcome=pending walkers=none wear=2-3:10p;3-4:8;4-5:6;5-6:4;6-7:2",
            $"tick=31 outcome=assigned {leaving} wear=2-3:10p;3-4:8;4-5:6;5-6:4;6-7:2",
            // 198 s to the wetland and 246 s more to the forest. Wetland costs 324 s, so (72 + 324) / 2 and (324 + 168) / 2.
            $"tick=32 outcome=assigned {Two(444, 198)} wear=0-1:1;1-2:2;2-3:10p;3-4:8;4-5:6;5-6:4;6-7:2",
            "tick=48 outcome=pending walkers=none wear=1-2:2;2-3:8p;3-4:6;4-5:4;5-6:2",
            "tick=72 outcome=pending walkers=none wear=1-2:4;2-3:6p;3-4:4;4-5:2",
            "tick=96 outcome=pending walkers=none wear=1-2:6;2-3:4;3-4:2",
            "tick=120 outcome=pending walkers=none wear=1-2:8;2-3:2",
            $"tick=127 outcome=assigned {leaving} wear=1-2:8;2-3:2",
            $"tick=128 outcome=assigned {Two(444, 198)} wear=0-1:1;1-2:10;2-3:2",
            "tick=144 outcome=pending walkers=none wear=1-2:10p",
            $"tick=151 outcome=assigned {leaving} wear=1-2:10p",
            // 198 × 0.85 = 168.3 by path.
            $"tick=152 outcome=assigned {Two(415, 169)} wear=0-1:1;1-2:12p",
            "tick=168 outcome=pending walkers=none wear=1-2:12p",
        ];

        static string Two(int west, int near) => $"walkers=1:work:-:0:{west}:3600@5000,5000;2:work:-:0:{near}:3600@15000,5000";
    }

    private Task<byte[]> Final(string folder) =>
        File.ReadAllBytesAsync(_folder.File($"{folder}/final.json"), TestContext.Current.CancellationToken);

    private Task<(int ExitCode, string Output, string Error)> Probe(string folder, params string[] arguments) =>
        HeadlessRunnerTests.RunAsync(
            "Society.ReplayProbe.dll", Directory.CreateDirectory(_folder.File(folder)).FullName, arguments);

    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
