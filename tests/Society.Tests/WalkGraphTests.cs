using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Edge costs and fastest routes, from "Routes and fords" in docs/walking.md.</summary>
public class WalkGraphTests
{
    private static readonly WalkingRules Rules = Catalogue.Current.Walking;
    private static readonly CellView Grass = FoundingMaps.Grass;
    private static readonly CellView Lake = FoundingMaps.Lake;

    // A 5 × 3 plain with a river flowing south through the centres of column 2. Shifted walkers in that column stand
    // on its east bank. Going onto the column from the west is the crossing, on a diagonal too.
    [Theory]
    [InlineData(1, 1, 2, 1, 72, true)]
    [InlineData(2, 1, 3, 1, 72, false)]
    [InlineData(1, 0, 2, 0, 72, true)]
    [InlineData(1, 2, 2, 2, 72, true)]
    [InlineData(2, 0, 2, 1, 72, false)]
    [InlineData(2, 1, 2, 2, 72, false)]
    [InlineData(1, 1, 1, 2, 72, false)]
    [InlineData(1, 0, 2, 1, 102, true)]
    [InlineData(1, 1, 2, 0, 102, true)]
    [InlineData(1, 1, 2, 2, 102, true)]
    [InlineData(2, 0, 3, 1, 102, false)]
    [InlineData(3, 0, 2, 1, 102, false)]
    [InlineData(0, 0, 1, 1, 102, false)]
    public void RiverThroughAColumnIsCrossedOnce(int x, int y, int toX, int toY, int dry, bool crosses)
    {
        int from = y * 5 + x;
        int to = toY * 5 + toX;
        // Permanent, seasonal, dry bed, 992 cm wide, 1,008 cm wide, and the 16 m river.
        (int Mean, int Dry, int? Extra)[] flows = [(100, 5, 120), (100, 4, 120), (0, 0, 0), (3_844, 5, 120), (3_969, 5, null), (10_000, 5, null)];
        foreach (var (mean, low, extra) in flows)
        {
            TerrainMap map = ColumnRiver(mean, low);
            int? expected = crosses ? dry + extra : dry;
            WalkGraph graph = WalkGraph.Build(map);
            Assert.Equal((mean, expected, expected), (mean, graph.EdgeSeconds(from, to, false, Rules), graph.EdgeSeconds(to, from, false, Rules)));
            new WalkOracle(map).AssertEdges(graph);
        }
    }

    [Fact]
    public void CrossingAndReturningPaysTwiceButTheBankIsFree()
    {
        WalkGraph graph = WalkGraph.Build(ColumnRiver(100, 5));
        WalkRoute over = Route(graph, 5, c => c == 9)!;
        Assert.Equal([5, 6, 7, 8, 9], over.Cells);
        Assert.Equal([72, 192, 72, 72], over.EdgeSeconds);
        Assert.Equal(408, over.Seconds);
        WalkRoute back = Route(graph, 9, c => c == 5)!;
        Assert.Equal([9, 8, 7, 6, 5], back.Cells);
        Assert.Equal([72, 72, 192, 72], back.EdgeSeconds);

        Assert.Equal([72, 72], Route(graph, 2, c => c == 12)!.EdgeSeconds);
        Assert.Null(Route(WalkGraph.Build(ColumnRiver(10_000, 5)), 5, c => c == 9));
    }

    [Fact]
    public void ConfluenceCountsEachSegmentItMeets()
    {
        // Two headwaters join at (2, 1) and leave south.
        TerrainMap map = Plain(5, 3, (1, 0, 2, 1), (3, 0, 2, 1), (2, 1, 2, 2), (2, 2, 2, 3));
        WalkGraph graph = WalkGraph.Build(map);
        // Onto the junction from the west crosses the trunk, from the north the eastern arm, from the east nothing.
        Assert.Equal((192, 192, 72), (Cost(graph, 5, 1, 1, 2, 1), Cost(graph, 5, 2, 0, 2, 1), Cost(graph, 5, 3, 1, 2, 1)));
        new WalkOracle(map).AssertEdges(graph);

        // A diagonal that meets one stream half way and another at its end pays for both, after rounding once.
        TerrainMap pair = Plain(5, 3, (2, 0, 1, 1), (1, 1, 1, 2), (1, 2, 1, 3), (2, 1, 2, 2), (2, 2, 2, 3));
        Assert.Equal(342, Cost(WalkGraph.Build(pair), 5, 1, 0, 2, 1));
        Assert.Equal(87 + 240, WalkGraph.Build(pair).EdgeSeconds(1, 7, true, Rules));
        new WalkOracle(pair).AssertEdges(WalkGraph.Build(pair));
    }

