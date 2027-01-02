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

    /// <summary>The person waited for, zero while waiting for anyone, or null when no watch is armed.</summary>
    ulong? Watching { get; }

    /// <summary>The walk that last fired a watch, or null once the world has moved on or a new watch is armed.</summary>
    WatchStop? Stop { get; }

    /// <summary>
    /// Pauses once, right after the next hour in which the person moves. The watch ends by itself if a dispatch does
    /// not send them. It is never saved and never affects the world.
    /// </summary>
    /// <param name="personId">Zero for whoever moves first, with the lowest ID if several do.</param>
    void Watch(ulong personId);

    void CancelWatch();
}

/// <summary>The walk that paused the host, in the hour that ended at this tick.</summary>
public sealed record WatchStop(ulong Tick, WalkRow Walk);

/// <summary>A read-only view of one committed tick.</summary>
/// <remarks>
/// Reads by area take half-open bounds, clip them to the map and touch only the nearby part of the world. Pages hold
/// from 1 to <see cref="MaxPageSize"/> rows in rising ID order, strictly after a cursor that starts at zero. Finish
/// paging on the view that gave the first page.
/// </remarks>
public interface IWorldView
{
    const int MaxPageSize = 256;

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

    /// <summary>Today's dispatch of walkers and why nobody went, if so.</summary>
    DispatchView Dispatch { get; }

    /// <summary>Living people whose committed position is inside the bounds.</summary>
    QueryPage<PersonRow> PeopleIn(BoundsCm bounds, ulong afterId, int limit);

    /// <summary>
    /// People who moved in the last completed hour and whose way crosses the bounds, even if it starts and ends
    /// outside. Empty after loading.
    /// </summary>
    QueryPage<WalkRow> WalksThrough(BoundsCm bounds, ulong afterId, int limit);

    /// <summary>Returns false and null if there is no such person.</summary>
    bool TryPerson(ulong id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out PersonView? person);

    /// <summary>Camps whose centre is inside the bounds, in ID order.</summary>
    System.Collections.Generic.IReadOnlyList<CampRow> CampsIn(BoundsCm bounds);

    /// <summary>Worn ground crossing the bounds by lower, then higher cell. Includes wear that is not a path yet.</summary>
    System.Collections.Generic.IReadOnlyList<WearRow> WearIn(BoundsCm bounds);

    WeatherView Weather { get; }

    /// <summary>Returns false and null if there is no such household.</summary>
    bool TryHousehold(ulong id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out HouseholdView? household);

    /// <summary>Households of a camp.</summary>
    QueryPage<HouseholdView> HouseholdsOf(ulong settlementId, ulong afterId, int limit);

    /// <summary>Wild stock and field of a cell. Returns false and null outside the map.</summary>
    bool TrySite(int column, int row, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SiteStockView? site);

    /// <summary>Claimed cells whose centre is inside the bounds, by row, then column.</summary>
    System.Collections.Generic.IReadOnlyList<FieldView> FieldsIn(BoundsCm bounds);

    /// <summary>The latest events, newest last.</summary>
    System.Collections.Generic.IReadOnlyList<HistoryEvent> RecentEvents(int limit);
}
