using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>
/// A second calculation of edge costs and routes from docs/walking.md. It shares only the Phase 1 site data with
/// production: fords come from a rational intersection and routes from repeated relaxation instead of a queue.
/// </summary>
internal sealed class WalkOracle
{
    private static readonly WalkingRules Rules = Catalogue.Current.Walking;

    private readonly TerrainMap _map;
    private readonly SiteMap _sites;
    private readonly Dictionary<int, RiverSegment> _rivers;

    public WalkOracle(TerrainMap map)
    {
        _map = map;
        _sites = SiteMap.Of(map);
        _rivers = map.Rivers.ToDictionary(r => CellAt(r.X1Cm, r.Y1Cm)!.Value);
    }

    /// <summary>River crossings met so far, so that a comparison can show that it covered some.</summary>
    public (int Fords, int Hard) Met { get; private set; }

    /// <summary>Every pair of neighbours once, with the lower cell first, whether or not the way is open.</summary>
    public IEnumerable<(int Low, int High)> Pairs()
    {
        for (int cell = 0; cell < _map.Cells.Length; cell++)
        {
            foreach (int other in Around(cell).Where(o => o > cell))
            {
                yield return (cell, other);
            }
        }
    }

    public int? Seconds(int from, int to, bool onPath)
    {
        int width = _map.WidthCells;
        int column = from % width;
        int row = from / width;
        int toColumn = to % width;
        int toRow = to / width;
        bool diagonal = column != toColumn && row != toRow;
        if (Walk(from) is not { } a || Walk(to) is not { } b
            || (diagonal && (Walk(row * width + toColumn) is null || Walk(toRow * width + column) is null)))
        {
            return null;
        }

        int fords = 0;
        for (int y = row - 2; y <= row + 2; y++)
        {
            for (int x = column - 2; x <= column + 2; x++)
            {
                if (x < 0 || x >= width || !_rivers.TryGetValue(y * width + x, out RiverSegment river) || !Meets(from, to, river))
                {
                    continue;
                }

                switch (Crossing(y * width + x))
                {
                    case RiverCrossing.Hard:
                        Met = (Met.Fords, Met.Hard + 1);
                        return null;
                    case RiverCrossing.Ford:
                        Met = (Met.Fords + 1, Met.Hard);
                        fords++;
                        break;
                }
            }
        }

        long scaled = (long)(a + b) * (diagonal ? 14_142 : 10_000) * (onPath ? 85 : 100);
        return (int)(scaled / 2_000_000 + (scaled % 2_000_000 == 0 ? 0 : 1)) + 120 * fords;
    }

    /// <summary>The cells of the documented route, or null.</summary>
    public int[]? Route(int start, Func<int, bool> qualifies, Func<int, int, bool> isPath, long maxSeconds)
    {
        var costs = new Dictionary<(int, int), int?>();
        var best = new Dictionary<int, long> { [start] = 0 };
        for (HashSet<int> changed = [start]; changed.Count > 0;)
        {
            var next = new HashSet<int>();
            foreach (int cell in changed)
            {
                foreach (int other in Around(cell))
                {
                    if (Cost(cell, other) is { } cost && best[cell] + cost <= maxSeconds
                        && best[cell] + cost < best.GetValueOrDefault(other, long.MaxValue))
                    {
                        best[other] = best[cell] + cost;
                        next.Add(other);
                    }
                }
            }

            changed = next;
        }

        int[] goals = [.. best.Keys.Where(c => c != start && qualifies(c)).OrderBy(c => best[c]).ThenBy(c => c).Take(1)];
        if (goals.Length == 0)
        {
            return null;
        }

        // Costs are positive, so cells settle by time and then index. The first to offer the best time stays.
        var route = new List<int> { goals[0] };
        while (route[^1] != start)
        {
            int cell = route[^1];
            route.Add(Around(cell)
                .Where(u => best.ContainsKey(u) && Cost(u, cell) is { } cost && best[u] + cost == best[cell])
                .OrderBy(u => best[u]).ThenBy(u => u).First());
        }

        route.Reverse();
        return [.. route];

        int? Cost(int from, int to)
        {
            (int, int) key = (Math.Min(from, to), Math.Max(from, to));
            if (!costs.TryGetValue(key, out int? cost))
            {
                costs[key] = cost = Seconds(key.Item1, key.Item2, isPath(key.Item1, key.Item2));
            }

            return cost;
        }
    }