    [Fact]
    public void HardBarrierForcesTheLongerLegalWay()
    {
        // The river rises at (2, 1) and runs off the south edge, so only row 0 passes it.
        foreach (var (mean, seconds) in new[] { (100, 264), (10_000, 492) })
        {
            TerrainMap map = Plain(5, 5, mean, 5, (2, 1, 2, 2), (2, 2, 2, 3), (2, 3, 2, 4), (2, 4, 2, 5));
            WalkRoute route = Route(WalkGraph.Build(map), 16, c => c == 18)!;
            Assert.Equal(seconds, route.Seconds);
            Assert.Equal(mean == 10_000, route.Cells.Contains(2));
            Assert.Equal(new WalkOracle(map).Route(16, c => c == 18, (_, _) => false, long.MaxValue), route.Cells);
        }
    }

    [Fact]
    public void SteepOrNarrowDecidesTheCrossing()
    {
        // The river cell rises 1,500 cm over its neighbour, exactly 15%. One step less can still be waded.
        foreach (var (rise, expected) in new[] { (1_500, (int?)null), (1_499, 235) })
        {
            TerrainMap map = TerrainMap.Create(
                2, 1, [Grass, Grass with { ElevationCm = 100 + rise }], [new RiverSegment(15_000, 5_000, 15_000, 10_000, 100, 5)]);
            // At 149,900 ppm each cell takes 115 s.
            Assert.Equal(expected, WalkGraph.Build(map).EdgeSeconds(0, 1, false, Rules));
        }
    }

    [Fact]
    public void CornersBetweenLakesStayClosed()
    {
        foreach (CellView side in new[] { Lake, FoundingMaps.Sea, Grass with { ElevationCm = 9_000 } })
        {
            WalkGraph both = WalkGraph.Build(TerrainMap.Create(2, 2, [Grass, side, side, Grass]));
            WalkGraph one = WalkGraph.Build(TerrainMap.Create(2, 2, [Grass, side, Grass, Grass]));
            Assert.Null(both.EdgeSeconds(0, 3, false, Rules));
            Assert.Null(both.EdgeSeconds(3, 0, false, Rules));
            Assert.Null(one.EdgeSeconds(0, 3, false, Rules));
            Assert.Null(one.EdgeSeconds(0, 1, false, Rules));
            Assert.Null(Route(both, 0, c => c == 3));
        }

        WalkGraph level = WalkGraph.Build(TerrainMap.Create(2, 2, [Grass, Lake, Grass, Grass]));
        Assert.Equal([0, 2, 3], Route(level, 0, c => c == 3)!.Cells);
    }

    [Theory]
    [InlineData(100, 5, 100, 192)]
    [InlineData(10_000, 5, 100, null)]
    [InlineData(100, 5, 1_600, null)] // The first land downstream slopes exactly 150,000 ppm.
    [InlineData(100, 5, 1_599, 214)] // Just under. (72 + 115) / 2 rounds up to 94, and the ford adds 120.
    [InlineData(100, 4, 100, 192)]
    [InlineData(0, 0, 100, 72)]
    public void LakeOutletUsesTheLandBelowIt(int meanFlowLps, int dryFlowLps, int westElevationCm, int? expected)
    {
        // The lake at (2, 1) drains west into (1, 1). Shifted walkers between (1, 0) and (1, 1) cross at 15,001 cm.
        TerrainMap map = TerrainMap.Create(
            3, 3, [Grass, Grass, Grass, Grass with { ElevationCm = westElevationCm }, Grass, Lake, Grass, Grass, Grass],
            [new RiverSegment(25_000, 15_000, 15_000, 15_000, meanFlowLps, dryFlowLps)]);
        WalkGraph graph = WalkGraph.Build(map);
        Assert.Equal(expected, graph.EdgeSeconds(1, 4, false, Rules));
        Assert.Equal(expected, graph.EdgeSeconds(4, 1, false, Rules));
        Assert.All([1, 2, 4, 7, 8], shore =>
        {
            Assert.Null(graph.EdgeSeconds(shore, 5, false, Rules));
            Assert.Null(graph.EdgeSeconds(5, shore, false, Rules));
        });
        Assert.Null(Route(graph, 4, c => c == 5));
        new WalkOracle(map).AssertEdges(graph);
    }

