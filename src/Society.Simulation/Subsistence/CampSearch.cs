using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Society.Simulation;

/// <summary>
/// Every cell that can be reached from a camp and left again in a working day, at the prices of one morning. Shared by all
/// households, and kept while the map and its dawn paths stay the same. Never saved.
/// </summary>
public sealed class CampSearch
{
    /// <summary>Searches kept for each map, newest last. A host and its older views need only a few.</summary>
    private const int Kept = 4;

    private static readonly ConditionalWeakTable<TerrainMap, List<CampSearch>> Cache = [];

    private readonly TerrainMap _terrain;
    private readonly int _camp;
    private readonly WalkingRules _rules;
    private readonly ImmutableArray<(int Low, int High)> _paths;

    /// <summary>One-way seconds by cell, or <see cref="int.MaxValue"/> out of reach.</summary>
    private readonly int[] _seconds;

    /// <summary>The cell before each reached one on the way from the camp.</summary>
    private readonly int[] _previous;

    private CampSites? _sites;

    private CampSearch(TerrainMap terrain, int camp, ImmutableArray<(int Low, int High)> paths, WalkingRules rules)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(camp);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(camp, terrain.Cells.Length);
        (_terrain, _camp, _paths, _rules) = (terrain, camp, paths, rules);
        _seconds = new int[terrain.Cells.Length];
        _previous = new int[terrain.Cells.Length];
        Cells = Explore();
    }

    /// <summary>The search for a camp cell at the dawn paths of this wear, from the cache if it is there.</summary>
    public static CampSearch Of(TerrainMap terrain, int campCell, ImmutableArray<Wear> wear, WalkingRules rules)
    {
        ImmutableArray<(int, int)> paths = PathsIn(wear);
        List<CampSearch> kept = Cache.GetOrCreateValue(terrain);
        lock (kept)
        {
            CampSearch? found = kept.FindLast(s => s._camp == campCell && s._rules == rules && s._paths.SequenceEqual(paths));
            if (found is not null)
            {
                return found;
            }
        }

        // Two threads can both get here. Their results are equal, so either can be kept.
        var search = new CampSearch(terrain, campCell, paths, rules);
        lock (kept)
        {
            kept.Add(search);
            if (kept.Count > Kept)
            {
                kept.RemoveAt(0);
            }
        }

        return search;
    }

    /// <summary>The same without reading or filling the cache, for checking that the cache never changes a result.</summary>
    public static CampSearch Build(TerrainMap terrain, int campCell, ImmutableArray<Wear> wear, WalkingRules rules) =>
        new(terrain, campCell, PathsIn(wear), rules);

    /// <summary>Reachable cells by one-way time, then index. The camp itself is left out.</summary>
    public ImmutableArray<int> Cells { get; }

    /// <summary>Cells that the search settled, with the camp, for measuring.</summary>
    public int VisitedCells => Cells.Length + 1;

    /// <summary>One-way seconds to a cell, or null for the camp and for a cell that cannot be reached in time.</summary>
    public int? SecondsTo(int cell) =>
        cell >= 0 && cell < _seconds.Length && cell != _camp && _seconds[cell] != int.MaxValue ? _seconds[cell] : null;

    /// <summary>The fastest way to a reachable cell, with the tie rules of docs/walking.md.</summary>
    public WalkRoute RouteTo(int cell)
    {
        if (SecondsTo(cell) is null)
        {
            throw new ArgumentOutOfRangeException(nameof(cell), cell, "Not reachable from the camp in time.");
        }

        var cells = new List<int> { cell };
        var edges = new List<int>();
        for (int at = cell; at != _camp; at = _previous[at])
        {
            cells.Add(_previous[at]);
            edges.Add(_seconds[at] - _seconds[_previous[at]]);
        }

        cells.Reverse();
        edges.Reverse();
        return new WalkRoute([.. cells], [.. edges]);
    }

    /// <summary>The reachable cells with each kind of work, listed once for a search.</summary>
    internal CampSites SitesFor(Catalogue catalogue)
    {
        CampSites? sites = _sites;
        if (sites is null || sites.Catalogue != catalogue)
        {
            _sites = sites = new CampSites(_terrain, Cells, catalogue);
        }

        return sites;
    }

    private static ImmutableArray<(int Low, int High)> PathsIn(ImmutableArray<Wear> wear) =>
        [.. wear.Where(w => w.DawnActive).Select(w => (w.LowCell, w.HighCell))];

    /// <summary>
    /// Dijkstra over whole seconds. Every edge takes at least one, so all cells with the same time are known before the
    /// first of them is settled, and sorting them gives the order of <see cref="WalkGraph.FastestRoute"/>.
    /// </summary>
    private ImmutableArray<int> Explore()
    {
        WalkGraph graph = WalkGraph.Of(_terrain);
        int width = _terrain.WidthCells;
        // Going, one second of work and coming back have to fit in a trip.
        int limit = (_rules.TripSeconds - 1) / 2;
        HashSet<(int, int)> paths = [.. _paths];
        HashSet<int> onPath = [.. _paths.SelectMany(p => (int[])[p.Low, p.High])];
        var due = new List<int>?[limit + 1];
        var settled = ImmutableArray.CreateBuilder<int>();
        Array.Fill(_seconds, int.MaxValue);
        _seconds[_camp] = 0;
        _previous[_camp] = _camp;
        due[0] = [_camp];
        for (int now = 0; now <= limit; now++)
        {
            if (due[now] is not { } cells)
            {
                continue;
            }

            due[now] = null;
            cells.Sort();
            foreach (int cell in cells)
            {
                if (_seconds[cell] < now)
                {
                    continue;
                }

                if (cell != _camp)
                {
                    settled.Add(cell);
                }

                bool worn = onPath.Contains(cell);
                foreach (var (x, y) in Drainage.Neighbours)
                {
                    int column = cell % width + x;
                    int next = cell + y * width + x;
                    if (column < 0 || column >= width || next < 0 || next >= _seconds.Length || _seconds[next] <= now
                        || graph.EdgeSeconds(
                            cell, next, worn && paths.Contains((Math.Min(cell, next), Math.Max(cell, next))), _rules) is not { } edge)
                    {
                        continue;
                    }

                    long seconds = (long)now + edge;
                    if (seconds <= limit && seconds < _seconds[next])
                    {
                        _seconds[next] = (int)seconds;
                        _previous[next] = cell;
                        (due[seconds] ??= []).Add(next);
                    }
                }
            }
        }

        return settled.ToImmutable();
    }
}

