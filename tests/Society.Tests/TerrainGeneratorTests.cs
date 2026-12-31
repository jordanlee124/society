using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class TerrainGeneratorTests
{
    private static readonly TerrainSettings Coast = new(HasCoastline: true);
    private static readonly TerrainSettings Inland = new(HasCoastline: false);

    // Recorded on Linux x64 under rules version 2, when P1.4 added valleys, water, soil, biomes and deposits.
    // Explain any change and bump the rules version.
    [Theory]
    [InlineData(0, "53470a632797973d7f69944726260a8019f749f641d2e39283f7c2a9e5e69bc1")]
    [InlineData(42, "3862f883599cbd84f5cd7a81044237a7c1e3718eee8ef9a7eca00ed37e79ad76")]
    [InlineData(8760, "725ba0d53b54f62a906398b59b85c19d27af684db7b84bdfa23b8c62993bdfe1")]
    public void RegionalMapsMatchReferenceDigests(ulong seed, string terrainDigest)
    {
        StateDigests digests = CanonicalState.Digest(WorldState.Generate(seed, 512, 512, Coast));

        Assert.Equal(terrainDigest, digests.Subsystems.Single(s => s.Key == "terrain").Value);
    }

    [Fact]
    public void EqualSeedsMatchCellByCellAndAnotherSeedDiffers()
    {
        TerrainMap first = TerrainGenerator.Generate(42, 96, 64, Coast);

        Assert.Equal(first.Cells, TerrainGenerator.Generate(42, 96, 64, Coast).Cells);
        Assert.NotEqual(first.Cells, TerrainGenerator.Generate(43, 96, 64, Coast).Cells);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(8, 0)]
    [InlineData(-1, 8)]
    [InlineData(8, 4097)]
    public void InvalidDimensionsAreRejected(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainGenerator.Generate(42, width, height, Coast));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 200)]
    [InlineData(200, 1)]
    [InlineData(192, 128)]
    public void CellsStayInRangeForManySeeds(int width, int height)
    {
        for (ulong seed = 0; seed < 24; seed++)
        {
            foreach (TerrainSettings settings in new[] { Coast, Inland })
            {
                TerrainMap map = TerrainGenerator.Generate(seed, width, height, settings);

                Assert.All(map.Cells, cell =>
                {
                    Assert.InRange(cell.ElevationCm, TerrainGenerator.MinElevationCm, TerrainGenerator.MaxElevationCm);
                    Assert.InRange(cell.TemperatureDeciC, TerrainGenerator.MinTemperatureDeciC, TerrainGenerator.MaxTemperatureDeciC);
                    Assert.InRange(cell.AnnualRainMm, TerrainGenerator.MinAnnualRainMm, TerrainGenerator.MaxAnnualRainMm);
                    Assert.True(cell.BiomeKey != Biomes.Sea || cell.ElevationCm <= 0);
                    Assert.True(settings.HasCoastline || cell.ElevationCm > 0);
                });
                Assert.Equal(settings.HasCoastline, map.Cells.Any(c => c.BiomeKey == Biomes.Sea));
            }
        }
    }

    [Fact]
    public void CoastlineFillsOneWholeSide()
    {
        var sides = new HashSet<string>();
        for (ulong seed = 0; seed < 24; seed++)
        {
            TerrainMap map = TerrainGenerator.Generate(seed, 40, 30, Coast);
            (string Name, IEnumerable<int> Cells)[] edges =
            [
                ("north", Enumerable.Range(0, 40)),
                ("east", Enumerable.Range(0, 30).Select(row => row * 40 + 39)),
                ("south", Enumerable.Range(29 * 40, 40)),
                ("west", Enumerable.Range(0, 30).Select(row => row * 40)),
            ];
            sides.Add(Assert.Single(edges, e => e.Cells.All(i => map.Cells[i].BiomeKey == Biomes.Sea)).Name);
        }

        Assert.Equal(4, sides.Count);
    }

    [Fact]
    public void InlandGroundDoesNotDependOnMapSizeBeforeWaterShapesIt()
    {
        // Valleys and lakes do depend on it, because water leaves at the map edge.
        int[] small = TerrainGenerator.Elevations(42, 130, 70, Inland);
        int[] large = TerrainGenerator.Elevations(42, 300, 200, Inland);

        for (int row = 0; row < 70; row++)
        {
            Assert.Equal(small.Skip(row * 130).Take(130), large.Skip(row * 300).Take(130));
        }
    }

    [Fact]
    public void HighGroundIsColder()
    {
        TerrainMap map = TerrainGenerator.Generate(42, 512, 512, Coast);
        CellView peak = map.Cells.MaxBy(c => c.ElevationCm);

        // 6.5 °C per km outweighs the ±1 °C of local variation.
        Assert.True(peak.ElevationCm > 100_000);
        Assert.True(peak.TemperatureDeciC < map.Cells.Where(c => c.IsOpenWater).Min(c => c.TemperatureDeciC));
    }

    [Fact]
    public void SeaEntersFromEdgesThroughOrthogonalNeighboursOnly()
    {
        // The 0 cm edge cell and its -5 neighbour are sea. The -9 cell touches them only diagonally.
        int[] elevations =
        [
            10, 10, 10, 10, 10,
            0, -5, 10, 10, 10,
            10, 10, -9, 10, 10,
            10, 10, 10, 10, 1,
        ];

        bool[] sea = SeaFlood.Mark(5, 4, elevations);

        Assert.Equal([5, 6], Enumerable.Range(0, sea.Length).Where(i => sea[i]));
    }

    [Fact]
    public void FloodHandlesAllSeaAndAllLand()
    {
        Assert.All(SeaFlood.Mark(3, 3, new int[9]), Assert.True);
        Assert.All(SeaFlood.Mark(3, 3, [1, 1, 1, 1, -50, 1, 1, 1, 1]), Assert.False);
    }

    [Fact]
    public void SlopeIsTheSteepestOrthogonalChange()
    {
        TerrainMap map = WorldFixtures.CreateTinyWorld().Terrain;

        // From 1200 cm: 700 down to the east and 400 up to the south, over 10,000 cm.
        Assert.Equal(70_000, map.SlopePpm(0, 0));
        Assert.Equal(350_000, map.SlopePpm(1, 1));
        Assert.Equal(0, TerrainMap.CreateFlat(1, 1).SlopePpm(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.SlopePpm(2, 0));
    }

    [Fact]
    public void SummaryIsCanonical() =>
        Assert.Equal(
            """{"annualRainMm":[650,920],"biomeCells":{"forest":1,"grass":1,"lake":1,"rock":1},"deposits":{},"elevationCm":[500,4000],"fertilityPpm":[0,800000],"riverSegments":1,"slopePpm":[70000,350000],"temperatureDeciC":[125,170]}""",
            Encoding.UTF8.GetString(TerrainSummary.Encode(WorldFixtures.CreateTinyWorld().Terrain)));

    [Fact]
    public void SettingsArePartOfCoreState()
    {
        TerrainMap terrain = TerrainMap.CreateFlat(1, 1);
        byte[] coast = CanonicalState.Encode(new WorldState(0, terrain, Coast));
        byte[] inland = CanonicalState.Encode(new WorldState(0, terrain, Inland));

        Assert.Contains("\"settings\":{\"coastline\":true}", Encoding.UTF8.GetString(coast));
        Assert.Equal(["core.settings.coastline: true != false"], CanonicalDiff.Compare(coast, inland));
    }

    [Fact]
    public async Task RunnerReportsTheGeneratedCells()
    {
        TerrainMap map = TerrainGenerator.Generate(42, 48, 32, Inland);
        CellView cell = map.Cells[5 * 48 + 7];

        var result = await HeadlessRunnerTests.RunAsync(
            "--seed", "42", "--width", "48", "--height", "32", "--coast", "off", "--cell", "7,5");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"terrain={Encoding.UTF8.GetString(TerrainSummary.Encode(map))}", result.Output);
        Assert.Contains(
            $"cell=7,5 tick=0 elevationCm={cell.ElevationCm} temperatureDeciC={cell.TemperatureDeciC} "
            + $"annualRainMm={cell.AnnualRainMm} ", result.Output);
        Assert.True(SiteMap.Of(map).TryCell(7, 5, out SiteView site));
        Assert.Contains($"site=7,5 slopePpm={site.SlopePpm} catchmentCells={site.CatchmentCells} ", result.Output);
    }
}
