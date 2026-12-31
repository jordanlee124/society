using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class HydrologyTests
{
    /// <summary>One litre per second, in cubic metres per year.</summary>
    private const int YearlyM3PerLps = 31_536;

    private static readonly (int TemperatureDeciC, int RainMm) Wet = (60, 2_000);
    private static readonly (int TemperatureDeciC, int RainMm) Desert = (250, 100);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(999_999_999_999, 999_999)]
    [InlineData(1_000_000_000_000, 1_000_000)]
    [InlineData(1_000_000_000_001, 1_000_000)]
    [InlineData(long.MaxValue, 3_037_000_499)]
    public void SquareRootRoundsDown(long value, long root) => Assert.Equal(root, IntegerMath.SquareRoot(value));

    [Fact]
    public void SquareRootRejectsNegatives() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegerMath.SquareRoot(-1));

    [Theory]
    [InlineData(-50, 300)]
    [InlineData(0, 300)]
    [InlineData(60, 460)]
    [InlineData(100, 600)]
    [InlineData(120, 686)]
    [InlineData(200, 1_200)]
    [InlineData(250, 1_706)]
    [InlineData(300, 2_400)]
    public void EvaporationFollowsHeat(int temperature, int expected) =>
        Assert.InRange(Hydrology.PotentialEvaporationMm(temperature), expected - 1, expected + 1);

    // Turc's formula worked by hand, rounded to the nearest millimetre.
    [Theory]
    [InlineData(0, 120, 0)]
    [InlineData(200, 250, 0)]
    [InlineData(300, 0, 82)]
    [InlineData(570, 100, 146)]
    [InlineData(800, 120, 268)]
    [InlineData(900, 100, 393)]
    [InlineData(1_200, 200, 329)]
    [InlineData(2_000, 60, 1_550)]
    public void RunoffIsRainLessEvaporation(int rain, int temperature, int expected) =>
        Assert.InRange(Hydrology.RunoffMm(rain, temperature), expected - 1, expected + 1);

    [Fact]
    public void RunoffRisesWithRainAndFallsWithHeat()
    {
        for (int temperature = -100; temperature <= 350; temperature += 10)
        {
            for (int rain = 0; rain <= 3_000; rain += 10)
            {
                int runoff = Hydrology.RunoffMm(rain, temperature);
                Assert.InRange(runoff, 0, rain);
                Assert.True(Hydrology.RunoffMm(rain + 10, temperature) >= runoff);
                Assert.True(Hydrology.RunoffMm(rain, temperature + 10) <= runoff);
            }
        }
    }

    [Theory]
    [InlineData(240, 0)]
    [InlineData(570, 25)]
    [InlineData(900, 50)]
    [InlineData(1_800, 50)]
    public void DrySeasonShareRisesWithWetness(int rain, int percent)
    {
        // At 10 °C evaporation is 600 mm, so these rains have a wetness of 400, 950, 1,500 and 3,000.
        Hydrology water = Of(Bare(1, 1, (_, _) => (100, 100, rain)));

        Assert.Equal(10L * Hydrology.RunoffMm(rain, 100), water.MeanFlows[0]);
        Assert.InRange(water.DryFlows[0] - water.MeanFlows[0] * percent / 100, -10, 10);
    }

    [Fact]
    public void WaterIsConservedOnHandBuiltMaps()
    {
        AssertBalances(DesertRiver(60, Wet));
        AssertBalances(Confluence());

        AssertLakeEvaporates(DesertRiver(60, Wet, basin: true));
        // Falling north, three lake cells touch the spill. The lake must still pay as one.
        AssertLakeEvaporates(Mirror(DesertRiver(60, Wet, basin: true)));
    }

    private static TerrainMap Mirror(TerrainMap map) => TerrainMap.Create(
        map.WidthCells, map.HeightCells, map.Cells.Chunk(map.WidthCells).Reverse().SelectMany(row => row));

    private static void AssertLakeEvaporates(TerrainMap basin)
    {
        Drainage drainage = Drainage.Of(basin);
        long[] losses = Hydrology.Of(basin, drainage).Losses.ToArray();
        int[] lake = [.. Enumerable.Range(0, losses.Length)
            .Where(i => basin.Cells[i].ElevationCm < drainage.SurfacesCm[i])];
        // The river fills the lake, and every one of its cells evaporates 1,606 mm more than its rain over 10,000 m².
        Assert.InRange(lake.Sum(i => losses[i]), lake.Length * 16_050L, lake.Length * 16_070L);
        AssertBalances(basin);
    }

    [Theory]
    [InlineData(60, Biomes.Lake)]
    [InlineData(0, Biomes.SaltPan)]
    public void DesertBasinIsALakeOnlyIfARiverFillsIt(int hillRows, string expected)
    {
        TerrainMap bare = DesertRiver(hillRows, Wet, basin: true);
        ReadOnlySpan<int> surfaces = Drainage.Of(bare).SurfacesCm;
        TerrainMap map = Landscape.Resolve(0, bare);
        for (int i = 0; i < surfaces.Length; i++)
        {
            Assert.Equal(bare.Cells[i].ElevationCm < surfaces[i], map.Cells[i].BiomeKey == expected);
        }

        SiteMap sites = SiteMap.Of(map);
        Assert.True(sites.TryCell(30, 110, out SiteView bed));
        Assert.True(sites.TryCell(24, 110, out SiteView shore));
        bool fresh = expected == Biomes.Lake;
        Assert.Equal(fresh ? 0L : null, shore.FreshwaterDistanceCm);
        Assert.Equal(fresh, bed.WaterDepthCm > 0);
        Assert.False(bed.Score.IsSuitable);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(8760)]
    [InlineData(16)]
    [InlineData(7)]
    public void WaterIsConservedOnGeneratedMaps(ulong seed) => AssertBalances(RegionalMaps.Of(seed));

    [Fact]
    public void TributariesAddToTheRiverTheyJoin()
    {
        TerrainMap map = Confluence();
        Drainage drainage = Drainage.Of(map);
        Hydrology water = Hydrology.Of(map, drainage);
        int[] parents = drainage.Parents.ToArray();
        int[] catchments = drainage.Catchments.ToArray();
        int junction = Enumerable.Range(0, parents.Length).Single(i => Channels(i).Length == 2);
        int[] tributaries = Channels(junction);

        Assert.All(tributaries, t => Assert.True(water.DryFlows[t] > 0));
        Assert.Equal(0, water.Losses[junction]);
        // The climate is uniform, so a cell without inflow shows what every cell adds.
        int source = Array.IndexOf(catchments, 1);
        int[] others = [.. Enumerable.Range(0, parents.Length).Where(i => parents[i] == junction).Except(tributaries)];
        long mean = water.MeanFlows[tributaries[0]] + water.MeanFlows[tributaries[1]] + water.MeanFlows[source];
        long dry = water.DryFlows[tributaries[0]] + water.DryFlows[tributaries[1]] + water.DryFlows[source];
        foreach (int other in others)
        {
            mean += water.MeanFlows[other];
            dry += water.DryFlows[other];
        }

        Assert.Equal((mean, dry), (water.MeanFlows[junction], water.DryFlows[junction]));

        int[] Channels(int cell) => [.. Enumerable.Range(0, parents.Length)
            .Where(i => parents[i] == cell && catchments[i] >= Drainage.RiverCells)];
    }

    [Fact]
    public void DesertReachLosesOneLitrePerSecondInEachCell()
    {
        TerrainMap map = DesertRiver(60, Wet);
        Hydrology water = Of(map);

        for (int row = 61; row < 200; row++)
        {
            int cell = row * 61 + 30;
            Assert.Equal(YearlyM3PerLps, water.MeanFlows[cell - 61] - water.MeanFlows[cell]);
            Assert.Equal(YearlyM3PerLps, water.DryFlows[cell - 61] - water.DryFlows[cell]);
        }
    }

    [Theory]
    [InlineData(100)] // Ends at the map edge.
    [InlineData(-10)] // Ends in the sea.
    public void WetHillsKeepARiverAliveAcrossADesert(int mouthCm)
    {
        RiverSegment[] river = MainRiver(DesertRiver(60, Wet, mouthCm));
        RiverSegment entry = river.Single(r => Row(r) == 60);

        Assert.Equal(mouthCm > 0 ? 199 : 198, Row(river[^1]));
        Assert.All(river.Where(r => Row(r) >= 60), r => Assert.Equal(RiverRegime.Permanent, r.Regime));
        Assert.True(river[^1].DryFlowLps < entry.DryFlowLps - 100);
        Assert.True(river[^1].MeanFlowLps < entry.MeanFlowLps - 100);
    }

    [Fact]
    public void SmallWetCatchmentDriesOutInTheSameDesert()
    {
        RiverSegment[] river = MainRiver(DesertRiver(6, Wet));

        Assert.Equal(RiverRegime.Permanent, river.Single(r => Row(r) == 60).Regime);
        Assert.Equal((199, RiverRegime.DryBed, 0), (Row(river[^1]), river[^1].Regime, river[^1].MeanFlowLps));
    }

    [Fact]
    public void HillsWithoutRainLeaveOnlyADryBed()
    {
        TerrainMap map = Landscape.Resolve(0, DesertRiver(60, (Wet.TemperatureDeciC, Desert.RainMm)));

        Assert.NotEmpty(map.Rivers);
        Assert.All(map.Rivers, r => Assert.Equal(RiverRegime.DryBed, r.Regime));
    }

    [Fact]
    public void DryBedsNeedOneThousandCells()
    {
        // A walled channel falls north. Row 0 gathers 1,001 cells, row 1 gathers 1,000 and row 2 gathers 999.
        const int Height = 1_002;
        TerrainMap map = Bare(3, Height, (column, row) =>
            (column == 1 && row < Height - 1 ? 10 + row : 5_000, Desert.TemperatureDeciC, Desert.RainMm));
        Assert.Equal(999, Drainage.Of(map).Catchments[2 * 3 + 1]);

        Assert.Equal(
            [(0, RiverRegime.DryBed), (1, RiverRegime.DryBed)],
            Landscape.Resolve(0, map).Rivers.Select(r => (Row(r), r.Regime)));
    }

    [Fact]
    public void WetLandHasMorePermanentRiversThanDryLand()
    {
        long wetLand = 0, dryLand = 0, wetRivers = 0, dryRivers = 0;
        foreach (ulong seed in (ulong[])[0, 7, 16, 42, 8760])
        {
            TerrainMap map = RegionalMaps.Of(seed);
            foreach (CellView cell in map.Cells.Where(c => !c.IsOpenWater))
            {
                wetLand += Wetness(cell) >= 1_000 ? 1 : 0;
                dryLand += Wetness(cell) <= 500 ? 1 : 0;
            }

            foreach (RiverSegment river in map.Rivers.Where(r => r.Regime == RiverRegime.Permanent))
            {
                wetRivers += Wetness(Source(map, river)) >= 1_000 ? 1 : 0;
                dryRivers += Wetness(Source(map, river)) <= 500 ? 1 : 0;
            }
        }

        Assert.True(wetLand > 0 && dryLand > 0 && wetRivers > 0);
        Assert.True(
            wetRivers * dryLand >= 3 * dryRivers * wetLand,
            $"{100.0 * wetRivers / wetLand:F2} permanent segments per 100 wet cells, {100.0 * dryRivers / dryLand:F2} per 100 dry cells.");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(16)]
    public void DrySeedKeepsAPermanentRiverInItsDesert(ulong seed)
    {
        TerrainMap map = RegionalMaps.Of(seed);

        Assert.Contains(map.Rivers, r => r.Regime == RiverRegime.Permanent
            && Source(map, r) is var c && c.AnnualRainMm < 250 + c.TemperatureDeciC);
    }

    [Fact]
    public void GeneratedSegmentsCarryTheFlowOfTheirCell()
    {
        TerrainMap map = RegionalMaps.Of(42);
        Hydrology water = Of(map);

        Assert.NotEmpty(map.Rivers);
        foreach (RiverSegment river in map.Rivers)
        {
            int cell = Row(river) * map.WidthCells + (int)(river.X1Cm / WorldScale.CmPerCell);
            Assert.Equal(
                (water.MeanFlows[cell] / YearlyM3PerLps, water.DryFlows[cell] / YearlyM3PerLps),
                (river.MeanFlowLps, river.DryFlowLps));
        }
    }

    [Fact]
    public void EqualSeedsGiveEqualRivers() => Assert.Equal(
        TerrainGenerator.Generate(16, 128, 128, new TerrainSettings()).Rivers,
        TerrainGenerator.Generate(16, 128, 128, new TerrainSettings()).Rivers);

    [Fact]
    public void SavedStateContainsBothFlows()
    {
        TerrainMap flat = TerrainMap.CreateFlat(2, 1);
        TerrainMap map = TerrainMap.Create(2, 1, flat.Cells, [new RiverSegment(5_000, 5_000, 15_000, 5_000, 731, 29)]);

        Assert.Contains(
            "[5000,5000,15000,5000,731,29]", Encoding.UTF8.GetString(CanonicalState.Encode(new WorldState(0, map))));
    }

    [Theory]
    [InlineData(10, 11)]
    [InlineData(10, -1)]
    [InlineData(-1, -1)]
    public void ImpossibleFlowsAreRejected(int mean, int dry)
    {
        TerrainMap flat = TerrainMap.CreateFlat(2, 1);

        Assert.Throws<ArgumentException>(() =>
            TerrainMap.Create(2, 1, flat.Cells, [new RiverSegment(5_000, 5_000, 15_000, 5_000, mean, dry)]));
    }

    [Theory]
    [InlineData(0, 0, RiverRegime.DryBed)]
    [InlineData(1, 0, RiverRegime.Seasonal)]
    [InlineData(5_000, 4, RiverRegime.Seasonal)]
    [InlineData(5, 5, RiverRegime.Permanent)]
    public void RegimeFollowsFlow(int mean, int dry, RiverRegime expected) =>
        Assert.Equal(expected, new RiverSegment(0, 0, 0, 0, mean, dry).Regime);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 16)]
    [InlineData(100, 160)]
    [InlineData(10_000, 1_600)]
    [InlineData(1_000_000, 16_000)]
    public void WidthGrowsWithTheRootOfFlow(int mean, int widthCm) =>
        Assert.Equal(widthCm, new RiverSegment(0, 0, 0, 0, mean, 0).WidthCm);

    /// <summary>Checks the routing rule in every cell, then the total over the map.</summary>
    private static void AssertBalances(TerrainMap map)
    {
        Drainage drainage = Drainage.Of(map);
        Hydrology water = Hydrology.Of(map, drainage);
        long[] mean = water.MeanFlows.ToArray();
        long[] dry = water.DryFlows.ToArray();
        long[] losses = water.Losses.ToArray();
        var inflows = new long[mean.Length];
        long gained = 0;
        long arrived = 0;
        // Evaporation gathers downstream through each lake and is owed by its last cell.
        var owed = new long[mean.Length];
        for (int i = 0; i < mean.Length; i++)
        {
            int parent = drainage.Parents[i];
            if (parent == Drainage.NoParent)
            {
                arrived += mean[i];
            }
            else
            {
                inflows[parent] += mean[i];
            }
        }

        foreach (int i in drainage.Order.ToArray().Reverse())
        {
            CellView cell = map.Cells[i];
            bool sea = cell.BiomeKey == Biomes.Sea;
            bool lake = !sea && cell.ElevationCm < drainage.SurfacesCm[i];
            long yield = sea ? 0
                : lake ? 10L * (cell.AnnualRainMm - Hydrology.PotentialEvaporationMm(cell.TemperatureDeciC))
                : 10L * Hydrology.RunoffMm(cell.AnnualRainMm, cell.TemperatureDeciC);
            long demand = lake ? Math.Max(0, -yield)
                : !sea && drainage.Catchments[i] >= Drainage.RiverCells ? Seepage(Wetness(cell))
                : 0;
            if (lake)
            {
                owed[i] += demand;
                int parent = drainage.Parents[i];
                bool last = parent == Drainage.NoParent || drainage.SurfacesCm[parent] != drainage.SurfacesCm[i]
                    || map.Cells[parent].ElevationCm >= drainage.SurfacesCm[parent];
                demand = last ? owed[i] : 0;
                if (!last)
                {
                    owed[parent] += owed[i];
                }
            }

            long available = inflows[i] + Math.Max(0, yield);
            gained += Math.Max(0, yield);

            Assert.Equal(available, mean[i] + losses[i]);
            Assert.InRange(losses[i] - Math.Min(available, demand), -1, 1);
            Assert.InRange(dry[i], 0, mean[i]);
        }

        Assert.Equal(gained, arrived + losses.Sum());
    }

    private static long Seepage(long wetness) => YearlyM3PerLps * (700 - Math.Clamp(wetness, 350, 700)) / 350;

    private static long Wetness(CellView cell)
    {
        long t = Math.Max(0, cell.TemperatureDeciC);
        return 1_000L * cell.AnnualRainMm / (300 + 25 * t / 10 + t * t * t / 20_000);
    }

    /// <summary>
    /// A valley 61 cells wide falls 200 cells south along column 30. The first rows have their own climate and the
    /// rest is desert. Rows before 60 are steeper hills in every variant. The valley sides turn all inner cells in.
    /// </summary>
    private static TerrainMap DesertRiver(
        int hillRows, (int TemperatureDeciC, int RainMm) hills, int mouthCm = 100, bool basin = false) =>
        Bare(61, 200, (column, row) =>
        {
            int elevation = mouthCm + 20 * (199 - row) + 50 * Math.Max(0, 60 - row) + 100 * Math.Abs(column - 30);
            bool pit = basin && row is >= 100 and < 120 && column is >= 25 and <= 35;
            (int temperature, int rain) = row < hillRows ? hills : Desert;
            return (elevation - (pit ? 5_000 : 0), temperature, rain);
        });

    /// <summary>Two valleys run south along columns 5 and 17 and meet in column 11. Wet enough to lose nothing.</summary>
    private static TerrainMap Confluence() => Bare(23, 60, (column, row) => (
        row < 50
            ? 2_000 + 20 * (50 - row) + 100 * Math.Min(Math.Abs(column - 5), Math.Abs(column - 17))
            : 1_000 + 20 * (59 - row) + 100 * Math.Abs(column - 11),
        100, 900));

    private static TerrainMap Bare(
        int width, int height, Func<int, int, (int ElevationCm, int TemperatureDeciC, int RainMm)> cellAt)
    {
        var cells = Enumerable.Range(0, width * height).Select(i => cellAt(i % width, i / width)).ToArray();
        bool[] sea = SeaFlood.Mark(width, height, [.. cells.Select(c => c.ElevationCm)]);
        return TerrainMap.Create(width, height, cells.Select((c, i) => new CellView(
            c.ElevationCm, c.TemperatureDeciC, c.RainMm, 0, sea[i] ? Biomes.Sea : Biomes.Grass, sea[i])));
    }

    /// <summary>The segments along column 30 in downstream order.</summary>
    private static RiverSegment[] MainRiver(TerrainMap bare) =>
        [.. Landscape.Resolve(0, bare).Rivers.Where(r => r.X1Cm == 305_000).OrderBy(r => r.Y1Cm)];

    private static Hydrology Of(TerrainMap map) => Hydrology.Of(map, Drainage.Of(map));

    private static int Row(RiverSegment river) => (int)(river.Y1Cm / WorldScale.CmPerCell);

    private static CellView Source(TerrainMap map, RiverSegment river) =>
        map.Cells[Row(river) * map.WidthCells + (int)(river.X1Cm / WorldScale.CmPerCell)];
}