    [Fact]
    public void DiagonalOutletReachesAcrossTheBank()
    {
        // From the lake at (2, 2) north-west into (1, 1). The shifted centre lies just past the line's end.
        TerrainMap map = TerrainMap.Create(
            3, 3, [.. Enumerable.Repeat(Grass, 8), Lake], [new RiverSegment(25_000, 25_000, 15_000, 15_000, 100, 5)]);
        WalkGraph graph = WalkGraph.Build(map);
        Assert.Equal((192, 72, 192, 72, 102),
            (Cost(graph, 3, 1, 0, 1, 1), Cost(graph, 3, 1, 1, 1, 2), Cost(graph, 3, 1, 1, 2, 1), Cost(graph, 3, 0, 1, 1, 1), Cost(graph, 3, 0, 0, 1, 1)));
        new WalkOracle(map).AssertEdges(graph);
    }

    // Two level rows, or two columns with the same slope in every cell.
    [Theory]
    [InlineData(Biomes.Grass, Biomes.Grass, 0, 72, 102, 62, 87)]
    [InlineData(Biomes.Forest, Biomes.Forest, 0, 93, 132, 80, 112)] // 93.6 s truncates to 93 in the site data.
    [InlineData(Biomes.Grass, Biomes.Forest, 0, 83, 117, 71, 100)] // 82.5, 116.7, 70.1 and 99.2
    [InlineData(Biomes.Grass, Biomes.Rock, 0, 90, 128, 77, 109)]
    [InlineData(Biomes.Grass, Biomes.Grass, 2_500, 144, 204, 123, 174)]
    [InlineData(Biomes.Grass, Biomes.Grass, 6_000, 244, 346, 208, 294)]
    [InlineData(Biomes.Grass, Biomes.Grass, 6_001, null, null, null, null)]
    public void CostFollowsCoverSlopeAndPath(string west, string east, int riseCm, int? straight, int? diagonal, int? path, int? diagonalPath)
    {
        CellView left = Grass with { BiomeKey = west };
        CellView right = Grass with { BiomeKey = east, ElevationCm = 100 + riseCm };
        TerrainMap map = TerrainMap.Create(2, 2, [left, right, left, right]);
        WalkGraph graph = WalkGraph.Build(map);
        Assert.Equal((straight, diagonal, path, diagonalPath), (
            graph.EdgeSeconds(0, 1, false, Rules), graph.EdgeSeconds(0, 3, false, Rules),
            graph.EdgeSeconds(1, 0, true, Rules), graph.EdgeSeconds(3, 0, true, Rules)));
        new WalkOracle(map).AssertEdges(graph);
    }

    [Fact]
    public void PathsShortenTheWalkButNotTheFord()
    {
        WalkGraph ford = WalkGraph.Build(ColumnRiver(100, 5));
        WalkGraph hard = WalkGraph.Build(ColumnRiver(10_000, 5));
        Assert.Equal(182, ford.EdgeSeconds(6, 7, true, Rules));
        Assert.Equal(62, ford.EdgeSeconds(7, 8, true, Rules));
        Assert.Null(hard.EdgeSeconds(6, 7, true, Rules));
        Assert.Equal(72 + 30, ford.EdgeSeconds(6, 7, false, Rules with { FordSeconds = 30 }));
        Assert.Equal(36, ford.EdgeSeconds(7, 8, true, Rules with { PathDiscountPercent = 50 }));
    }

    [Fact]
    public void OnlyNeighboursOnTheMapAreJoined()
    {
        WalkGraph graph = WalkGraph.Build(TerrainMap.CreateFlat(3, 3));
        // The last pairs would join if rows wrapped or an index ran over.
        foreach (var (from, to) in new[] { (4, 4), (0, 2), (0, 6), (0, 8), (2, 3), (3, 2), (5, 6), (2, 6), (0, -1), (-1, 0), (8, 9), (9, 8), (8, 11), (1, -2) })
        {
            Assert.Null(graph.EdgeSeconds(from, to, false, Rules));
        }
    }