/// <summary>Cells within reach of a camp that the land suits for each kind of work, nearest first.</summary>
internal sealed class CampSites
{
    public CampSites(TerrainMap terrain, ImmutableArray<int> cells, Catalogue catalogue)
    {
        Catalogue = catalogue;
        var fish = new List<int>();
        var forage = new List<int>();
        var wood = new List<int>();
        var fields = new List<int>();
        foreach (int cell in cells)
        {
            Site full = WildStocks.Full(terrain, cell, isClaimed: false, catalogue.Wild);
            Add(fish, full.FishGrams > 0);
            Add(forage, full.ForageGrams > 0);
            Add(wood, full.TimberGrams > 0);
            Add(fields, CropYield.IsEligible(terrain, cell, catalogue.Crop));

            void Add(List<int> list, bool suits)
            {
                if (suits)
                {
                    list.Add(cell);
                }
            }
        }

        (Fish, Forage, Wood, Fields) = ([.. fish], [.. forage], [.. wood], [.. fields]);
    }

    public Catalogue Catalogue { get; }

    public ImmutableArray<int> Fish { get; }

    public ImmutableArray<int> Forage { get; }

    public ImmutableArray<int> Wood { get; }

    /// <summary>Whether or not somebody has claimed them.</summary>
    public ImmutableArray<int> Fields { get; }
}
