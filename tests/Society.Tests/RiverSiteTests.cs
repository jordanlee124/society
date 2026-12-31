using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class RiverSiteTests
{
    private static readonly CellView Grass = new(100, 120, 800, 600_000, Biomes.Grass, false);

    [Fact]
    public void SeasonalStreamIsNeverAFreshwaterSource()
    {
        SiteView[] sites = Strip(30, River(5, 5_000, 4));

        Assert.All(sites, s => Assert.Null(s.FreshwaterDistanceCm));
        Assert.Equal(
            Enumerable.Range(0, 30).Select(i => (long?)(Math.Abs(i - 5) * 10_000)),
            sites.Select(s => s.SeasonalWaterDistanceCm));
        Assert.Equal((RiverRegime.Seasonal, 5_000, 4), (sites[5].River, sites[5].MeanFlowLps, sites[5].DryFlowLps));
    }

    [Fact]
    public void SitesReadTheSavedSegments()
    {
        // The same ground as the seasonal case. Only the stored flow differs.
        SiteView[] sites = Strip(30, River(5, 5_000, 5));

        Assert.Equal(
            Enumerable.Range(0, 30).Select(i => (long?)(Math.Abs(i - 5) * 10_000)),
            sites.Select(s => s.FreshwaterDistanceCm));
        Assert.Equal(sites.Select(s => s.FreshwaterDistanceCm), sites.Select(s => s.SeasonalWaterDistanceCm));
        Assert.Equal((RiverRegime.Permanent, null), (sites[5].River, sites[6].River));
    }

    [Fact]
    public void DryBedGivesNoWaterAndNoObstacle()
    {
        SiteView[] sites = Strip(10, River(5, 0, 0));

        Assert.All(sites, s => Assert.Equal((null, null), (s.FreshwaterDistanceCm, s.SeasonalWaterDistanceCm)));
        Assert.Equal((RiverRegime.DryBed, RiverCrossing.None), (sites[5].River, sites[5].Crossing));
    }

    // A flow of 3,969 L/s is the first with a root of 63, which makes a channel of 1,008 cm.
    [Theory]
    [InlineData(1, 0, 0, RiverCrossing.Ford)]
    [InlineData(3_968, 100, 0, RiverCrossing.Ford)]
    [InlineData(3_969, 100, 0, RiverCrossing.Hard)]
    [InlineData(100, 10, 1_499, RiverCrossing.Ford)]
    [InlineData(100, 10, 1_500, RiverCrossing.Hard)]
    [InlineData(0, 0, 1_500, RiverCrossing.None)]
    public void CrossingDependsOnWidthAndSlope(int mean, int dry, int riseCm, RiverCrossing expected) =>
        Assert.Equal(expected, Slope(riseCm, River(0, mean, dry)).Crossing);

    [Theory]
    [InlineData(2_000, 2_000, 0, true)]
    [InlineData(50_000, 1_999, 0, false)]
    [InlineData(2_000, 2_000, 100, true)]
    [InlineData(2_000, 2_000, 101, false)]
    public void BoatsNeedDrySeasonFlowAndAGentleFall(int mean, int dry, int fallCm, bool expected)
    {
        // Steep valley sides below do not stop a boat. The fall along the river does.
        var cell = new CellView(1_000, 120, 800, 0, Biomes.Grass, false);
        CellView side = cell with { ElevationCm = 3_000 };
        SiteMap sites = SiteMap.Of(TerrainMap.Create(
            2, 2, [cell with { ElevationCm = 1_000 + fallCm }, cell, side, side],
            [new RiverSegment(5_000, 5_000, 15_000, 5_000, mean, dry)]));

        Assert.True(sites.TryCell(0, 0, out SiteView site));
        Assert.Equal(expected, site.IsNavigable);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    [InlineData(5_000, false)]
    public void BoatsCannotClimbFromTheSea(int bankCm, bool expected)
    {
        var bank = new CellView(bankCm, 120, 800, 0, Biomes.Grass, false);
        SiteMap sites = SiteMap.Of(TerrainMap.Create(
            2, 1, [bank, new CellView(-3_000, 120, 800, 0, Biomes.Sea, true)],
            [new RiverSegment(5_000, 5_000, 15_000, 5_000, 2_000, 2_000)]));

        Assert.True(sites.TryCell(0, 0, out SiteView site));
        Assert.Equal(expected, site.IsNavigable);
    }

    [Fact]
    public void SeasonalWaterAloneIsUnsuitable()
    {
        SiteView site = Strip(30, River(5, 5_000, 4))[5];

        Assert.False(site.Score.IsSuitable);
        Assert.Equal((0, 0), (site.Score.WaterPpm, site.Score.TotalPpm));
        Assert.Equal((600_000, 1_000_000), (site.Score.FoodPpm, site.Score.GroundPpm));
    }

    [Fact]
    public void WaterScoreFallsToZeroAtTwoKilometres()
    {
        SiteView[] sites = Strip(30, River(0, 50, 5));

        Assert.Equal(1_000_000, sites[0].Score.WaterPpm);
        AssertFalls(sites.Take(21).Select(s => s.Score.WaterPpm));
        Assert.True(sites[19].Score.IsSuitable);
        Assert.All(sites[20..], s => Assert.Equal((0, false, 0), (s.Score.WaterPpm, s.Score.IsSuitable, s.Score.TotalPpm)));
    }

    [Fact]
    public void TradeScoreFallsToZeroAtFiveKilometres()
    {
        SiteView[] sites = Strip(60, River(0, 2_000, 2_000));

        Assert.Equal(1_000_000, sites[0].Score.TradePpm);
        AssertFalls(sites.Take(51).Select(s => s.Score.TradePpm));
        Assert.All(sites[50..], s => Assert.Equal(0, s.Score.TradePpm));
        Assert.All(Strip(60, River(0, 50_000, 1_999)), s => Assert.Equal(0, s.Score.TradePpm));
    }

    [Fact]
    public void GroundScoreFallsFromTwoToFifteenPercent()
    {
        RiverSegment river = River(0, 50, 5);

        Assert.Equal(1_000_000, Slope(200, river).Score.GroundPpm);
        Assert.InRange(Slope(850, river).Score.GroundPpm, 1, 999_999);
        Assert.Equal((0, false), (Slope(1_500, river).Score.GroundPpm, Slope(1_500, river).Score.IsSuitable));
    }

    [Fact]
    public void FloodplainStartsAtOneHundredLitresPerSecondAndCountsAgainstTheSite()
    {
        SiteView quiet = Strip(3, River(1, 99, 50))[1];
        SiteView flooded = Strip(3, River(1, 100, 50))[1];

        Assert.Equal((false, 0), (quiet.IsFloodplain, quiet.Score.FloodRiskPpm));
        Assert.Equal((true, 1_000_000), (flooded.IsFloodplain, flooded.Score.FloodRiskPpm));
        // 30% water + 30% of a fertility of 600,000 + 20% ground, less 15% for floods.
        Assert.Equal((680_000, 530_000), (quiet.Score.TotalPpm, flooded.Score.TotalPpm));
    }

    [Fact]
    public void FloodplainReachesTwoMetresUpTheBank()
    {
        // The river leaves over the west edge. Its bank drains into it from the east.
        Assert.True(Bank(200).IsFloodplain);
        Assert.False(Bank(201).IsFloodplain);

        static SiteView Bank(int riseCm)
        {
            CellView wall = Grass with { ElevationCm = 5_000 };
            CellView bank = Grass with { ElevationCm = Grass.ElevationCm + riseCm };
            return Sites(3, 3, [wall, wall, wall, Grass, bank, wall, wall, wall, wall], new RiverSegment(5_000, 15_000, 0, 15_000, 100, 50))[4];
        }
    }

    [Fact]
    public void DesertFloodplainsOnReliableWaterAreGreen()
    {
        int compared = 0;
        foreach (ulong seed in (ulong[])[0, 7, 16, 42, 8760])
        {
            long greenCells = 0, greenFertility = 0, desertCells = 0, desertFertility = 0;
            TerrainMap map = RegionalMaps.Of(seed);
            Drainage drainage = Drainage.Of(map);
            SiteMap sites = SiteMap.Of(map);
            var rivers = map.Rivers.ToDictionary(
                r => (int)(r.Y1Cm / WorldScale.CmPerCell * map.WidthCells + r.X1Cm / WorldScale.CmPerCell));
            for (int i = 0; i < map.Cells.Length; i++)
            {
                CellView cell = map.Cells[i];
                int column = i % map.WidthCells;
                int row = i / map.WidthCells;
                // Rock and tundra outrank every rule about water.
                if (cell.IsOpenWater || cell.BiomeKey == Biomes.SaltPan || cell.AnnualRainMm >= 250 + cell.TemperatureDeciC
                    || cell.TemperatureDeciC < 15 || map.SlopePpm(column, row) >= 250_000)
                {
                    continue;
                }

                Assert.True(sites.TryCell(column, row, out SiteView site));
                if (site.IsFloodplain && IsReliable(map, drainage, rivers, i))
                {
                    Assert.Equal(Biomes.Grass, cell.BiomeKey);
                    greenCells++;
                    greenFertility += cell.FertilityPpm;
                }
                else
                {
                    Assert.Equal(Biomes.Desert, cell.BiomeKey);
                    desertCells++;
                    desertFertility += cell.FertilityPpm;
                }
            }

            if (greenCells > 0 && desertCells > 0)
            {
                compared++;
                Assert.True(greenFertility / greenCells > desertFertility / desertCells, $"Seed {seed}");
            }
        }

        Assert.True(compared > 0);
    }

    /// <summary>Whether the first lake or river of 100 L/s downstream of a floodplain cell lasts all year.</summary>
    private static bool IsReliable(
        TerrainMap map, Drainage drainage, Dictionary<int, RiverSegment> rivers, int cell)
    {
        for (int at = cell; at != Drainage.NoParent; at = drainage.Parents[at])
        {
            if (map.Cells[at].BiomeKey == Biomes.Lake)
            {
                return true;
            }

            if (rivers.TryGetValue(at, out RiverSegment river) && river.MeanFlowLps >= 100)
            {
                return river.Regime == RiverRegime.Permanent;
            }
        }

        throw new InvalidOperationException($"Floodplain cell {cell} has no water downstream.");
    }

    private static void AssertFalls(IEnumerable<int> scores)
    {
        int[] all = [.. scores];
        Assert.All(all.Zip(all.Skip(1)), pair => Assert.True(pair.First > pair.Second));
    }

    private static RiverSegment River(int column, int mean, int dry) =>
        new(column * 10_000 + 5_000, 5_000, column * 10_000 + 5_000, 0, mean, dry);

    /// <summary>One row of level grass.</summary>
    private static SiteView[] Strip(int width, RiverSegment river) =>
        Sites(width, 1, [.. Enumerable.Repeat(Grass, width)], river);

    /// <summary>The first of two cells, with the second higher by the given rise.</summary>
    private static SiteView Slope(int riseCm, RiverSegment river) =>
        Sites(2, 1, [Grass, Grass with { ElevationCm = Grass.ElevationCm + riseCm }], river)[0];

    private static SiteView[] Sites(int width, int height, CellView[] cells, RiverSegment river)
    {
        SiteMap sites = SiteMap.Of(TerrainMap.Create(width, height, cells, [river]));
        return [.. Enumerable.Range(0, cells.Length).Select(i =>
        {
            Assert.True(sites.TryCell(i % width, i / width, out SiteView site));
            return site;
        })];
    }
}
