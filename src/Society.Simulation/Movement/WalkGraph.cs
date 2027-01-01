using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Society.Simulation;

/// <summary>A walk from the first cell to the last, with the duration of each edge. Empty edges mean no move.</summary>
public sealed record WalkRoute(ImmutableArray<int> Cells, ImmutableArray<int> EdgeSeconds)
{
    public long Seconds => EdgeSeconds.Sum(s => (long)s);
}

/// <summary>Where people can walk on one terrain map and how long it takes. See docs/walking.md, "Routes and fords".</summary>
/// <remarks>Safe to share between threads. Only the walking times are filled in later, and each has one possible value.</remarks>
public sealed class WalkGraph
{
    private const long StraightCm = WorldScale.CmPerCell;
    private const long DiagonalCm = 14_142;

    // Rivers and walkers share cell centres. For crossing tests only, a walk moves by this much, which puts each
    // centre on one bank and keeps any of the eight directions from lying along a river.
    private const long BankXCm = 1;
    private const long BankYCm = 2;

    private const int Closed = -1;

    /// <summary>One of each pair of opposite steps, so that every edge is met once from its lower cell.</summary>
    private static readonly (int X, int Y)[] Forward = [(1, 0), (-1, 1), (0, 1), (1, 1)];

    private static readonly ConditionalWeakTable<TerrainMap, WalkGraph> Cache = [];

    private readonly TerrainMap _terrain;
    private readonly int _width;

    /// <summary>Seconds to cross each cell, closed, or zero if not worked out yet.</summary>
    private readonly int[] _walkSeconds;

    /// <summary>The number of fords on each edge that meets flowing water, or closed.</summary>
    private readonly Dictionary<(int Low, int High), int> _fords = [];

    private WalkGraph(TerrainMap terrain)
    {
        _terrain = terrain;
        _width = terrain.WidthCells;
        _walkSeconds = new int[terrain.Cells.Length];
        var rivers = new Dictionary<int, RiverSegment>(terrain.Rivers.Length);
        foreach (RiverSegment river in terrain.Rivers)
        {
            rivers.Add(CellAt(river.X1Cm, river.Y1Cm), river);
        }

        foreach (var (source, river) in rivers)
        {
            if (river.Regime != RiverRegime.DryBed)
            {
                AddCrossings(source, river, rivers);
            }
        }
    }

    /// <summary>The graph of a map, built once while the map is in use.</summary>
    public static WalkGraph Of(TerrainMap terrain) => Cache.GetValue(terrain, static map => new WalkGraph(map));

    /// <summary>A new graph that shares nothing, for checking that the cache never changes a route.</summary>
    public static WalkGraph Build(TerrainMap terrain) => new(terrain);

    /// <summary>
    /// Seconds to walk between two neighbouring cells, fords included, or null if they are not neighbours on the map
    /// or the way is closed. The same in both directions.
    /// </summary>
    /// <param name="onPath">Whether the edge has an established path.</param>
    public int? EdgeSeconds(int from, int to, bool onPath, WalkingRules rules)
    {
        if (from < 0 || to < 0 || from >= _walkSeconds.Length || to >= _walkSeconds.Length)
        {
            return null;
        }

        int x = to % _width - from % _width;
        int y = to / _width - from / _width;
        if (x is < -1 or > 1 || y is < -1 or > 1 || (x, y) == (0, 0))
        {
            return null;
        }

        int first = WalkSeconds(from);
        int last = WalkSeconds(to);
        bool diagonal = x != 0 && y != 0;
        if (first == Closed || last == Closed
            || (diagonal && (WalkSeconds(from + x) == Closed || WalkSeconds(from + y * _width) == Closed)))
        {
            return null;
        }

        int fords = _fords.GetValueOrDefault((Math.Min(from, to), Math.Max(from, to)));
        if (fords == Closed)
        {
            return null;
        }

        const long Scale = 2 * StraightCm * 100;
        long work = ((long)first + last) * (diagonal ? DiagonalCm : StraightCm) * (100 - (onPath ? rules.PathDiscountPercent : 0));
        return checked((int)((work + Scale - 1) / Scale + (long)rules.FordSeconds * fords));
    }

    /// <summary>
    /// The fastest way to the first qualifying cell other than the start, or null if none can be reached in time.
    /// </summary>
    /// <param name="qualifies">Whether a cell can be the destination.</param>
    /// <param name="isPath">Whether the edge between a lower and a higher cell index has an established path.</param>
    /// <param name="maxSeconds">Longest time one way.</param>
    public WalkRoute? FastestRoute(
        int start, Func<int, bool> qualifies, Func<int, int, bool> isPath, WalkingRules rules, long maxSeconds = long.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, _walkSeconds.Length);
        var best = new Dictionary<int, (long Seconds, int Previous)> { [start] = (0, start) };
        var open = new PriorityQueue<int, (long Seconds, int Cell)>();
        open.Enqueue(start, (0, start));
        while (open.TryDequeue(out int cell, out var at))
        {
            if (at.Seconds > best[cell].Seconds)
            {
                continue;
            }

            if (cell != start && qualifies(cell))
            {
                return RouteTo(cell);
            }

            foreach (var (x, y) in Drainage.Neighbours)
            {
                int column = cell % _width + x;
                int next = cell + y * _width + x;
                if (column < 0 || column >= _width || next < 0 || next >= _walkSeconds.Length
                    || EdgeSeconds(cell, next, isPath(Math.Min(cell, next), Math.Max(cell, next)), rules) is not { } edge)
                {
                    continue;
                }

                long seconds = checked(at.Seconds + edge);
                if (seconds <= maxSeconds && (!best.TryGetValue(next, out var known) || seconds < known.Seconds))
                {
                    best[next] = (seconds, cell);
                    open.Enqueue(next, (seconds, next));
                }
            }
        }