    [Fact]
    public void TiesFollowTimeThenCellIndex()
    {
        WalkGraph plain = WalkGraph.Build(TerrainMap.CreateFlat(5, 5));
        // Four neighbours are 72 s away. The northern one has the lowest index.
        Assert.Equal([12, 7], Route(plain, 12, c => c is 7 or 11 or 13 or 17)!.Cells);
        Assert.Equal([12, 11], Route(plain, 12, c => c is 11 or 13 or 17)!.Cells);
        // A nearer cell with a high index wins over a farther one with a low index.
        Assert.Equal([12, 17], Route(plain, 12, c => c is 6 or 17)!.Cells);
        // The straight step settles before the diagonal one and keeps the destination. That holds from both ends.
        Assert.Equal([0, 1, 7], Route(plain, 0, c => c == 7)!.Cells);
        Assert.Equal([7, 6, 0], Route(plain, 7, c => c == 0)!.Cells);
        Assert.Equal([24, 23, 17], Route(plain, 24, c => c == 17)!.Cells);

        // Both ways round a lake take 288 s. The last cells before the goal tie at 216 s, and 9 is below 11.
        CellView[] cells = [.. Enumerable.Repeat(Grass, 12)];
        cells[7] = Lake;
        Assert.Equal([4, 3, 6, 9, 10], Route(WalkGraph.Build(TerrainMap.Create(3, 4, cells)), 4, c => c == 10)!.Cells);
    }

    [Fact]
    public void StartNeverCountsAndTimeCanRunOut()
    {
        WalkGraph graph = WalkGraph.Build(TerrainMap.CreateFlat(5, 1));
        Assert.Equal([2, 1], Route(graph, 2, _ => true)!.Cells);
        Assert.Null(Route(graph, 2, c => c == 2));
        Assert.Equal(144, graph.FastestRoute(2, c => c == 4, (_, _) => false, Rules, 144)!.Seconds);
        Assert.Null(graph.FastestRoute(2, c => c == 4, (_, _) => false, Rules, 143));
        Assert.Null(graph.FastestRoute(2, _ => true, (_, _) => false, Rules, 0));
    }

    [Fact]
    public void EstablishedPathsAttractTheRoute()
    {
        WalkGraph graph = WalkGraph.Build(TerrainMap.CreateFlat(5, 2));
        // A path on the lower row alone is no help, since 102 + 62 + 62 + 102 = 328 s against 288 s straight on.
        var asked = new List<(int Low, int High)>();
        Assert.Equal([0, 1, 2, 3, 4], graph.FastestRoute(0, c => c == 4, (low, high) => low >= 5 && high >= 5, Rules)!.Cells);
        WalkRoute path = graph.FastestRoute(4, c => c == 0, (low, high) =>
        {
            asked.Add((low, high));
            return high == low + 1;
        }, Rules)!;
        Assert.Equal([62, 62, 62, 62], path.EdgeSeconds);
        Assert.Equal(248, path.Seconds);
        Assert.All(asked, pair => Assert.True(pair.Low < pair.High));
        // A worn diagonal beats the straight step beside it.
        Assert.Equal([0, 6, 7], graph.FastestRoute(0, c => c == 7, (low, high) => (low, high) == (0, 6), Rules)!.Cells);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(7, false)]
    [InlineData(42, true)]
    public void GeneratedRegionsMatchASecondCalculation(ulong seed, bool coast)
    {
        TerrainMap map = TerrainGenerator.Generate(seed, 64, 48, new TerrainSettings(coast));
        var oracle = new WalkOracle(map);
        WalkGraph cold = WalkGraph.Build(map);
        oracle.AssertEdges(cold);
        WalkGraph warm = WalkGraph.Of(map);
        Assert.Same(warm, WalkGraph.Of(map));
        for (ulong i = 0; i < 12; i++)
        {
            int start = (int)(KeyedRandom.Draw(seed, 1, i, 7, 0, 0) % (64 * 48));
            int goal = (int)(KeyedRandom.Draw(seed, 2, i, 7, 0, 0) % (64 * 48));
            if (map.Cells[start].IsOpenWater)
            {
                continue;
            }

            foreach (Func<int, bool> qualifies in new Func<int, bool>[] { oracle.IsForest, c => c == goal })
            {
                int[]? expected = oracle.Route(start, qualifies, IsPath, 4_000);
                // The same graph answers twice, before and after other queries, and a new one answers alike.
                foreach (WalkGraph graph in new[] { warm, cold, warm, WalkGraph.Build(map) })
                {
                    WalkRoute? route = graph.FastestRoute(start, qualifies, IsPath, Rules, 4_000);
                    Assert.Equal(expected, route?.Cells.ToArray());
                    Assert.Equal(expected?.Zip(expected.Skip(1), (a, b) => oracle.Seconds(a, b, IsPath(Math.Min(a, b), Math.Max(a, b)))!.Value), route?.EdgeSeconds);
                }
            }
        }

        // One edge in four is a path. The graph may also ask about a pair that reaches past the map.
        bool IsPath(int low, int high) => low >= 0 && KeyedRandom.Draw(seed, 3, (ulong)low, 7, (ulong)high, 0) % 4 == 0;
    }

