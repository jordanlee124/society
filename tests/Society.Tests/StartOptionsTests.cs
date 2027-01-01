using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class StartOptionsTests
{
    // From P2.4 an ordinary new game has founders.
    [Theory]
    [InlineData]
    [InlineData("--load", "a.society", "--out", "dir")]
    public void WithoutAScenarioFoundersArriveOnTheDefaultRegion(params string[] arguments) =>
        Assert.Equal(new StartOptions(0, 512, 512, new TerrainSettings(), true), StartOptions.Parse(arguments));

    [Fact]
    public void TerrainScenarioLeavesTheLandBare()
    {
        StartOptions options = StartOptions.Parse(["--scenario", "terrain", "--seed", "42", "--width", "64", "--height", "48"]);
        Assert.Equal(new StartOptions(42, 64, 48, new TerrainSettings(), false), options);
        WorldState world = options.CreateWorld();
        Assert.Null(world.Founding);
        Assert.Equal(CanonicalState.Encode(WorldState.Generate(42, 64, 48, new TerrainSettings())), CanonicalState.Encode(world));
    }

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
