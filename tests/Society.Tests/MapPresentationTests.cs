using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class MapPresentationTests
{
    [Fact]
    public void ImageHasOneTexelPerCellInRowOrder()
    {
        // Wider than tall, so that swapped axes would fail.
        CellView[] cells = [.. new[] { "sea", "rock", "tundra", "desert", "wetland", "forest" }
            .Select(key => new CellView(0, 0, 0, 0, key, key == "sea"))];
        IWorldView view = HostFor(TerrainMap.Create(3, 2, cells)).Current;

        (byte[] rgba, IReadOnlySet<string> keys) = TerrainPalette.BuildImage(view);

        byte[] expected = [.. cells.SelectMany(cell =>
        {
            int rgb = TerrainPalette.RgbOf(cell.BiomeKey);
            return new[] { (byte)(rgb >> 16), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF), (byte)255 };
        })];
        Assert.Equal(expected, rgba);
        Assert.True(keys.SetEquals(cells.Select(cell => cell.BiomeKey)));
    }

    [Fact]
    public void EveryBiomeHasItsOwnColourAndUnknownKeysAreRejected()
    {
        string[] keys = ["sea", "lake", "grass", "forest", "rock", "desert", "wetland", "tundra", "salt-pan"];

        Assert.Equal(keys.Length, keys.Select(TerrainPalette.RgbOf).Distinct().Count());
        Assert.Throws<ArgumentException>(() => TerrainPalette.RgbOf("Grass"));
    }

    [Fact]
    public void ReadoutShowsTheFixtureValuesAndCommittedTick()
    {
        IWorldHost host = WorldFixtures.CreateTiny();
        host.TryStep();

        Assert.Equal(
            [
                ("Cell", "1, 0"), ("Tick", "1"), ("Biome", "Lake"), ("Open water", "Yes"), ("Elevation", "5 m"),
                ("Temperature", "17 °C"), ("Rain", "850 mm/year"), ("This season", "9 °C"),
                ("Season rain", "174 mm"), ("Fertility", "0%"),
            ],
            CellReadout.Describe(host.Current, 1, 0)!);
        Assert.Null(CellReadout.Describe(host.Current, 2, 0));
    }

    [Fact]
    public void ReadoutKeepsSignsAndTheLastDigit()
    {
        TerrainMap terrain = TerrainMap.Create(1, 1, [new CellView(-1234, -5, 0, 123_456, "wetland", false)]);

        string[] values = [.. CellReadout.Describe(HostFor(terrain).Current, 0, 0)!.Select(item => item.Value)];

        Assert.Equal(["-12.34 m", "-0.5 °C", "0 mm/year", "-8.5 °C", "0 mm", "12.3456%"], values[4..10]);
    }

    [Theory]
    [InlineData(0, "Year 1, month 1, day 1, 00:00 (tick 0)")]
    [InlineData(24, "Year 1, month 1, day 2, 00:00 (tick 24)")]
    [InlineData(8_765, "Year 2, month 1, day 1, 05:00 (tick 8765)")]
    public void ClockShowsTheDateAndTick(ulong tick, string expected) =>
        Assert.Equal(expected, CellReadout.Clock(tick));

    [Fact]
    public void SpeedIsMeasuredFromCommittedTicks()
    {
        var meter = new SpeedMeter();
        meter.Reset(10);
        Assert.Null(meter.HoursPerSecond);

        for (int frame = 1; frame <= 80; frame++)
        {
            meter.Sample(0.125, 10 + (ulong)frame / 8);
        }

        Assert.Equal(1, meter.HoursPerSecond!.Value, 9);

        // No tick for eight seconds.
        meter.Sample(8, 20);
        Assert.InRange(meter.HoursPerSecond!.Value, 0, 0.5);

        meter.Reset(20);
        Assert.Null(meter.HoursPerSecond);
    }

    private static WorldHost HostFor(TerrainMap terrain) => new(new WorldSimulation(new WorldState(0, terrain)));
}
