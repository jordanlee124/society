using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>A rectangle in world centimetres. Left and top are included, right and bottom excluded.</summary>
public readonly record struct BoundsCm(long Left, long Top, long Right, long Bottom)
{
    public bool IsEmpty => Left >= Right || Top >= Bottom;

    public static BoundsCm OfCells(int left, int top, int right, int bottom) => new(
        left * WorldScale.CmPerCell, top * WorldScale.CmPerCell, right * WorldScale.CmPerCell, bottom * WorldScale.CmPerCell);
}

public readonly record struct PointCm(long XCm, long YCm)
{
    public static PointCm CentreOf(int column, int row) => new(
        column * WorldScale.CmPerCell + WorldScale.CmPerCell / 2, row * WorldScale.CmPerCell + WorldScale.CmPerCell / 2);
}

/// <summary>One page of rows in rising ID order.</summary>
/// <param name="Next">Cursor for the next page of the same view, or null if there are no more rows.</param>
/// <param name="BucketsVisited">Index buckets looked up, for measuring that a read stays local.</param>
/// <param name="CandidatesExamined">Index entries tested against the bounds, including repeats in several buckets.</param>
public sealed record QueryPage<T>(IReadOnlyList<T> Rows, ulong? Next, int BucketsVisited, int CandidatesExamined);

/// <param name="Stage">One of <see cref="WalkStages"/>.</param>
public sealed record PersonRow(ulong Id, ulong HouseholdId, long XCm, long YCm, string Stage);

/// <summary>A position at a number of seconds into the elapsed hour.</summary>
public readonly record struct TimedWaypoint(int Second, long XCm, long YCm);

/// <summary>
/// How one person moved during the last completed hour. Offsets rise strictly from 0 to 3,600. Between two waypoints
/// the person walks straight at an even pace, or stands still if the positions are equal.
/// </summary>
public sealed record WalkRow(ulong Id, ImmutableArray<TimedWaypoint> Waypoints);

/// <param name="Residents">Living members of its households, including those away on a trip.</param>
public sealed record CampRow(ulong Id, int Column, int Row, long XCm, long YCm, int Residents);

/// <summary>Wear between two neighbouring cell centres.</summary>
/// <param name="IsPath">Whether the wear is an established path.</param>
public sealed record WearRow(int LowCell, int HighCell, PointCm From, PointCm To, int Passes, bool IsPath);

/// <summary>The day's dispatch. Walkers are in rising ID order and empty unless the outcome is assigned.</summary>
public sealed record DispatchView(ulong? Tick, string Outcome, ImmutableArray<ulong> WalkerIds);

/// <summary>One person at the committed tick.</summary>
/// <param name="Stage">One of <see cref="WalkStages"/>.</param>
/// <param name="Walk">Today's trip, or null. A finished trip stays until midnight.</param>
/// <param name="LastHour">Movement in the last completed hour, or empty if the person did not move.</param>
public sealed record PersonView(
    Person Person, Settlement Camp, string Stage, WalkView? Walk, ImmutableArray<TimedWaypoint> LastHour);

/// <summary>A trip with its work and time budget, in seconds.</summary>
/// <param name="Activity">One of <see cref="Activities"/>.</param>
/// <param name="Route">Cell centres from camp to destination.</param>
/// <param name="Remaining">
/// The way still to walk: the current position, then every centre up to the return to camp. Empty when done.
/// </param>
/// <param name="OutwardSeconds">Planned time one way. The way back takes the same.</param>
/// <param name="WorkSeconds">Planned time at the destination.</param>
/// <param name="UsedSeconds">Spent today, which is the sum of the travelled and worked seconds.</param>
/// <param name="DailySeconds">What one person may spend in a day.</param>
/// <param name="PlannedUnits">Grams or square metres, as <see cref="Activities"/> says.</param>
/// <param name="DoneUnits">How much of it is finished.</param>
public sealed record WalkView(
    string Activity, int DestinationColumn, int DestinationRow, ulong DepartTick,
    ImmutableArray<PointCm> Route, ImmutableArray<PointCm> Remaining,
    long OutwardSeconds, long WorkSeconds, long TravelledSeconds, long WorkedSeconds, long UsedSeconds, long DailySeconds,
    long PlannedUnits, long DoneUnits, bool Tool, Stock Cargo)
{
    public long TripSeconds => 2 * OutwardSeconds + WorkSeconds;

    public long LeftSeconds => TripSeconds - UsedSeconds;
}
