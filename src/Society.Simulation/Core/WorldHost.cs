namespace Society.Simulation;

/// <summary>Paces a simulation at one hour per real second.</summary>
public sealed class WorldHost : IWorldHost
{
    public const int MaxTicksPerFrame = 4;

    private static readonly TimeSpan TimePerTick = TimeSpan.FromSeconds(1);

    private readonly WorldSimulation _simulation;
    private TimeSpan _outstanding;

    public WorldHost(WorldSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        simulation.World.ThrowIfFaulted();
        _simulation = simulation;
        Current = new WorldView(simulation.World);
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
        }

        return ticks;
    }

    /// <summary>Digests of the latest committed tick, for comparing hosts.</summary>
    public StateDigests Digest() => CanonicalState.Digest(_simulation.World);

    /// <summary>Saves the latest committed tick. Pacing and the published view stay as they are.</summary>
    public void Save(SaveSlot slot) => slot.Write(_simulation.World);

    private void StepAndPublish()
    {
        _simulation.Step();
        Current = new WorldView(_simulation.World);
    }

    private sealed class WorldView(WorldState world) : IWorldView
    {
        // Terrain maps are immutable, so holding one keeps this view fixed at its tick.
        private readonly TerrainMap _terrain = world.Terrain;

        public ulong Tick { get; } = world.Tick;

        public int WidthCells => _terrain.WidthCells;

        public int HeightCells => _terrain.HeightCells;

        public ulong TerrainRevision => _terrain.Revision;

        public IReadOnlyList<RiverSegment> Rivers { get; } = world.Terrain.Rivers;

        // Its lists are immutable too.
        public FoundingView? Founding { get; } = world.Founding;

        public bool TryCell(int column, int row, out CellView value) => _terrain.TryCell(column, row, out value);

        public bool TryCellAtCm(long xCm, long yCm, out int column, out int row) =>
            WorldScale.TryCellAtCm(WidthCells, HeightCells, xCm, yCm, out column, out row);
    }
}
