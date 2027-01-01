using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class StartOptionsTests
{
    [Theory]
    [InlineData]
    [InlineData("--load", "a.society", "--out", "dir")]
    public void WithoutAScenarioTheGameOpensTheDefaultRegion(params string[] arguments) =>
        Assert.Equal(new StartOptions(0, 512, 512, new TerrainSettings(), false), StartOptions.Parse(arguments));

    [Fact]
    public void FoundersStartMatchesTheFactory()
    {
        StartOptions options = StartOptions.Parse(
            ["--seed", "42", "--scenario", "founders", "--width", "64", "--height", "48", "--coast", "off"]);
        var land = new TerrainSettings(false);

        Assert.Equal(new StartOptions(42, 64, 48, land, true), options);
        Assert.Equal(
            CanonicalState.Encode(WorldState.CreateFounders(42, TerrainGenerator.Generate(42, 64, 48, land), land)),
            CanonicalState.Encode(options.CreateWorld()));
    }

    [Theory]
    [InlineData("--scenario")]
    [InlineData("--scenario", "nomads")]
    [InlineData("--scenario", "founders", "--load", "a.society")]
    [InlineData("--scenario", "founders", "--fixture", "tiny")]
    [InlineData("--scenario", "founders", "--seed", "-1")]
    [InlineData("--scenario", "founders", "--width", "0")]
    [InlineData("--scenario", "founders", "--coast", "maybe")]
    public void UnusableScenariosAreRefused(params string[] arguments) =>
        Assert.ThrowsAny<ArgumentException>(() => StartOptions.Parse(arguments));
}
