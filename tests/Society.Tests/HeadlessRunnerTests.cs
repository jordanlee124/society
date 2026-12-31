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
    [InlineData("--width", "0")]
    [InlineData("--height", "-3")]
    [InlineData("--seed", "-1")]
    [InlineData("--ticks", "x")]
    [InlineData("--unknown", "1")]
    [InlineData("--ticks")]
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
