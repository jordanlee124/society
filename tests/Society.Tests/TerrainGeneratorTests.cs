using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class TerrainGeneratorTests
{
    private static readonly TerrainSettings Coast = new(HasCoastline: true);
    private static readonly TerrainSettings Inland = new(HasCoastline: false);

    // Recorded on Linux x64 when P1.3 introduced the generator. P1.4 will change them when it adds soil, biomes
    // and rivers. Explain any other change and bump the rules version.
    [Theory]
    [InlineData(0, "d677a3b2d9ae417ef040ce66301bf648d16ef37fd5788277f98d4e84ae5b6cb3")]
    [InlineData(42, "c994dd873d11c58e526c166f6bef74a6a900c18cb94a3825ac435f305037134a")]
    [InlineData(8760, "5af74319353c00b6082281659119a3f86faadc6c2d672a23f106c855ffa8fcbb")]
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
                    Assert.True(!cell.IsOpenWater || cell.ElevationCm <= 0);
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
    public void InlandTerrainDoesNotDependOnMapSize()
    {
        TerrainMap small = TerrainGenerator.Generate(42, 130, 70, Inland);
        TerrainMap large = TerrainGenerator.Generate(42, 300, 200, Inland);

        for (int row = 0; row < 70; row++)
        {
            Assert.Equal(small.Cells.Skip(row * 130).Take(130), large.Cells.Skip(row * 300).Take(130));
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
            """{"annualRainMm":[650,920],"elevationCm":[500,4000],"seaCells":0,"slopePpm":[70000,350000],"temperatureDeciC":[125,170]}""",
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
    }
}
