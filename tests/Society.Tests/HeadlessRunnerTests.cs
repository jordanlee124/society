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
        Assert.Contains(" history=", lines[^1]);
        Assert.Contains(" terrain=", lines[^1]);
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
        Assert.EndsWith(expected, result.Output.TrimEnd());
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
    [InlineData("--cell", "1")]
    [InlineData("--cell", "1,4294967296")]
    public async Task InvalidArgumentsFailWithUsage(params string[] arguments)
    {
        var result = await RunAsync(arguments);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Usage:", result.Error);
        Assert.Empty(result.Output);
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Society.Headless.dll"));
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
