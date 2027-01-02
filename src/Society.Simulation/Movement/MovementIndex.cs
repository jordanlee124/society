using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Society.Simulation;

/// <summary>Answers a view's reads by area for one committed tick.</summary>
internal sealed class MovementIndex
{
    private readonly ImmutableArray<Settlement> _settlements;
    private readonly ImmutableArray<Person> _people;
    private readonly ImmutableDictionary<ulong, int> _residents;
    private readonly ImmutableDictionary<ulong, ulong> _homes;
    private readonly ImmutableArray<Household> _households;
    private readonly Transport _transport;
    private readonly ImmutableArray<WalkRow> _motion;
    private readonly WorldRecords _records;
    private readonly ulong _tick;
    private readonly int _widthCells;
    private readonly int _heightCells;
    private readonly SpatialIndex<Person> _positions;
    private readonly SpatialIndex<WalkRow> _walks;
    private readonly SpatialIndex<WearRow> _wear;

    private MovementIndex(WorldState world, MovementIndex? earlier)
    {
        _records = world.Records;
        _tick = world.Tick;
        _settlements = world.Settlements;
        _people = world.People;
        _households = world.Households;
        _transport = world.Transport;
        _motion = world.Motion;
        _widthCells = world.Terrain.WidthCells;
        _heightCells = world.Terrain.HeightCells;
        _homes = earlier is not null && earlier._households == _households ? earlier._homes
            : _households.ToImmutableDictionary(h => h.Id, h => h.SettlementId);

        var people = Changes(earlier?._people ?? [], _people, p => p.Id);
        _positions = (earlier?._positions ?? new SpatialIndex<Person>(p => [new BoundsCm(p.XCm, p.YCm, p.XCm, p.YCm)]))
            .With(people.Select(c => (c.Key, Living(c.Old), Living(c.New))));
        _residents = earlier is not null && ReferenceEquals(_homes, earlier._homes)
            && people.TrueForAll(c => (c.Old?.Life, c.Old?.HouseholdId) == (c.New?.Life, c.New?.HouseholdId))
            ? earlier._residents
            : _people.Where(p => p.Life == LifeStatus.Alive).GroupBy(p => _homes[p.HouseholdId])
                .ToImmutableDictionary(g => g.Key, g => g.Count());

        _walks = new SpatialIndex<WalkRow>(Steps).With(_motion.Select(w => (w.Id, (WalkRow?)null, (WalkRow?)w)));

        ulong cells = (ulong)world.Terrain.Cells.Length;
        var wear = Changes(earlier?._transport.Wear ?? [], _transport.Wear, w => (ulong)w.LowCell * cells + (ulong)w.HighCell);
        _wear = (earlier?._wear ?? new SpatialIndex<WearRow>(w => [Box(w.From, w.To)]))
            .With(wear.Select(c => (c.Key, RowOf(c.Old), RowOf(c.New))));
        Dispatch = new DispatchView(_transport.DispatchTick, _transport.Outcome, [.. _transport.Walkers.Select(w => w.PersonId)]);

        static Person? Living(Person? person) => person?.Life == LifeStatus.Alive ? person : null;
    }

    public DispatchView Dispatch { get; }

    /// <param name="earlier">The index of an earlier tick of the same world, whose unchanged parts are shared.</param>
    public static MovementIndex Of(WorldState world, MovementIndex? earlier = null) => new(world, earlier);

    public QueryPage<PersonRow> PeopleIn(BoundsCm bounds, ulong afterId, int limit)
    {
        RequireLimit(limit);
        QueryPage<Person> page = _positions.Read(Clip(bounds), afterId, limit, p =>
            p.XCm >= bounds.Left && p.XCm < bounds.Right && p.YCm >= bounds.Top && p.YCm < bounds.Bottom);
        return new QueryPage<PersonRow>(
            [.. page.Rows.Select(p => new PersonRow(p.Id, p.HouseholdId, p.XCm, p.YCm, Stage(p.Id)))],
            page.Next, page.BucketsVisited, page.CandidatesExamined);
    }