    [Fact]
    public void RandomRiversMatchASecondCalculation()
    {
        // Denser water than the generator makes: every second cell sends a river to some neighbour or off the map.
        (int Fords, int Hard) met = (0, 0);
        for (ulong seed = 0; seed < 60; seed++)
        {
            TerrainMap map = Scribble(seed);
            var oracle = new WalkOracle(map);
            WalkGraph graph = WalkGraph.Build(map);
            oracle.AssertEdges(graph);
            int start = Array.FindIndex([.. map.Cells], c => !c.IsOpenWater);
            for (int goal = 0; goal < map.Cells.Length; goal += 5)
            {
                Assert.Equal(oracle.Route(start, c => c == goal, (_, _) => false, long.MaxValue), Route(graph, start, c => c == goal)?.Cells.ToArray());
            }

            met = (met.Fords + oracle.Met.Fords, met.Hard + oracle.Met.Hard);
        }

        Assert.True(met.Fords > 100 && met.Hard > 100, $"Too few crossings to compare: {met}");
    }

    private static TerrainMap Scribble(ulong seed)
    {
        const int Side = 7;
        CellView[] cells = [.. Enumerable.Range(0, Side * Side).Select(i => (Draw(1, i) % 10) switch
        {
            0 or 1 => Lake,
            2 => FoundingMaps.Rock,
            3 => Grass with { ElevationCm = 100 + (int)(Draw(2, i) % 3_000) },
            _ => Grass,
        })];
        var rivers = new List<RiverSegment>();
        for (int i = 0; i < cells.Length; i++)
        {
            int toX = i % Side + (int)(Draw(3, i) % 3) - 1;
            int toY = i / Side + (int)(Draw(4, i) % 3) - 1;
            bool diagonal = toX != i % Side && toY != i / Side;
            bool inside = toX is >= 0 and < Side && toY is >= 0 and < Side;
            if (Draw(5, i) % 2 == 0 || toY * Side + toX == i || (!inside && diagonal))
            {
                continue;
            }

            long x = i % Side * 10_000L + 5_000;
            long y = i / Side * 10_000L + 5_000;
            long reach = inside ? 10_000 : 5_000;
            int mean = new[] { 0, 50, 900, 10_000 }[Draw(6, i) % 4];
            var river = new RiverSegment(x, y, x + (toX - i % Side) * reach, y + (toY - i / Side) * reach, mean, Math.Min(mean, 5));
            try
            {
                TerrainMap.Create(Side, Side, cells, [.. rivers, river]);
                rivers.Add(river);
            }
            catch (ArgumentException)
            {
                // It would close a loop.
            }
        }

        return TerrainMap.Create(Side, Side, cells, rivers);

        ulong Draw(ulong field, int cell) => KeyedRandom.Draw(seed, field, (ulong)cell, 7, 0, 0);
    }

    private static TerrainMap ColumnRiver(int mean, int dry) => Plain(5, 3, mean, dry, (2, 0, 2, 1), (2, 1, 2, 2), (2, 2, 2, 3));

    private static TerrainMap Plain(int width, int height, params (int X, int Y, int ToX, int ToY)[] rivers) =>
        Plain(width, height, 100, 5, rivers);

    /// <summary>Level grass with rivers between cells. A river to a row below the map stops at its edge.</summary>
    private static TerrainMap Plain(int width, int height, int mean, int dry, params (int X, int Y, int ToX, int ToY)[] rivers) =>
        TerrainMap.Create(width, height, Enumerable.Repeat(Grass, width * height), rivers.Select(r => new RiverSegment(
            r.X * 10_000 + 5_000, r.Y * 10_000 + 5_000, r.ToX * 10_000 + 5_000, Math.Min(r.ToY * 10_000 + 5_000, height * 10_000), mean, dry)));

    private static int? Cost(WalkGraph graph, int width, int x, int y, int toX, int toY) =>
        graph.EdgeSeconds(y * width + x, toY * width + toX, false, Rules);

    private static WalkRoute? Route(WalkGraph graph, int start, Func<int, bool> qualifies) =>
        graph.FastestRoute(start, qualifies, (_, _) => false, Rules);
}
