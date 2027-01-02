using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Founding through the normal runner, each time in a fresh process.</summary>
public sealed class FoundingProcessTests : IDisposable
{
    private const string NoAttempt = "founding=no-attempt";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Seeds chosen with the second calculation in FoundingMaps, which the test repeats.
    [Theory]
    [InlineData(42, 64, 48, true)]
    [InlineData(32, 64, 48, false)]
    [InlineData(0, 2, 1, false)]
    public async Task ResumedFoundingMatchesAnUninterruptedRun(ulong seed, int width, int height, bool succeeds)
    {
        FoundingSurvey survey = FoundingMaps.Expected(seed, TerrainGenerator.Generate(seed, width, height, new TerrainSettings()));
        Assert.Equal(succeeds, survey.Winner is not null);
        string[] region = ["--scenario", "founders", "--seed", $"{seed}", "--width", $"{width}", "--height", $"{height}"];
        var control = await Run([.. region, "--ticks", "168", "--founding", "--dump", _folder.File("control")]);
        Assert.Equal((0, ""), (control.ExitCode, control.Error));
        string[] later = FoundingLines(control.Output);
        // By then the camp has worked and eaten, so its stock only has to agree between the runs.
        Assert.Equal(Report(survey, 168)[..^1], later[..^1]);
        Assert.StartsWith($"current tick=168 settlements={(succeeds ? 1 : 0)} ", later[^1]);

        foreach (int tick in new[] { 0, 6 })
        {
            string save = _folder.File($"{tick}.society");
            string direct = _folder.File($"direct-{tick}");
            string loaded = _folder.File($"loaded-{tick}");
            var writer = await Run([.. region, "--ticks", $"{tick}", "--founding", "--save", save, "--dump", direct]);
            var query = await Run("--load", save, "--founding", "--dump", loaded);
            var resumed = await Run("--load", save, "--founding", "--ticks", "168", "--dump", loaded);

            Assert.All([writer, query, resumed], r => Assert.Equal((0, ""), (r.ExitCode, r.Error)));
            Assert.Equal(Report(survey, tick), FoundingLines(writer.Output));
            Assert.Equal(Report(survey, tick), FoundingLines(query.Output));
            Assert.Equal(later, FoundingLines(resumed.Output));
            Assert.Equal(await Read($"direct-{tick}/tick-{tick}.json"), await Read($"loaded-{tick}/tick-{tick}.json"));
            string final = await Read($"loaded-{tick}/tick-168.json");
            Assert.Equal(await Read("control/tick-168.json"), final);
            Assert.Equal(2, final.Split(succeeds ? "\"settlement-founded\"" : "\"founding-failed\"").Length);
        }
    }

    [Fact]
    public async Task ReportsHaveTheDocumentedLines()
    {
        string river = Save("river", FoundingMaps.Founded(FoundingMaps.SmallRiver, ticks: 6));
        string lone = Save("lone", FoundingMaps.Founded(FoundingMaps.OneSurvivor));
        string sea = Save("sea", FoundingMaps.Founded(FoundingMaps.AllSea));

        var founded = await Run("--load", river, "--founding");
        Assert.Equal(
        [
            "founding=settlement-founded reason=best-viable-site tick=0 settlement=1 cell=0,0 eligible=3",
            "rejected water=0 ground=0 occupied=0 no-water=0 no-wood=0",
            "opening firewood=288000 fish=0 foraged-food=0 grain=1728000 tools=12",
            "winner=0,0 foundingPpm=744000 geographyPpm=680000 waterPpm=1000000 foodPpm=600000 groundPpm=1000000 tradePpm=0 floodRiskPpm=0 woodPpm=1000000 woodDistanceCm=20000",
            "runnerUp=1,0 foundingPpm=732000 geographyPpm=665000 waterPpm=950000 foodPpm=600000 groundPpm=1000000 tradePpm=0 floodRiskPpm=0 woodPpm=1000000 woodDistanceCm=10000",
            "current tick=6 settlements=1 households=12 people=48 firewood=288000 fish=0 foraged-food=0 grain=1728000 tools=12",
        ], FoundingLines(founded.Output));
        Assert.Equal("runnerUp=none", FoundingLines((await Run("--load", lone, "--founding")).Output)[4]);
        Assert.Equal(
        [
            "founding=founding-failed reason=no-viable-site tick=0 settlement=none cell=none eligible=0",
            "rejected water=6 ground=0 occupied=0 no-water=0 no-wood=0",
            "opening firewood=0 fish=0 foraged-food=0 grain=0 tools=0",
            "winner=none",
            "runnerUp=none",
            "current tick=0 settlements=0 households=0 people=0 firewood=0 fish=0 foraged-food=0 grain=0 tools=0",
        ], FoundingLines((await Run("--load", sea, "--founding")).Output));
        Assert.DoesNotContain("founding=", (await Run("--load", river)).Output);
    }