    public QueryPage<WalkRow> WalksThrough(BoundsCm bounds, ulong afterId, int limit)
    {
        RequireLimit(limit);
        BoundsCm inside = Clip(bounds);
        return _walks.Read(inside, afterId, limit, walk =>
        {
            for (int i = 1; i < walk.Waypoints.Length; i++)
            {
                if (Crosses(walk.Waypoints[i - 1], walk.Waypoints[i], inside))
                {
                    return true;
                }
            }

            return false;
        });
    }

    public bool TryPerson(ulong id, [NotNullWhen(true)] out PersonView? person)
    {
        int at = Find(_people, id, p => p.Id);
        if (at < 0)
        {
            person = null;
            return false;
        }

        Person found = _people[at];
        int walk = Find(_motion, id, w => w.Id);
        int camp = Find(_settlements, _homes[found.HouseholdId], s => s.Id);
        person = new PersonView(
            found, _settlements[camp], Stage(id),
            _transport.WalkerOf(id) is { } walker ? Describe(walker, found) : null, walk < 0 ? [] : _motion[walk].Waypoints);
        return true;
    }

    public IReadOnlyList<CampRow> CampsIn(BoundsCm bounds)
    {
        var camps = new List<CampRow>();
        foreach (Settlement camp in _settlements)
        {
            PointCm at = PointCm.CentreOf(camp.Column, camp.Row);
            if (at.XCm >= bounds.Left && at.XCm < bounds.Right && at.YCm >= bounds.Top && at.YCm < bounds.Bottom)
            {
                camps.Add(new CampRow(camp.Id, camp.Column, camp.Row, at.XCm, at.YCm, _residents.GetValueOrDefault(camp.Id)));
            }
        }

        return camps;
    }

    public IReadOnlyList<WearRow> WearIn(BoundsCm bounds)
    {
        BoundsCm inside = Clip(bounds);
        return _wear.Read(inside, 0, int.MaxValue - 1, w => Crosses(w.From, w.To, inside)).Rows;
    }

    private string Stage(ulong id) => _transport.WalkerOf(id)?.Stage ?? WalkStages.AtCamp;

    private WalkView Describe(Walker walker, Person person)
    {
        ImmutableArray<PointCm> route = [.. walker.Cells.Select(CentreOf)];
        int last = route.Length - 1;
        var remaining = new List<PointCm>();
        if (walker.Stage != WalkStages.Done)
        {
            remaining.Add(new PointCm(person.XCm, person.YCm));
            int back = last;
            if (walker.Stage == WalkStages.Return)
            {
                back = walker.EdgeIndex!.Value + 1;
            }
            else if (walker.Stage != WalkStages.Work)
            {
                remaining.AddRange(route.Skip((walker.EdgeIndex ?? 0) + 1));
            }

            for (int i = back - 1; i >= 0; i--)
            {
                remaining.Add(route[i]);
            }
        }

        Catalogue catalogue = _records.Catalogue;
        // Trips end before midnight, so the season of a saved trip is the one in progress.
        long done = Math.Min(walker.PlannedUnits, WorkRates.UnitsDone(
            walker.Activity, walker.WorkedSeconds, walker.Tool, SimulationCalendar.SeasonAt(_tick), catalogue));
        return new WalkView(
            walker.Activity, walker.Site % _widthCells, walker.Site / _widthCells, walker.DepartTick, route, [.. remaining],
            walker.EdgeSeconds.Sum(s => (long)s), walker.PlannedWorkSeconds, walker.UsedSeconds - walker.WorkedSeconds,
            walker.WorkedSeconds, walker.UsedSeconds, catalogue.Walking.DailySeconds, walker.PlannedUnits, done, walker.Tool, walker.Cargo);
    }

    private BoundsCm Clip(BoundsCm bounds) => new(
        Math.Max(bounds.Left, 0), Math.Max(bounds.Top, 0),
        Math.Min(bounds.Right, _widthCells * WorldScale.CmPerCell), Math.Min(bounds.Bottom, _heightCells * WorldScale.CmPerCell));

    private PointCm CentreOf(int cell) => PointCm.CentreOf(cell % _widthCells, cell / _widthCells);

