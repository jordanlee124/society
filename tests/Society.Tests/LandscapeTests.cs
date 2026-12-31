using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class LandscapeTests
{
    private const int Dense = 0;
    private const int Open = NoiseField.One - 1;

    // The enum is internal, so public test parameters carry it as a number.
    private const int None = (int)Floodplain.None;
    private const int Seasonal = (int)Floodplain.Seasonal;
    private const int Reliable = (int)Floodplain.Reliable;

    [Theory]
    [InlineData(120, 800, 250_000, Dense, None, Biomes.Rock)]
    [InlineData(14, 800, 0, Dense, None, Biomes.Tundra)]
    [InlineData(15, 800, 0, Dense, None, Biomes.Forest)]
    [InlineData(150, 399, 0, Dense, None, Biomes.Desert)]
    [InlineData(150, 400, 0, Dense, None, Biomes.Forest)]
    [InlineData(120, 800, 249_999, Open, None, Biomes.Grass)]
    [InlineData(120, 800, 15_000, Dense, Reliable, Biomes.Wetland)]
    [InlineData(120, 800, 15_001, Open, Reliable, Biomes.Grass)]
    [InlineData(120, 499, 0, Open, Reliable, Biomes.Grass)]
    [InlineData(150, 399, 0, Dense, Reliable, Biomes.Grass)]
    [InlineData(150, 399, 0, Dense, Seasonal, Biomes.Desert)]
    [InlineData(120, 800, 0, Open, Seasonal, Biomes.Grass)]
    public void BiomeFollowsClimateSlopeAndWater(
        int temperature, int rain, long slope, int woodland, int floodplain, string expected) =>
        Assert.Equal(expected, Landscape.Biome(Land(temperature, rain), slope, woodland, (Floodplain)floodplain));

    [Fact]
    public void FertilityNeedsRainWarmthAndLevelGround()
    {
        int good = Landscape.Fertility(Land(120, 800), 0, Open, Floodplain.None);

        Assert.InRange(good, 990_000, 1_000_000);
        Assert.True(Landscape.Fertility(Land(120, 300), 0, Open, Floodplain.None) < good);
        Assert.True(Landscape.Fertility(Land(120, 2_000), 0, Open, Floodplain.None) < good);
        Assert.True(Landscape.Fertility(Land(40, 800), 0, Open, Floodplain.None) < good);
        Assert.True(Landscape.Fertility(Land(120, 800), 0, Dense, Floodplain.None) < good);
        Assert.Equal(0, Landscape.Fertility(Land(120, 800), 250_000, Open, Floodplain.None));
        Assert.Equal(0, Landscape.Fertility(Land(-5, 800), 0, Open, Floodplain.Reliable));
        Assert.True(Landscape.Fertility(Land(120, 300), 0, Open, Floodplain.Reliable) > Landscape.Fertility(Land(120, 300), 0, Open, Floodplain.None));
    }

    [Theory]
    // 300 mm is a third of the way from 150 to 600 mm, and 6 °C halves growth.
    [InlineData(120, 300, None, 333_333)]
    [InlineData(120, 300, Seasonal, 444_444)]
    [InlineData(120, 300, Reliable, 1_000_000)]
    [InlineData(60, 300, None, 166_666)]
    [InlineData(60, 300, Seasonal, 236_111)]
    [InlineData(60, 300, Reliable, 583_333)]
    public void OnlyReliableWaterReplacesRain(int temperature, int rain, int floodplain, int expected) => Assert.InRange(
        Landscape.Fertility(Land(temperature, rain), 0, Open, (Floodplain)floodplain), expected - 20, expected + 20);

    [Fact]
    public void GeneratedLandIsConsistent()
    {
        TerrainMap map = RegionalMaps.Of(42);
        SiteMap sites = SiteMap.Of(map);

        Assert.All(map.Cells, c => Assert.InRange(c.FertilityPpm, 0, c.IsOpenWater ? 0 : 1_000_000));
        Assert.Contains(map.Deposits, d => d.ResourceKey == DepositResources.IronOre);
        Assert.Contains(map.Deposits, d => d.ResourceKey == DepositResources.Stone);
        Assert.All(map.Deposits, d =>
        {
            Assert.True(d.RemainingGrams > 0);
            Assert.True(sites.TryCell(d.Column, d.Row, out SiteView site) && site.WalkSeconds is not null);
        });
        // The first iron ore of the reference seed.
        Assert.Equal(new Deposit(9, 205, DepositResources.IronOre, 80_457_000_000), map.Deposits.First(d => d.ResourceKey == DepositResources.IronOre));
    }

    [Fact]
    public void DepositsAreStoredByRowThenColumnAndSurviveCellChanges()
    {
        CellView grass = Land(120, 800);
        TerrainMap map = TerrainMap.Create(2, 2, [grass, grass, grass, grass], null,
            [new Deposit(1, 1, DepositResources.Stone, 0), new Deposit(1, 0, DepositResources.IronOre, 7)]);

        TerrainMap changed = map.WithCell(0, 0, grass with { ElevationCm = 5 });
        Assert.Contains(
            """
            "deposits":[[1,0,"iron-ore",7],[1,1,"stone",0]],"revision":0
            """.Trim(),
            Encoding.UTF8.GetString(CanonicalState.Encode(new WorldState(0, changed))));
        Assert.Throws<ArgumentException>(() =>
            map.WithCell(1, 0, grass with { BiomeKey = Biomes.Lake, IsOpenWater = true }));
    }

    [Fact]
    public void ImpossibleDepositsAreRejected()
    {
        CellView[] cells = [Land(120, 800), Land(120, 800) with { BiomeKey = Biomes.Lake, IsOpenWater = true }];
        Deposit valid = new(0, 0, DepositResources.Stone, 5);
        Deposit[][] invalid =
        [
            [valid, valid with { ResourceKey = DepositResources.IronOre }],
            [valid with { Column = 1 }],
            [valid with { Column = 2 }],
            [valid with { Row = -1 }],
            [valid with { ResourceKey = "Stone" }],
            [valid with { RemainingGrams = -1 }],
        ];

        Assert.Single(TerrainMap.Create(2, 1, cells, null, [valid]).Deposits);
        Assert.All(invalid, d => Assert.Throws<ArgumentException>(() => TerrainMap.Create(2, 1, cells, null, d)));
    }

    [Fact]
    public void SitesMeasureTheWalkToFreshwaterAroundObstacles()
    {
        // The lake touches (1,0). A wall too steep to walk separates (3,0), so its people detour through row 1.
        CellView grass = Land(120, 800);
        CellView cliff = grass with { ElevationCm = 9_000, BiomeKey = Biomes.Rock };
        CellView lake = grass with { BiomeKey = Biomes.Lake, IsOpenWater = true };
        SiteMap sites = SiteMap.Of(TerrainMap.Create(6, 3,
        [
            lake, grass, grass, grass, cliff, grass,
            grass, grass, grass, grass, cliff, grass,
            grass, grass, grass, grass, cliff, grass,
        ]));

        Assert.Equal((0L, 72), Reach(1, 0));
        Assert.Equal((20_000L, 72), Reach(2, 1));
        // Cells beside the cliff face are too steep themselves, and the land behind it is cut off.
        Assert.Equal((null, null), Reach(3, 0));
        Assert.Equal((null, null), Reach(5, 1));
        Assert.Equal((null, null), Reach(0, 0));
        Assert.False(sites.TryCell(6, 0, out _));

        (long? Water, int? Seconds) Reach(int column, int row)
        {
            Assert.True(sites.TryCell(column, row, out SiteView site));
            return (site.FreshwaterDistanceCm, site.WalkSeconds);
        }
    }

    [Theory]
    [InlineData(Biomes.Grass, 0, 72)]
    [InlineData(Biomes.Wetland, 0, 180)]
    [InlineData(Biomes.Grass, 2_500, 144)]
    [InlineData(Biomes.Grass, 6_000, 244)]
    [InlineData(Biomes.Grass, 6_001, null)]
    public void WalkingSlowsWithCoverAndSlope(string biome, int riseCm, int? seconds)
    {
        CellView cell = Land(120, 800) with { BiomeKey = biome };
        SiteMap sites = SiteMap.Of(TerrainMap.Create(2, 1, [cell, cell with { ElevationCm = cell.ElevationCm + riseCm }]));

        Assert.True(sites.TryCell(0, 0, out SiteView site));
        Assert.Equal(seconds, site.WalkSeconds);
    }

    [Fact]
    public void HarboursNeedShelterFromTheOpenSea()
    {
        // A one-cell inlet cuts into land on the south shore. The straight shore beside it faces open sea.
        int[] ground =
        [
            0, 0, 0, 0, 0,
            90, 90, 0, 90, 90,
            90, 90, 90, 90, 90,
        ];
        SiteMap sites = SiteMap.Of(DrainageTests.Ground(5, 3, ground));

        Assert.True(sites.TryCell(2, 2, out SiteView inlet) && inlet.IsHarbour);
        Assert.True(sites.TryCell(4, 1, out SiteView shore) && !shore.IsHarbour);
    }

    private static CellView Land(int temperatureDeciC, int rainMm) =>
        new(100, temperatureDeciC, rainMm, 0, Biomes.Grass, false);
}