    public bool IsForest(int cell) => _map.Cells[cell].BiomeKey == Biomes.Forest && Walk(cell) is not null;

    private int? Walk(int cell) => FoundingMaps.Site(_sites, _map.WidthCells, cell).WalkSeconds;

    private IEnumerable<int> Around(int cell)
    {
        int width = _map.WidthCells;
        for (int y = Math.Max(0, cell / width - 1); y <= Math.Min(_map.HeightCells - 1, cell / width + 1); y++)
        {
            for (int x = Math.Max(0, cell % width - 1); x <= Math.Min(width - 1, cell % width + 1); x++)
            {
                if (y * width + x != cell)
                {
                    yield return y * width + x;
                }
            }
        }
    }

    private RiverCrossing Crossing(int source)
    {
        SiteView site = FoundingMaps.Site(_sites, _map.WidthCells, source);
        if (!_map.Cells[source].IsOpenWater)
        {
            return site.Crossing;
        }

        RiverSegment outlet = _rivers[source];
        if (outlet is { MeanFlowLps: < 1, DryFlowLps: < 5 })
        {
            return RiverCrossing.None;
        }

        var seen = new HashSet<int>();
        int? cell = source;
        while (cell is { } at && _map.Cells[at].IsOpenWater && seen.Add(at))
        {
            cell = _rivers.TryGetValue(at, out RiverSegment next) ? CellAt(next.X2Cm, next.Y2Cm) : null;
        }

        return cell is not { } land || _map.Cells[land].IsOpenWater || outlet.WidthCm >= 1_000
            || _map.SlopePpm(land % _map.WidthCells, land / _map.WidthCells) >= 150_000 ? RiverCrossing.Hard : RiverCrossing.Ford;
    }

    /// <summary>Solves P + t(Q − P) = A + s(B − A) and asks for both fractions strictly between zero and one.</summary>
    private bool Meets(int from, int to, RiverSegment river)
    {
        PointCm p = Shifted(from);
        PointCm q = Shifted(to);
        long walkX = q.XCm - p.XCm;
        long walkY = q.YCm - p.YCm;
        long flowX = river.X2Cm - river.X1Cm;
        long flowY = river.Y2Cm - river.Y1Cm;
        long under = walkX * flowY - walkY * flowX;
        long gapX = river.X1Cm - p.XCm;
        long gapY = river.Y1Cm - p.YCm;
        long t = gapX * flowY - gapY * flowX;
        long s = gapX * walkY - gapY * walkX;
        (t, s, under) = under < 0 ? (-t, -s, -under) : (t, s, under);
        return under != 0 && t > 0 && t < under && s > 0 && s < under;

        PointCm Shifted(int cell) => new(
            cell % _map.WidthCells * 10_000L + 5_001, cell / _map.WidthCells * 10_000L + 5_002);
    }

    private int? CellAt(long x, long y) => WorldScale.TryCellAtCm(_map.WidthCells, _map.HeightCells, x, y, out int column, out int row)
        ? row * _map.WidthCells + column : null;

    /// <summary>Compares one map's every edge in both directions, with and without a path.</summary>
    public void AssertEdges(WalkGraph graph)
    {
        foreach (var (low, high) in Pairs())
        {
            foreach (bool onPath in new[] { false, true })
            {
                int? expected = Seconds(low, high, onPath);
                int? there = graph.EdgeSeconds(low, high, onPath, Rules);
                int? back = graph.EdgeSeconds(high, low, onPath, Rules);
                Assert.True(expected == there && expected == back,
                    $"{low} to {high}{(onPath ? " on a path" : "")}: expected {expected}, but {there} there and {back} back");
            }
        }
    }
}
