using System.Diagnostics;
using Xunit;

namespace Society.Tests;

public class HeadlessRunnerTests
{
    [Fact]
    public async Task TwoFreshProcessesReportIdenticalCheckpoints()
    {
        string[] arguments = ["--seed", "42", "--width", "8", "--height", "4", "--ticks", "168", "--every", "24"];
        var first = await RunAsync(arguments);
        var second = await RunAsync(arguments);

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(first.Output, second.Output);
        string[] lines = first.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(8, lines.Length);
        Assert.StartsWith("tick=24 root=", lines[1]);
        Assert.StartsWith("tick=168 root=", lines[^1]);
        Assert.Contains(" core=", lines[^1]);
        Assert.Contains(" environment=", lines[^1]);
        Assert.Contains(" history=", lines[^1]);
        Assert.Contains(" terrain=", lines[^1]);
        Assert.Contains(" transport=", lines[^1]);
    }

    [Fact]
    public async Task CompareExplainsDumpedDifferences()
    {
        string directory = Directory.CreateTempSubdirectory("society-").FullName;
        try
        {
            string left = Path.Combine(directory, "42", "tick-2.json");
            string right = Path.Combine(directory, "43", "tick-2.json");
            foreach (string seed in new[] { "42", "43" })
            {
                await RunAsync(
                    "--seed", seed, "--width", "2", "--height", "1", "--ticks", "2",
                    "--dump", Path.Combine(directory, seed));
            }

            string padded = Path.Combine(directory, "padded.json");
            string broken = Path.Combine(directory, "broken.json");
            File.WriteAllText(padded, File.ReadAllText(left) + "\n");
            File.WriteAllText(broken, "{");

            var same = await RunAsync("--compare", left, left);
            var different = await RunAsync("--compare", left, right);
            var notCanonical = await RunAsync("--compare", left, padded);
            var invalid = await RunAsync("--compare", left, broken);

            Assert.Equal((0, "identical"), (same.ExitCode, same.Output.Trim()));
            Assert.Equal(1, different.ExitCode);
            Assert.StartsWith("core.seed: 42 != 43", different.Output);
            Assert.Equal(1, notCanonical.ExitCode);
            Assert.Contains("bytes differ", notCanonical.Output);
            Assert.Equal(2, invalid.ExitCode);
            Assert.StartsWith("error:", invalid.Error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task IdenticalTruncatedDumpsAreInvalid()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{");
            var result = await RunAsync("--compare", file, file);
            Assert.Equal(2, result.ExitCode);
            Assert.StartsWith("error:", result.Error);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task ZeroTicksReportsTheInitialWorld()
    {
        var result = await RunAsync("--width", "1", "--height", "1", "--ticks", "0");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("tick=0 root=", result.Output);
    }

    [Theory]
    [InlineData("--cell", "1,0", "cell=1,0 tick=3 elevationCm=500 temperatureDeciC=170 annualRainMm=850 fertilityPpm=0 biome=lake openWater=true")]
    [InlineData("--at-cm", "9999,10000", "cell=0,1 tick=3 elevationCm=1600 temperatureDeciC=150 annualRainMm=920 fertilityPpm=600000 biome=forest openWater=false")]
    [InlineData("--cell", "2,0", "cell=2,0 outside")]
    [InlineData("--at-cm", "-1,0", "position=-1,0 outside")]
    public async Task CellQueriesReadTheSharedFixture(string option, string value, string expected)
    {
        var result = await RunAsync("--fixture", "tiny", "--ticks", "3", option, value);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Output.Split('\n', StringSplitOptions.TrimEntries)[2]);
    }

    [Theory]
    [InlineData("--width", "0")]
    [InlineData("--height", "-3")]
    [InlineData("--seed", "-1")]
    [InlineData("--ticks", "x")]
    [InlineData("--unknown", "1")]
    [InlineData("--ticks")]
    [InlineData("--fixture", "huge")]
    [InlineData("--fixture", "tiny", "--seed", "1")]
    [InlineData("--coast", "maybe")]
    [InlineData("--fixture", "tiny", "--coast", "on")]
    [InlineData("--cell", "1")]
    [InlineData("--cell", "1,4294967296")]
    public async Task InvalidArgumentsFailWithUsage(params string[] arguments)
    {
        var result = await RunAsync(arguments);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Usage:", result.Error);
        Assert.Empty(result.Output);
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] arguments) =>
        await RunAsync("Society.Headless.dll", "", arguments);

    /// <summary>Runs a built program in a fresh process and an optional working directory.</summary>
    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string program, string directory, string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, program));
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        CancellationToken cancel = TestContext.Current.CancellationToken;
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancel);
        Task<string> error = process.StandardError.ReadToEndAsync(cancel);
        await process.WaitForExitAsync(cancel);
        return (process.ExitCode, await output, await error);
    }
}
