using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class RulesTests
{
    [Theory]
    [InlineData(0, 1, 1, 1, 0)]
    [InlineData(23, 1, 1, 1, 23)]
    [InlineData(24, 1, 1, 2, 0)]
    [InlineData(744, 1, 2, 1, 0)]
    [InlineData(1416, 1, 3, 1, 0)]
    [InlineData(8759, 1, 12, 31, 23)]
    [InlineData(8760, 2, 1, 1, 0)]
    public void DatesFollowTheFixedCalendar(ulong tick, ulong year, int month, int day, int hour) =>
        Assert.Equal(new SimulationDate(year, month, day, hour), SimulationCalendar.DateAt(tick));

    [Fact]
    public void SeasonsStartFourTimesAYear()
    {
        var starts = Enumerable.Range(1, 8760)
            .Select(t => SimulationCalendar.BoundaryAt((ulong)t))
            .Where(b => b.IsSeason)
            .Select(b => SimulationCalendar.DateAt(b.Tick).Month);

        Assert.Equal([4, 7, 10, 1], starts);
    }

    [Theory]
    [InlineData(0, 0, true, 0, 0)]
    [InlineData(9999, 0, true, 0, 0)]
    [InlineData(10000, 0, true, 1, 0)]
    [InlineData(29999, 19999, true, 2, 1)]
    [InlineData(30000, 0, false, 0, 0)]
    [InlineData(0, 20000, false, 0, 0)]
    [InlineData(-1, 0, false, 0, 0)]
    [InlineData(0, -1, false, 0, 0)]
    [InlineData(long.MinValue, long.MaxValue, false, 0, 0)]
    public void PositionsResolveOnA3By2Map(long x, long y, bool found, int column, int row)
    {
        Assert.Equal(found, WorldScale.TryCellAtCm(3, 2, x, y, out int actualColumn, out int actualRow));
        Assert.Equal((column, row), (actualColumn, actualRow));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 5)]
    [InlineData(4097, 1)]
    public void InvalidDimensionsAreRejected(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainMap.CreateFlat(width, height));

    [Fact]
    public void MaximumDimensionsFitTheIndexAndCoordinateRanges()
    {
        WorldScale.ValidateDimensions(4096, 4096);
        Assert.True(WorldScale.TryCellAtCm(4096, 4096, 40_959_999, 40_959_999, out int x, out int y));
        Assert.Equal((4095, 4095), (x, y));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldScale.ValidateDimensions(1, 4097));
    }

    [Fact]
    public void TerrainRejectsUnknownBiomesWrongWaterFlagsAndWrongCounts()
    {
        var grass = new CellView(0, 0, 0, 0, "grass", false);

        Assert.Throws<ArgumentException>(() => TerrainMap.Create(1, 1, [grass with { BiomeKey = "Grass" }]));
        Assert.Throws<ArgumentException>(() => TerrainMap.Create(1, 1, [grass with { IsOpenWater = true }]));
        Assert.Throws<ArgumentException>(() => TerrainMap.Create(1, 1, [default]));
        Assert.Throws<ArgumentException>(() => TerrainMap.Create(2, 1, [grass]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void AccrualCarriesSignedRemaindersExactly(long sign)
    {
        long remainder = 0;
        long total = 0;
        for (int i = 0; i < 10; i++)
        {
            total += PpmAccrual.Accrue(sign, 333_333, ref remainder);
        }

        Assert.Equal((sign * 3, sign * 333_330), (total, remainder));
    }

    [Fact]
    public void AccrualOverflowLeavesTheRemainderUnchanged()
    {
        long remainder = 7;

        Assert.Throws<OverflowException>(() => PpmAccrual.Accrue(long.MaxValue, 2_000_000, ref remainder));
        Assert.Equal(7, remainder);
        Assert.Equal(long.MaxValue, PpmAccrual.Accrue(long.MaxValue, 1_000_000, ref remainder));
    }
}