    private WearRow? RowOf(Wear? wear) => wear is null ? null
        : new WearRow(wear.LowCell, wear.HighCell, CentreOf(wear.LowCell), CentreOf(wear.HighCell), wear.Passes, wear.Active);

    private static IEnumerable<BoundsCm> Steps(WalkRow walk) => walk.Waypoints.Zip(walk.Waypoints.Skip(1), (a, b) =>
        Box(new PointCm(a.XCm, a.YCm), new PointCm(b.XCm, b.YCm)));

    private static BoundsCm Box(PointCm a, PointCm b) => new(
        Math.Min(a.XCm, b.XCm), Math.Min(a.YCm, b.YCm), Math.Max(a.XCm, b.XCm), Math.Max(a.YCm, b.YCm));

    private static bool Crosses(TimedWaypoint from, TimedWaypoint to, BoundsCm bounds) =>
        Crosses(new PointCm(from.XCm, from.YCm), new PointCm(to.XCm, to.YCm), bounds);

    /// <summary>
    /// Whether any point of a straight line lies in the half-open bounds. Exact: keeps the part of the line inside
    /// each edge as two fractions, each marked if the end itself is left out.
    /// </summary>
    internal static bool Crosses(PointCm from, PointCm to, BoundsCm bounds)
    {
        (Int128 Top, Int128 Under, bool Open) first = (0, 1, false);
        (Int128 Top, Int128 Under, bool Open) last = (1, 1, false);
        long x = to.XCm - from.XCm;
        long y = to.YCm - from.YCm;
        // Each call keeps t where offset + t × slope is at least zero, or above zero for an excluded edge.
        return !bounds.IsEmpty
            && Keep(from.XCm - bounds.Left, x, false) && Keep(bounds.Right - from.XCm, -x, true)
            && Keep(from.YCm - bounds.Top, y, false) && Keep(bounds.Bottom - from.YCm, -y, true);

        bool Keep(long offset, long slope, bool open)
        {
            if (slope == 0)
            {
                return open ? offset > 0 : offset >= 0;
            }

            (Int128 Top, Int128 Under, bool Open) at = slope > 0 ? (-(Int128)offset, slope, open) : (offset, -(Int128)slope, open);
            if (slope > 0)
            {
                int order = (at.Top * first.Under).CompareTo(first.Top * at.Under);
                first = order > 0 || (order == 0 && open) ? at : first;
            }
            else
            {
                int order = (at.Top * last.Under).CompareTo(last.Top * at.Under);
                last = order < 0 || (order == 0 && open) ? at : last;
            }

            int gap = (first.Top * last.Under).CompareTo(last.Top * first.Under);
            return gap < 0 || (gap == 0 && !first.Open && !last.Open);
        }
    }

    private static void RequireLimit(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IWorldView.MaxPageSize);
    }

    /// <summary>Pairs two lists in key order and returns the entries that are not the same object.</summary>
    private static List<(ulong Key, T? Old, T? New)> Changes<T>(ImmutableArray<T> before, ImmutableArray<T> after, Func<T, ulong> key)
        where T : class
    {
        var changes = new List<(ulong Key, T? Old, T? New)>();
        if (before == after)
        {
            return changes;
        }

        int i = 0;
        int j = 0;
        while (i < before.Length || j < after.Length)
        {
            ulong old = i < before.Length ? key(before[i]) : ulong.MaxValue;
            ulong now = j < after.Length ? key(after[j]) : ulong.MaxValue;
            T? was = old <= now && i < before.Length ? before[i++] : null;
            T? @is = now <= old && j < after.Length ? after[j++] : null;
            if (!ReferenceEquals(was, @is))
            {
                changes.Add((Math.Min(old, now), was, @is));
            }
        }

        return changes;
    }

    private static int Find<T>(ImmutableArray<T> sorted, ulong id, Func<T, ulong> key)
    {
        int low = 0;
        int high = sorted.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ulong at = key(sorted[middle]);
            if (at == id)
            {
                return middle;
            }

            (low, high) = at < id ? (middle + 1, high) : (low, middle - 1);
        }

        return -1;
    }
}
