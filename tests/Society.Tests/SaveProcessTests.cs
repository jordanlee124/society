using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Saves that cross between processes, through the replay probe and the normal runner.</summary>
public sealed class SaveProcessTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task ResumedProbeMatchesAnUninterruptedRun()
    {
        string save = _folder.File("probe.society");
        var control = await Probe("control", "control");
        var writer = await Probe("writer", "write", save);
        var reader = await Probe("reader", "read", save);

        Assert.Equal((0, 0, 0), (control.ExitCode, writer.ExitCode, reader.ExitCode));
        string[] expected = Lines(control.Output);
        Assert.Equal(4, expected.Length);
        Assert.Equal(expected[..1], Lines(writer.Output));
        Assert.Equal(expected, Lines(reader.Output));
        Assert.Equal(
            await File.ReadAllBytesAsync(_folder.File("control/final.json"), TestContext.Current.CancellationToken),
            await File.ReadAllBytesAsync(_folder.File("reader/final.json"), TestContext.Current.CancellationToken));

        // 168 accumulator events, two commands and one wake, each once.
        WorldState loaded = new SaveSlot(save).Read();
        Assert.Equal("probe-second", loaded.Events.Single(e => e.Tick == 20 && !e.Kind.StartsWith("probe-xor-")).Kind);
        string final = await File.ReadAllTextAsync(_folder.File("reader/final.json"), TestContext.Current.CancellationToken);
        Assert.Contains("\"nextIds\":{\"event\":172,\"probe\":57,\"work\":2}", final);
        Assert.All(["probe-first", "probe-second", "probe-wake"], kind => Assert.Equal(2, final.Split($"\"{kind}\"").Length));
        Assert.Equal(169, final.Split("\"probe-xor-").Length);

        // Literals from docs/save-contract.md.
        Assert.Equal(15698361616164857058UL, KeyedRandom.Draw(42, 24, 7, 0, 0, 0));
        string at24 = (0xc6aec34da9ff55e7UL ^ 15698361616164857058UL).ToString("x16");
        Assert.StartsWith("tick=23 accumulator=c6aec34da9ff55e7 elevationCm=1201 revision=1 nextProbe=8 cursor=2 commands=1 work=1 "
            + "events=probe-xor-c6aec34da9ff55e7 root=", expected[0]);
        Assert.StartsWith($"tick=24 accumulator={at24} elevationCm=1201 revision=1 nextProbe=9 cursor=2 commands=1 work=1 ", expected[1]);
        Assert.Contains(" nextProbe=9 cursor=2 commands=0 work=0 events=probe-first,probe-wake,probe-xor-", expected[2]);
        Assert.StartsWith("tick=168 accumulator=731016334daaa5ca elevationCm=1201 revision=1 nextProbe=57 cursor=2 commands=0 work=0 ", expected[3]);
    }

    [Fact]
    public async Task ProbeRefusesASaveWithoutItsAccumulator()
    {
        string save = _folder.File("plain.society");
        var world = new WorldState(42, WorldFixtures.CreateTinyWorld().Terrain);
        new WorldSimulation(world).Run(23);
        new SaveSlot(save).Write(world);

        var reader = await Probe("reader", "read", save);

        Assert.Equal((2, ""), (reader.ExitCode, reader.Output));
        Assert.Contains("missing-accumulator", reader.Error);
    }

    [Fact]
    public async Task RunnerResumesARegion()
    {
        string save = _folder.File("region.society");
        string[] region = ["--seed", "42", "--width", "64", "--height", "48"];
        var control = await Run([.. region, "--ticks", "168", "--dump", _folder.File("control")]);
        var writer = await Run([.. region, "--ticks", "23", "--save", save]);
        var query = await Run("--load", save, "--cell", "0,0");
        var direct = await Run([.. region, "--ticks", "23", "--cell", "0,0"]);
        var resumed = await Run("--load", save, "--ticks", "168", "--every", "100",
            "--dump", _folder.File("resumed"), "--save", _folder.File("later.society"));
        var compared = await Run("--compare", _folder.File("control/tick-168.json"), _folder.File("resumed/tick-168.json"));

        Assert.All([control, writer, query, direct, resumed, compared], r => Assert.Equal((0, ""), (r.ExitCode, r.Error)));
        Assert.Equal("identical", compared.Output.Trim());
        Assert.Equal(direct.Output, query.Output);
        Assert.Contains("cell=0,0 tick=23 ", query.Output);
        Assert.Equal(["123", "168"], Lines(resumed.Output).Where(l => l.StartsWith("tick=")).Select(l => l[5..l.IndexOf(' ')]));
        Assert.Equal(168UL, new SaveSlot(_folder.File("later.society")).Read().Tick);
    }

    [Fact]
    public async Task RunnerReportsRefusedSaves()
    {
        string save = _folder.File("world.society");
        string output = _folder.File("out.society");
        await Run("--fixture", "tiny", "--ticks", "5", "--save", save);
        await Run("--fixture", "tiny", "--ticks", "6", "--save", save);

        var earlier = await Run("--load", save, "--ticks", "5", "--save", output);
        File.WriteAllBytes(save, File.ReadAllBytes(save)[..^1]);
        var corrupt = await Run("--load", save, "--save", output);
        var missing = await Run("--load", _folder.File("none.society"));
        var unwritable = await Run("--fixture", "tiny", "--save", _folder.File("none/out.society"));

        Assert.Equal((2, ""), (earlier.ExitCode, earlier.Output));
        Assert.Contains("already at tick 6", earlier.Error);
        Assert.Equal((2, ""), (corrupt.ExitCode, corrupt.Output));
        Assert.Contains("error: corrupt-save: ", corrupt.Error);
        Assert.Contains("backup of tick 5", corrupt.Error);
        Assert.Equal((2, ""), (missing.ExitCode, missing.Output));
        Assert.Contains("error: io-error: ", missing.Error);
        Assert.Equal(2, unwritable.ExitCode);
        Assert.Contains("error: io-error: ", unwritable.Error);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("--seed", "1")]
    [InlineData("--width", "8")]
    [InlineData("--height", "8")]
    [InlineData("--coast", "on")]
    [InlineData("--fixture", "tiny")]
    public async Task LoadExcludesOtherWorldSources(string option, string value)
    {
        var result = await Run("--load", _folder.File("any.society"), option, value);
        Assert.Equal((2, ""), (result.ExitCode, result.Output));
        Assert.Contains("Usage:", result.Error);
    }

    [Fact]
    public async Task UnplayableSaveNeverBecomesTheBackup()
    {
        string path = _folder.File("world.society");
        string probe = _folder.File("probe.society");
        await Probe("writer", "write", probe);
        byte[] unplayable = await File.ReadAllBytesAsync(probe, TestContext.Current.CancellationToken);
        WorldState world = WorldFixtures.CreateTinyWorld();
        var slot = new SaveSlot(path);
        slot.Write(world);
        new WorldSimulation(world).Run(1);
        slot.Write(world);

        // Sound, but only the probe has the handlers and the system for what it has queued.
        File.WriteAllBytes(path, unplayable);
        Assert.Equal(23UL, slot.Read().Tick);
        var refused = Assert.Throws<SaveException>(slot.Resume);
        Assert.Equal(SaveErrors.InvalidState, refused.Code);
        Assert.Contains("probe-first, probe-wake", refused.Detail);
        var advanced = await Run("--load", path, "--ticks", "24");
        Assert.Equal((2, ""), (advanced.ExitCode, advanced.Output));
        Assert.Contains("backup of tick 0", advanced.Error);

        slot.Write(world);

        Assert.Equal((1UL, 0UL), (slot.Resume().World.Tick, slot.ResumeBackup().World.Tick));
        Assert.Equal(unplayable, File.ReadAllBytes(path + ".other-build-1"));
    }

    [Theory]
    [InlineData]
    [InlineData("--ticks", "23")]
    public async Task RunnerWillNotSaveAWorldItCannotContinue(params string[] target)
    {
        string path = _folder.File("world.society");
        string probe = _folder.File("probe.society");
        await Probe("writer", "write", probe);
        WorldState world = WorldFixtures.CreateTinyWorld();
        var slot = new SaveSlot(path);
        slot.Write(world);
        new WorldSimulation(world).Run(1);
        slot.Write(world);
        string command = _folder.File("command.society");
        var queued = WorldFixtures.CreateTinyWorld();
        new WorldSimulation(queued).Run(23);
        queued.TryEnqueue(new PendingCommand(30, 1, "plough", default));
        new SaveSlot(command).Write(queued);
        Dictionary<string, byte[]> before = Files();

        foreach ((string source, string kind) in new[] { (probe, "probe-wake"), (command, "plough") })
        {
            foreach (string destination in new[] { path, source, _folder.File("new.society") })
            {
                var refused = await Run(["--load", source, .. target, "--save", destination]);
                Assert.Equal((2, ""), (refused.ExitCode, refused.Output));
                Assert.Contains("error: invalid-state: ", refused.Error);
                Assert.Contains(kind, refused.Error);
            }

            var inspected = await Run(["--load", source, .. target, "--cell", "0,0"]);
            Assert.Equal((0, ""), (inspected.ExitCode, inspected.Error));
            Assert.Contains("cell=0,0 tick=23 ", inspected.Output);
        }

        // The primary, its backup and both sources keep every byte, and nothing else appears.
        Dictionary<string, byte[]> after = Files();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, file => Assert.Equal(file.Value, after[file.Key]));
        Assert.Contains(path + ".bak", before.Keys);

        Dictionary<string, byte[]> Files() => Directory.GetFiles(_folder.FullName).ToDictionary(f => f, File.ReadAllBytes);
    }

    [Fact]
    public async Task UnplayableBackupIsNotOffered()
    {
        string path = _folder.File("world.society");
        await Probe("writer", "write", path + ".bak");
        File.WriteAllText(path, "damaged");

        var slot = new SaveSlot(path);
        Assert.Null(slot.BackupTick());
        Assert.Throws<SaveException>(slot.ResumeBackup);
        var result = await Run("--load", path);
        Assert.Equal(2, result.ExitCode);
        Assert.DoesNotContain("backup of tick", result.Error);
    }

    [Fact]
    public async Task ProbeKeepsItsOwnSavesAsBackups()
    {
        // The same file is playable or not depending on the program that owns the slot.
        string path = _folder.File("probe.society");
        await Probe("writer", "write", path);
        await Probe("writer", "write", path);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(path + ".bak"));
        Assert.False(File.Exists(path + ".other-build-1"));
    }

    [Fact]
    public async Task RunnerExplainsWorkItCannotDo()
    {
        string save = _folder.File("probe.society");
        await Probe("writer", "write", save);
        var inspected = await Run("--load", save);
        var advanced = await Run("--load", save, "--ticks", "25");
        Assert.Equal(0, inspected.ExitCode);
        Assert.Equal(2, advanced.ExitCode);
        Assert.Equal("", advanced.Output);
        Assert.Contains("probe-first, probe-wake", advanced.Error);

        // A command alone would otherwise be recorded as rejected, which the program that queued it would not do.
        var world = WorldFixtures.CreateTinyWorld();
        world.TryEnqueue(new PendingCommand(2, 1, "plough", default));
        new SaveSlot(save).Write(world);
        var command = await Run("--load", save, "--ticks", "2");
        Assert.Equal(2, command.ExitCode);
        Assert.Contains("plough", command.Error);
    }

    private Task<(int ExitCode, string Output, string Error)> Probe(string folder, params string[] arguments) =>
        HeadlessRunnerTests.RunAsync(
            "Society.ReplayProbe.dll", Directory.CreateDirectory(_folder.File(folder)).FullName, arguments);

    private static Task<(int ExitCode, string Output, string Error)> Run(params string[] arguments) =>
        HeadlessRunnerTests.RunAsync(arguments);

    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
