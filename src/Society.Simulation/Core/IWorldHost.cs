namespace Society.Simulation;

/// <summary>
/// Owns one simulation and its pacing. Use from one thread. A new host starts paused at tick 0.
/// </summary>
public interface IWorldHost
{
    /// <summary>The latest committed tick. Views obtained earlier stay valid and unchanged.</summary>
    IWorldView Current { get; }

    bool IsPaused { get; }

    /// <summary>Pausing discards outstanding host time. Setting the current state again does nothing.</summary>
    void SetPaused(bool paused);

    /// <summary>Advances exactly one hour if paused. Returns false while running.</summary>
    bool TryStep();

    /// <summary>
    /// Adds elapsed host time and returns the ticks committed, at most four per call.
    /// Call once per frame, from the main scene only.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The elapsed time is negative.</exception>
    int AdvanceFrame(System.TimeSpan elapsed);
}

/// <summary>A read-only view of one committed tick.</summary>
public interface IWorldView
{
    ulong Tick { get; }

    int WidthCells { get; }

    int HeightCells { get; }

    /// <summary>Starts at zero and increases when terrain or rivers change.</summary>
    ulong TerrainRevision { get; }

    /// <summary>Returns false and a default value outside the map.</summary>
    bool TryCell(int column, int row, out CellView value);

    /// <summary>Lower cell edges are included, upper edges excluded.</summary>
    bool TryCellAtCm(long xCm, long yCm, out int column, out int row);

    System.Collections.Generic.IReadOnlyList<RiverSegment> Rivers { get; }

    /// <summary>The founding attempt with the records at this tick, or null if the world never had one.</summary>
    FoundingView? Founding { get; }
}