    [Fact]
    public async Task OtherWorldsReportNoAttempt()
    {
        string probe = _folder.File("probe.society");
        var writer = await HeadlessRunnerTests.RunAsync("Society.ReplayProbe.dll", _folder.FullName, ["write", probe]);
        Assert.Equal(0, writer.ExitCode);
        string plain = Save("plain", new WorldState(42, FoundingMaps.SmallRiver));

        foreach (string[] source in new string[][]
        {
            ["--width", "2", "--height", "1", "--ticks", "24"], ["--fixture", "tiny"], ["--load", plain], ["--load", probe],
        })
        {
            var result = await Run([.. source, "--founding"]);
            Assert.Equal((0, ""), (result.ExitCode, result.Error));
            Assert.Equal([NoAttempt], FoundingLines(result.Output));
        }
    }

    [Theory]
    [InlineData("--scenario", "founders", "--load", "any.society")]
    [InlineData("--load", "any.society", "--scenario", "founders")]
    [InlineData("--scenario", "founders", "--fixture", "tiny")]
    [InlineData("--scenario", "nomads")]
    [InlineData("--scenario")]
    [InlineData("--founding", "yes")]
    public async Task UnusableScenariosFailWithUsage(params string[] arguments)
    {
        var result = await Run(arguments);
        Assert.Equal((2, ""), (result.ExitCode, result.Output));
        Assert.Contains("Usage:", result.Error);
    }

    [Fact]
    public async Task DefinitionsDoNotDependOnTheWorkingDirectory()
    {
        string[] arguments = ["--scenario", "founders", "--width", "2", "--height", "1", "--founding"];
        // A decoy where a relative path would look.
        Directory.CreateDirectory(_folder.File("data"));
        File.WriteAllText(_folder.File("data/phase2.json"), "{}");

        var here = await Run(arguments);
        var elsewhere = await HeadlessRunnerTests.RunAsync("Society.Headless.dll", _folder.FullName, arguments);

        Assert.Equal((0, ""), (here.ExitCode, here.Error));
        Assert.Equal(here, elsewhere);
    }

    /// <summary>The documented report for a generated region, from the separate calculation of its survey.</summary>
    private static string[] Report(FoundingSurvey survey, int tick)
    {
        int camps = survey.Winner is null ? 0 : 1;
        string stock = $"firewood={288_000 * camps} fish=0 foraged-food=0 grain={1_728_000 * camps} tools={12 * camps}";
        return
        [
            survey.Winner is { } camp
                ? $"founding=settlement-founded reason=best-viable-site tick=0 settlement=1 cell={camp.Column},{camp.Row} eligible={survey.EligibleCount}"
                : "founding=founding-failed reason=no-viable-site tick=0 settlement=none cell=none eligible=0",
            "rejected " + string.Join(" ", new[] { "water", "ground", "occupied", "no-water", "no-wood" }.Select(r => $"{r}={survey.Rejected[r]}")),
            "opening " + stock,
            "winner=" + Candidate(survey.Winner),
            "runnerUp=" + Candidate(survey.RunnerUp),
            $"current tick={tick} settlements={camps} households={12 * camps} people={48 * camps} {stock}",
        ];

        static string Candidate(FoundingCandidate? c) => c is null ? "none"
            : $"{c.Column},{c.Row} foundingPpm={c.FoundingPpm} geographyPpm={c.GeographyPpm} waterPpm={c.WaterPpm} foodPpm={c.FoodPpm} "
                + $"groundPpm={c.GroundPpm} tradePpm={c.TradePpm} floodRiskPpm={c.FloodRiskPpm} woodPpm={c.WoodPpm} woodDistanceCm={c.WoodDistanceCm}";
    }

    /// <summary>Everything from the founding report on, which must follow the last checkpoint.</summary>
    private static string[] FoundingLines(string output)
    {
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int start = Array.FindIndex(lines, l => l.StartsWith("founding="));
        Assert.True(start > Array.FindLastIndex(lines, l => l.StartsWith("tick=")), output);
        return lines[start..];
    }

    private string Save(string name, WorldState world)
    {
        string path = _folder.File(name + ".society");
        new SaveSlot(path).Write(world);
        return path;
    }

    private Task<string> Read(string file) => File.ReadAllTextAsync(_folder.File(file), TestContext.Current.CancellationToken);

    private static Task<(int ExitCode, string Output, string Error)> Run(params string[] arguments) =>
        HeadlessRunnerTests.RunAsync(arguments);
}
