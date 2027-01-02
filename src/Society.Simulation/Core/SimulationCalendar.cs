namespace Society.Simulation;

/// <summary>A date in the fixed 365-day calendar. Year, month and day start at 1.</summary>
public readonly record struct SimulationDate(ulong Year, int Month, int Day, int Hour);

/// <summary>Which periods start at a tick. Tick 0 starts none, because nothing has elapsed.</summary>
public readonly record struct TickBoundary(
    ulong Tick, bool IsMidnight, bool IsWeek, bool IsMonth, bool IsSeason, bool IsYear);

public static class SimulationCalendar
{
    public const ulong HoursPerDay = 24;
    public const ulong HoursPerWeek = 168;
    public const ulong HoursPerYear = 8_760;

    private static readonly int[] MonthLengths = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

    public static SimulationDate DateAt(ulong tick)
    {
        int day = (int)(tick % HoursPerYear / HoursPerDay);
        int month = 0;
        while (day >= MonthLengths[month])
        {
            day -= MonthLengths[month++];
        }

        return new SimulationDate(tick / HoursPerYear + 1, month + 1, day + 1, (int)(tick % HoursPerDay));
    }

    /// <summary>The day that covers the hour from a tick, counted from 1.</summary>
    public static ulong DayAt(ulong tick) => tick / HoursPerDay + 1;

    /// <summary>The midnight at which a day starts.</summary>
    public static ulong DayStart(ulong day) => checked((day - 1) * HoursPerDay);

    public static Season SeasonAt(ulong tick) => (Season)((DateAt(tick).Month - 1) / 3);

    /// <summary>The first tick of the season in progress.</summary>
    public static ulong SeasonStart(ulong tick)
    {
        SimulationDate date = DateAt(tick);
        int days = date.Day - 1;
        for (int month = (date.Month - 1) / 3 * 3; month < date.Month - 1; month++)
        {
            days += MonthLengths[month];
        }

        return tick - (ulong)days * HoursPerDay - (ulong)date.Hour;
    }

    public static TickBoundary BoundaryAt(ulong tick)
    {
        if (tick == 0 || tick % HoursPerDay != 0)
        {
            return new TickBoundary(tick, false, false, false, false, false);
        }

        SimulationDate date = DateAt(tick);
        bool month = date.Day == 1;
        return new TickBoundary(
            tick,
            IsMidnight: true,
            IsWeek: tick % HoursPerWeek == 0,
            IsMonth: month,
            IsSeason: month && date.Month % 3 == 1,
            IsYear: month && date.Month == 1);
    }
}
