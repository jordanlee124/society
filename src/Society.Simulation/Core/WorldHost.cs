using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Society.Simulation;

/// <summary>Paces a simulation at one hour per real second.</summary>
public sealed class WorldHost : IWorldHost
{
    public const int MaxTicksPerFrame = 4;

    private static readonly TimeSpan TimePerTick = TimeSpan.FromSeconds(1);

    private readonly WorldSimulation _simulation;
    private TimeSpan _outstanding;
    private MovementIndex _index;

    public WorldHost(WorldSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        simulation.World.ThrowIfFaulted();
        _simulation = simulation;
        _index = MovementIndex.Of(simulation.World);
        Current = new WorldView(simulation.World, _index);
    }

    public IWorldView Current { get; private set; }

    public bool IsPaused { get; private set; } = true;

    public void SetPaused(bool paused)
    {
        IsPaused = paused;
        if (paused)
        {
            _outstanding = TimeSpan.Zero;
        }
    }

    public bool TryStep()
    {
        if (!IsPaused)
        {
            return false;
        }

        StepAndPublish();
        return true;
    }

    public int AdvanceFrame(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (IsPaused)
        {
            return 0;
        }

        _outstanding += elapsed;
        int ticks = 0;
        while (ticks < MaxTicksPerFrame && _outstanding >= TimePerTick)
        {
            StepAndPublish();
            _outstanding -= TimePerTick;
            ticks++;
            if (Stop is not null)
            {
                SetPaused(true);
                break;
            }
        }

        return ticks;
    }

    public ulong? Watching { get; private set; }

    public WatchStop? Stop { get; private set; }

    public void Watch(ulong personId)
    {
        Watching = personId;
        Stop = null;
    }

    public void CancelWatch() => Watching = null;

    /// <summary>Digests of the latest committed tick, for comparing hosts.</summary>
    public StateDigests Digest() => CanonicalState.Digest(_simulation.World);

    /// <summary>Saves the latest committed tick. Pacing and the published view stay as they are.</summary>
    public void Save(SaveSlot slot) => slot.Write(_simulation.World);

    private void StepAndPublish()
    {
        _simulation.Step();
        _index = MovementIndex.Of(_simulation.World, _index);
        Current = new WorldView(_simulation.World, _index);
        CheckWatch();
    }

    private void CheckWatch()
    {
        Stop = null;
        if (Watching is not { } person)
        {
            return;
        }

        ImmutableArray<WalkRow> walks = _simulation.World.Motion;
        WalkRow? walk = person == 0 ? walks.FirstOrDefault() : walks.FirstOrDefault(w => w.Id == person);
        if (walk is not null)
        {
            Stop = new WatchStop(Current.Tick, walk);
            Watching = null;
            return;
        }

        DispatchView dispatch = Current.Dispatch;
        bool sent = person == 0 ? dispatch.WalkerIds.Length > 0 : dispatch.WalkerIds.Contains(person);
        if (dispatch.Tick == Current.Tick && !sent)
        {
            Watching = null;
        }
    }

    private sealed class WorldView(WorldState world, MovementIndex index) : IWorldView
    {
        // Terrain maps are immutable, so holding one keeps this view fixed at its tick.
        private readonly TerrainMap _terrain = world.Terrain;
        private readonly SubsistenceReads _subsistence = new(world.Records, world.Tick);
        private readonly IReadOnlyList<HistoryEvent> _events = world.Events;
        private readonly int _eventCount = world.Events.Count;

        public ulong Tick { get; } = world.Tick;

        public int WidthCells => _terrain.WidthCells;

        public int HeightCells => _terrain.HeightCells;

        public ulong TerrainRevision => _terrain.Revision;

        public IReadOnlyList<RiverSegment> Rivers { get; } = world.Terrain.Rivers;

        // Its lists are immutable too.
        public FoundingView? Founding { get; } = world.Founding;

        public DispatchView Dispatch => index.Dispatch;

        public QueryPage<PersonRow> PeopleIn(BoundsCm bounds, ulong afterId, int limit) => index.PeopleIn(bounds, afterId, limit);

        public QueryPage<WalkRow> WalksThrough(BoundsCm bounds, ulong afterId, int limit) => index.WalksThrough(bounds, afterId, limit);

        public bool TryPerson(ulong id, [NotNullWhen(true)] out PersonView? person) => index.TryPerson(id, out person);

        public IReadOnlyList<CampRow> CampsIn(BoundsCm bounds) => index.CampsIn(bounds);

        public IReadOnlyList<WearRow> WearIn(BoundsCm bounds) => index.WearIn(bounds);

        public WeatherView Weather => _subsistence.Weather;

        public bool TryHousehold(ulong id, [NotNullWhen(true)] out HouseholdView? household) => _subsistence.TryHousehold(id, out household);

        public QueryPage<HouseholdView> HouseholdsOf(ulong settlementId, ulong afterId, int limit) =>
            _subsistence.HouseholdsOf(settlementId, afterId, limit);

        public bool TrySite(int column, int row, [NotNullWhen(true)] out SiteStockView? site) => _subsistence.TrySite(column, row, out site);

        public IReadOnlyList<FieldView> FieldsIn(BoundsCm bounds) => _subsistence.FieldsIn(bounds);

        // History only grows, so the count taken with the view keeps later events out.
        public IReadOnlyList<HistoryEvent> RecentEvents(int limit)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(limit);
            return [.. Enumerable.Range(Math.Max(0, _eventCount - limit), Math.Min(limit, _eventCount)).Select(i => _events[i])];
        }

        public bool TryCell(int column, int row, out CellView value) => _terrain.TryCell(column, row, out value);

        public bool TryCellAtCm(long xCm, long yCm, out int column, out int row) =>
            WorldScale.TryCellAtCm(WidthCells, HeightCells, xCm, yCm, out column, out row);
    }
}
