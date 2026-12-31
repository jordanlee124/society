using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class DrainageTests
{
    [Fact]
    public void BasinFillsToItsRim()
    {
        TerrainMap map = Ground(3, 3, 100, 100, 100, 100, 20, 100, 100, 100, 100);
        Drainage drainage = Drainage.Of(map);

        // All rims tie, so the lowest index pops first and the north-west rim claims the centre.
        Assert.Equal(100, drainage.SurfacesCm[4]);
        Assert.Equal(0, drainage.Parents[4]);
        TerrainMap filled = Landscape.Resolve(0, map);
        Assert.Equal((Biomes.Lake, true, 20), (filled.Cells[4].BiomeKey, filled.Cells[4].IsOpenWater, filled.Cells[4].ElevationCm));
        Assert.True(SiteMap.Of(filled).TryCell(1, 1, out SiteView site));
        Assert.Equal((80, null, null), (site.WaterDepthCm, site.WalkSeconds, site.FreshwaterDistanceCm));
    }

    [Fact]
    public void BasinWithALowNorthRimStaysDry()
    {
        TerrainMap map = Ground(3, 3, 100, 20, 100, 100, 20, 100, 100, 100, 100);
        Drainage drainage = Drainage.Of(map);

        Assert.Equal(20, drainage.SurfacesCm[4]);
        Assert.Equal(1, drainage.Parents[4]);
        Assert.Equal(2, drainage.Catchments[1]);
        Assert.False(Landscape.Resolve(0, map).Cells[4].IsOpenWater);
    }

    [Fact]
    public void PlateauDrainsWithoutCyclesOrLakes()
    {
        TerrainMap map = Ground(7, 5, [.. Enumerable.Repeat(50, 35)]);

        AssertDrains(map, Drainage.Of(map));
        Assert.DoesNotContain(Landscape.Resolve(0, map).Cells, c => c.IsOpenWater);
    }

    [Fact]
    public void AllSeaHasNoFlow()
    {
        TerrainMap map = Ground(3, 3, new int[9]);
        Drainage drainage = Drainage.Of(map);

        Assert.All(drainage.Catchments.ToArray(), c => Assert.Equal(0, c));
        Assert.All(drainage.SurfacesCm.ToArray(), s => Assert.Equal(0, s));
        Assert.Empty(Landscape.Resolve(0, map).Rivers);
    }

    [Fact]
    public void DisconnectedIslandsDrainToTheSeaAroundThem()
    {
        var ground = new int[7 * 5];
        ground[2 * 7 + 1] = 10;
        ground[2 * 7 + 2] = 20;
        ground[2 * 7 + 5] = 30;
        TerrainMap map = Ground(7, 5, ground);
        Drainage drainage = Drainage.Of(map);

        AssertDrains(map, drainage);
        Assert.Equal(3, Enumerable.Range(0, 35).Where(i => ground[i] == 0).Sum(i => drainage.Catchments[i]));
        Assert.Equal(1, drainage.Catchments[2 * 7 + 5]);
    }

    [Fact]
    public void RiversStartAtOneHundredCellsAndEndOnTheMapEdge()
    {
        // A walled channel falls north. Row 2 gathers 99 cells, row 1 gathers 100 and the outlet 101.
        const int Height = 102;
        TerrainMap map = Ground(3, Height,
            [.. Enumerable.Range(0, 3 * Height).Select(i => i % 3 == 1 && i / 3 < Height - 1 ? 10 + i / 3 : 5_000)]);
        Drainage drainage = Drainage.Of(map);

        Assert.Equal([101, 100, 99], [drainage.Catchments[1], drainage.Catchments[4], drainage.Catchments[7]]);
        Assert.Equal(
            [(15_000, 5_000, 15_000, 0), (15_000, 15_000, 15_000, 5_000)],
            Landscape.Resolve(0, map).Rivers.Select(r => (r.X1Cm, r.Y1Cm, r.X2Cm, r.Y2Cm)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(42, true)]
    [InlineData(8760, true)]
    [InlineData(7, true)]
    [InlineData(16, true)]
    [InlineData(42, false)]
    public void GeneratedWaterReachesTheSeaOrTheMapEdge(ulong seed, bool coast)
    {
        TerrainMap map = RegionalMaps.Of(seed, coast);
        Drainage drainage = Drainage.Of(map);

        AssertDrains(map, drainage);
        Assert.All(Enumerable.Range(0, map.Cells.Length).Where(i => map.Cells[i].BiomeKey == Biomes.Sea),
            i => Assert.Equal(Drainage.NoParent, drainage.Parents[i]));
        var sources = new List<int>();
        foreach (RiverSegment river in map.Rivers)
        {
            int source = Index(river.X1Cm, river.Y1Cm);
            sources.Add(source);
            int parent = drainage.Parents[source];
            if (parent == Drainage.NoParent)
            {
                Assert.True(river.X2Cm is 0 or 5_120_000 || river.Y2Cm is 0 or 5_120_000);
            }
            else
            {
                Assert.Equal(parent, Index(river.X2Cm, river.Y2Cm));
            }
        }

        // Every large channel on land has a segment. Smaller ones may be omitted as dry.
        Assert.Equal(sources.Order(), sources);
        Assert.All(sources, i => Assert.True(drainage.Catchments[i] >= Drainage.RiverCells));
        Assert.Empty(Enumerable.Range(0, map.Cells.Length)
            .Where(i => !map.Cells[i].IsOpenWater && map.Cells[i].BiomeKey != Biomes.SaltPan && drainage.Catchments[i] >= 1_000)
            .Except(sources));
        Assert.All(map.Rivers, r => Assert.True(
            r.MeanFlowLps == 0 || map.Cells[Index(r.X1Cm, r.Y1Cm)].BiomeKey != Biomes.SaltPan));
        for (int i = 0; i < map.Cells.Length; i++)
        {
            CellView cell = map.Cells[i];
            Assert.Equal(
                cell.BiomeKey is Biomes.Lake or Biomes.SaltPan,
                cell.BiomeKey != Biomes.Sea && cell.ElevationCm < drainage.SurfacesCm[i]);
        }

        static int Index(long x, long y) => (int)(y / 10_000 * 512 + x / 10_000);
    }

    [Fact]
    public void DeepSeaCellsOnlyReceiveWhatReachesThem()
    {
        Drainage drainage = Drainage.Of(Ground(4, 3,
        [
            -10, -10, -10, -10,
            50, 20, 20, 50,
            50, 50, 50, 50,
        ]));

        Assert.All(drainage.Parents[..4].ToArray(), p => Assert.Equal(Drainage.NoParent, p));
        Assert.Equal([0, 1, 1, 0], drainage.Catchments[..4].ToArray());
    }

    [Fact]
    public void LakeSpillsIntoItsOutletRiver()
    {
        // The lake in rows 2 to 101 fills to the rim in row 1 and leaves by row 0.
        const int Height = 103;
        TerrainMap map = Ground(3, Height, [.. Enumerable.Range(0, 3 * Height)
            .Select(i => i % 3 != 1 || i / 3 == Height - 1 ? 5_000 : i / 3 == 0 ? 90 : i / 3 == 1 ? 100 : 20)]);
        TerrainMap resolved = Landscape.Resolve(0, map);

        Assert.Equal(Biomes.Lake, resolved.Cells[7].BiomeKey);
        Assert.Equal([0, 1, 2], resolved.Rivers.Select(r => r.Y1Cm / 10_000));
        Assert.True(SiteMap.Of(resolved).TryCell(1, 2, out SiteView spill) && spill.Crossing == RiverCrossing.None);
    }

    [Fact]
    public void FlowTakesTheSteepestFallWithDiagonalsMeasuredByLength()
    {
        // From 100 cm the north falls 70 over one cell. The north-east falls 98 over 1.414 cells, or 69.
        Assert.Equal(1, Parent(northEast: 2));
        // At 100 it falls 71 per cell and wins.
        Assert.Equal(2, Parent(northEast: 0));

        static int Parent(int northEast) => Drainage.Resolve(
            3, 3, [200, 30, northEast, 200, 100, 200, 200, 200, 200], new bool[9]).Parents[4];
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(42)]
    [InlineData(8760)]
    public void GeneratedWaterFormsLongRiversAndFewLakes(ulong seed)
    {
        TerrainMap map = RegionalMaps.Of(seed);
        Drainage drainage = Drainage.Of(map);
        int land = map.Cells.Count(c => c.BiomeKey != Biomes.Sea);
        int lake = map.Cells.Count(c => c.BiomeKey == Biomes.Lake);

        // Uncarved noise put 12% to 22% of the land under lakes.
        Assert.InRange(lake, 1, land * 5 / 100);
        // One river system gathers at least 100 km².
        Assert.True(drainage.Catchments.ToArray().Max() >= 10_000);
        // Flow locked to the grid would have no diagonals. Long straight reaches were the fault in the first version.
        int diagonal = map.Rivers.Count(r => r.X1Cm != r.X2Cm && r.Y1Cm != r.Y2Cm);
        Assert.InRange(diagonal, map.Rivers.Length / 4, map.Rivers.Length * 3 / 4);
        Assert.InRange(LongestStraightReach(map, drainage), 2, 40);
    }

    /// <summary>Most consecutive river segments that share one direction.</summary>
    private static int LongestStraightReach(TerrainMap map, Drainage drainage)
    {
        var reaches = new Dictionary<int, int>();
        var directions = map.Rivers.ToDictionary(
            r => (int)(r.Y1Cm / 10_000 * map.WidthCells + r.X1Cm / 10_000), r => (r.X2Cm - r.X1Cm, r.Y2Cm - r.Y1Cm));
        foreach (int index in drainage.Order)
        {
            if (directions.TryGetValue(index, out var direction))
            {
                int parent = drainage.Parents[index];
                bool same = directions.TryGetValue(parent, out var next) && next == direction;
                reaches[index] = same ? reaches[parent] + 1 : 1;
            }
        }

        return reaches.Values.Max();
    }

    /// <summary>Follows every cell to an end and checks that all flow is counted there.</summary>
    private static void AssertDrains(TerrainMap map, Drainage drainage)
    {
        var ends = new int[map.Cells.Length];
        Array.Fill(ends, -1);
        long arrived = 0;
        for (int start = 0; start < ends.Length; start++)
        {
            int at = start;
            var path = new List<int>();
            while (ends[at] < 0 && drainage.Parents[at] != Drainage.NoParent)
            {
                path.Add(at);
                Assert.True(path.Count <= ends.Length, "The flow has a cycle.");
                Assert.True(drainage.SurfacesCm[drainage.Parents[at]] <= drainage.SurfacesCm[at]);
                at = drainage.Parents[at];
            }

            int end = ends[at] < 0 ? at : ends[at];
            ends[at] = end;
            path.ForEach(i => ends[i] = end);
            int column = end % map.WidthCells;
            int row = end / map.WidthCells;
            Assert.True(map.Cells[end].BiomeKey == Biomes.Sea
                || column == 0 || row == 0 || column == map.WidthCells - 1 || row == map.HeightCells - 1);
            arrived += drainage.Parents[start] == Drainage.NoParent ? drainage.Catchments[start] : 0;
        }

        Assert.Equal(map.Cells.Count(c => c.BiomeKey != Biomes.Sea), arrived);
    }

    /// <summary>Bare terrain in a mild climate. Edge ground at or below 0 cm floods as sea.</summary>
    internal static TerrainMap Ground(int width, int height, params int[] elevationsCm)
    {
        bool[] sea = SeaFlood.Mark(width, height, elevationsCm);
        return TerrainMap.Create(width, height, elevationsCm.Select((e, i) =>
            new CellView(e, 120, 800, 0, sea[i] ? Biomes.Sea : Biomes.Grass, sea[i])));
    }
}
