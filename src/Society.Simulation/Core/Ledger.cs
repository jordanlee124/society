using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Counters that can be added up over time.</summary>
public interface ICounters<T>
    where T : ICounters<T>
{
    static abstract T Zero { get; }

    static abstract T operator +(T a, T b);
}

/// <summary>What one household used, missed, moved and lost. Nutrition is in milli-rations, goods in grams.</summary>
/// <param name="LabourSeconds">Time spent on trips, travel included.</param>
/// <param name="SeedGrams">Grain sown at the field.</param>
/// <param name="CutGrams">Grain cut into the field store.</param>
/// <param name="UncutLossGrams">Ripe crop that nobody cut by October. It was never grain in a store.</param>
/// <param name="Extracted">Fish, foraged food and firewood taken from the land.</param>
/// <param name="Eaten">Food only. Fuel burned is due minus missing.</param>
/// <param name="Spoiled">At home and in the field store.</param>
public sealed record Totals(
    long FoodDueMilli, long FoodMissingMilli, long FuelDueGrams, long FuelMissingGrams, long LabourSeconds, long TravelSeconds,
    long SeedGrams, long CutGrams, long UncutLossGrams, Stock Extracted, Stock Eaten, Stock Spoiled) : ICounters<Totals>
{
    public static Totals Zero { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, default, default, default);

    public static Totals operator +(Totals a, Totals b) => new(
        a.FoodDueMilli + b.FoodDueMilli, a.FoodMissingMilli + b.FoodMissingMilli, a.FuelDueGrams + b.FuelDueGrams,
        a.FuelMissingGrams + b.FuelMissingGrams, a.LabourSeconds + b.LabourSeconds, a.TravelSeconds + b.TravelSeconds,
        a.SeedGrams + b.SeedGrams, a.CutGrams + b.CutGrams, a.UncutLossGrams + b.UncutLossGrams,
        a.Extracted + b.Extracted, a.Eaten + b.Eaten, a.Spoiled + b.Spoiled);
}

/// <summary>What the land of a region grew back, and the wild food lost to fields.</summary>
public sealed record Renewal(
    long TimberGrowthGrams, long FishRenewalGrams, long ForageRenewalGrams, long ForageRetiredGrams) : ICounters<Renewal>
{
    public static Renewal Zero { get; } = new(0, 0, 0, 0);

    public static Renewal operator +(Renewal a, Renewal b) => new(
        a.TimberGrowthGrams + b.TimberGrowthGrams, a.FishRenewalGrams + b.FishRenewalGrams,
        a.ForageRenewalGrams + b.ForageRenewalGrams, a.ForageRetiredGrams + b.ForageRetiredGrams);
}

/// <param name="Day">Counted from 1. Day 1 covers ticks 0 to 24.</param>
public sealed record DayEntry<T>(ulong Day, T Totals);

/// <param name="Year">From 1, as in <see cref="SimulationDate"/>.</param>
/// <param name="Month">From 1 to 12.</param>
public sealed record MonthEntry<T>(ulong Year, int Month, T Totals);

/// <summary>Counters by day, then by month, then in one sum. Every day is in exactly one of the three.</summary>
/// <param name="Days">Without gaps. The last one is the current day and the others are closed.</param>
public sealed record Ledger<T>(ImmutableArray<DayEntry<T>> Days, ImmutableArray<MonthEntry<T>> Months, T Older)
    where T : ICounters<T>
{
    public static Ledger<T> Start { get; } = new([new DayEntry<T>(1, T.Zero)], [], T.Zero);

    public T Today => Days[^1].Totals;

    /// <summary>Days that have ended, oldest first.</summary>
    public ReadOnlySpan<DayEntry<T>> Closed => Days.AsSpan()[..^1];

    public T Lifetime
    {
        get
        {
            T sum = Older;
            foreach (MonthEntry<T> month in Months)
            {
                sum += month.Totals;
            }

            foreach (DayEntry<T> day in Days)
            {
                sum += day.Totals;
            }

            return sum;
        }
    }

    public Ledger<T> Add(T amount) => this with { Days = Days.SetItem(Days.Length - 1, Days[^1] with { Totals = Today + amount }) };

    /// <summary>Ends the current day and opens the next, moving what is too old to keep into coarser sums.</summary>
    public Ledger<T> CloseDay(RecordRules rules)
    {
        ImmutableArray<DayEntry<T>> days = Days.Add(new DayEntry<T>(Days[^1].Day + 1, T.Zero));
        if (days.Length <= rules.Days + 1)
        {
            return this with { Days = days };
        }

        SimulationDate date = SimulationCalendar.DateAt(SimulationCalendar.DayStart(days[0].Day));
        ImmutableArray<MonthEntry<T>> months = Months is [.., var last] && (last.Year, last.Month) == (date.Year, date.Month)
            ? Months.SetItem(Months.Length - 1, last with { Totals = last.Totals + days[0].Totals })
            : Months.Add(new MonthEntry<T>(date.Year, date.Month, days[0].Totals));
        return months.Length <= rules.Months
            ? new Ledger<T>(days.RemoveAt(0), months, Older)
            : new Ledger<T>(days.RemoveAt(0), months.RemoveAt(0), Older + months[0].Totals);
    }
}