        return null;

        WalkRoute RouteTo(int destination)
        {
            var cells = new List<int> { destination };
            var edges = new List<int>();
            for (int cell = destination; cell != start; cell = best[cell].Previous)
            {
                int previous = best[cell].Previous;
                cells.Add(previous);
                edges.Add(checked((int)(best[cell].Seconds - best[previous].Seconds)));
            }

            cells.Reverse();
            edges.Reverse();
            return new WalkRoute([.. cells], [.. edges]);
        }
    }

    /// <summary>Counts one flowing river on every open edge that it crosses.</summary>
    private void AddCrossings(int source, RiverSegment river, Dictionary<int, RiverSegment> rivers)
    {
        // A river reaches at most one cell from its source, and an edge one cell from its lower end.
        const int Reach = 2;
        RiverCrossing? crossing = null;
        int bottom = Math.Min(source / _width + Reach, _terrain.HeightCells - 1);
        int right = Math.Min(source % _width + Reach, _width - 1);
        for (int row = Math.Max(source / _width - Reach, 0); row <= bottom; row++)
        {
            for (int column = Math.Max(source % _width - Reach, 0); column <= right; column++)
            {
                foreach (var (x, y) in Forward)
                {
                    int low = row * _width + column;
                    int high = low + y * _width + x;
                    if (column + x < 0 || column + x >= _width || row + y >= _terrain.HeightCells
                        || !Crosses(river, PointCm.CentreOf(column, row), PointCm.CentreOf(column + x, row + y))
                        || WalkSeconds(low) == Closed || WalkSeconds(high) == Closed)
                    {
                        continue;
                    }

                    crossing ??= Classify(source, river, rivers);
                    int known = _fords.GetValueOrDefault((low, high));
                    _fords[(low, high)] = known == Closed || crossing == RiverCrossing.Hard ? Closed : known + 1;
                }
            }
        }
    }

    /// <summary>
    /// How hard a flowing river is to cross. Open water has no slope of its own, so a lake outlet takes that of the
    /// first land downstream, and cannot be crossed if there is none.
    /// </summary>
    private RiverCrossing Classify(int source, RiverSegment river, Dictionary<int, RiverSegment> rivers)
    {
        int cell = source;
        RiverSegment reach = river;
        for (int steps = 0; _terrain.Cells[cell].IsOpenWater; steps++)
        {
            // More steps than rivers would mean a repeated cell. An end off a cell centre has left the map.
            if (steps > rivers.Count || (steps > 0 && !rivers.TryGetValue(cell, out reach))
                || reach.X2Cm % WorldScale.CmPerCell != WorldScale.CmPerCell / 2
                || reach.Y2Cm % WorldScale.CmPerCell != WorldScale.CmPerCell / 2)
            {
                return RiverCrossing.Hard;
            }

            cell = CellAt(reach.X2Cm, reach.Y2Cm);
        }

        return SiteMap.Crossing(river, _terrain.SlopePpm(cell % _width, cell / _width));
    }

    /// <summary>Whether a river passes strictly between the ends of a walk on the walk's bank, and the walk between its own.</summary>
    private static bool Crosses(RiverSegment river, PointCm from, PointCm to)
    {
        var a = new PointCm(from.XCm + BankXCm, from.YCm + BankYCm);
        var b = new PointCm(to.XCm + BankXCm, to.YCm + BankYCm);
        var c = new PointCm(river.X1Cm, river.Y1Cm);
        var d = new PointCm(river.X2Cm, river.Y2Cm);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;

        static int Side(PointCm start, PointCm end, PointCm point) => checked(Math.Sign(
            (end.XCm - start.XCm) * (point.YCm - start.YCm) - (end.YCm - start.YCm) * (point.XCm - start.XCm)));
    }

    private int WalkSeconds(int cell)
    {
        int seconds = _walkSeconds[cell];
        if (seconds == 0)
        {
            seconds = SiteMap.WalkSeconds(_terrain.Cells[cell], _terrain.SlopePpm(cell % _width, cell / _width)) ?? Closed;
            _walkSeconds[cell] = seconds;
        }

        return seconds;
    }

    private int CellAt(long xCm, long yCm) => (int)(yCm / WorldScale.CmPerCell) * _width + (int)(xCm / WorldScale.CmPerCell);
}
