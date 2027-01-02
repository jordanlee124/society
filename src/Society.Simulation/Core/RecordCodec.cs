using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>Writes and reads the records that several subsystems share. Checks only what one record can show by itself.</summary>
internal static class RecordCodec
{
    public static CanonicalWriter WriteStock(CanonicalWriter writer, Stock stock)
    {
        writer.BeginObject();
        foreach (var (good, quantity) in stock)
        {
            writer.Key(good).Number(quantity);
        }

        return writer.EndObject();
    }

    public static Stock ReadStock(ref CanonicalReader reader)
    {
        Stock stock = default;
        reader.BeginObject();
        foreach (string good in Goods.All)
        {
            stock = stock.With(good, ReadAmount(ref reader, good));
        }

        reader.EndObject();
        return stock;
    }

    /// <summary>A named quantity that cannot be below zero.</summary>
    public static long ReadAmount(ref CanonicalReader reader, string key)
    {
        reader.Key(key);
        long quantity = reader.Signed();
        Require(quantity >= 0, $"{quantity} cannot be negative");
        return quantity;
    }

    /// <summary>A named 32-bit quantity that cannot be below zero.</summary>
    public static int ReadCount(ref CanonicalReader reader, string key)
    {
        reader.Key(key);
        int quantity = reader.Int32();
        Require(quantity >= 0, $"{quantity} cannot be negative");
        return quantity;
    }

    public static void WriteTotals(CanonicalWriter writer, Totals totals)
    {
        writer.BeginObject().Key("cutGrams").Number(totals.CutGrams);
        WriteStock(writer.Key("eaten"), totals.Eaten);
        WriteStock(writer.Key("extracted"), totals.Extracted)
            .Key("foodDueMilli").Number(totals.FoodDueMilli)
            .Key("foodMissingMilli").Number(totals.FoodMissingMilli)
            .Key("fuelDueGrams").Number(totals.FuelDueGrams)
            .Key("fuelMissingGrams").Number(totals.FuelMissingGrams)
            .Key("labourSeconds").Number(totals.LabourSeconds)
            .Key("seedGrams").Number(totals.SeedGrams);
        WriteStock(writer.Key("spoiled"), totals.Spoiled)
            .Key("travelSeconds").Number(totals.TravelSeconds)
            .Key("uncutLossGrams").Number(totals.UncutLossGrams)
            .EndObject();
    }

    public static Totals ReadTotals(ref CanonicalReader reader)
    {
        reader.BeginObject();
        long cut = ReadAmount(ref reader, "cutGrams");
        reader.Key("eaten");
        Stock eaten = ReadStock(ref reader);
        reader.Key("extracted");
        Stock extracted = ReadStock(ref reader);
        long foodDue = ReadAmount(ref reader, "foodDueMilli");
        long foodMissing = ReadAmount(ref reader, "foodMissingMilli");
        long fuelDue = ReadAmount(ref reader, "fuelDueGrams");
        long fuelMissing = ReadAmount(ref reader, "fuelMissingGrams");
        long labour = ReadAmount(ref reader, "labourSeconds");
        long seed = ReadAmount(ref reader, "seedGrams");
        reader.Key("spoiled");
        Stock spoiled = ReadStock(ref reader);
        long travel = ReadAmount(ref reader, "travelSeconds");
        long uncut = ReadAmount(ref reader, "uncutLossGrams");
        reader.EndObject();
        Require(foodMissing <= foodDue && fuelMissing <= fuelDue, "more is missing than was due");
        Require(travel <= labour, "travel is part of labour");
        Require(eaten is { Firewood: 0, Tools: 0 } && extracted is { Grain: 0, Tools: 0 } && spoiled is { Firewood: 0, Tools: 0 },
            "a total holds a good that it cannot have");
        return new Totals(foodDue, foodMissing, fuelDue, fuelMissing, labour, travel, seed, cut, uncut, extracted, eaten, spoiled);
    }

    public static void WriteRenewal(CanonicalWriter writer, Renewal renewal) => writer.BeginObject()
        .Key("fishRenewalGrams").Number(renewal.FishRenewalGrams)
        .Key("forageRenewalGrams").Number(renewal.ForageRenewalGrams)
        .Key("forageRetiredGrams").Number(renewal.ForageRetiredGrams)
        .Key("timberGrowthGrams").Number(renewal.TimberGrowthGrams)
        .EndObject();

    public static Renewal ReadRenewal(ref CanonicalReader reader)
    {
        reader.BeginObject();
        long fish = ReadAmount(ref reader, "fishRenewalGrams");
        long forage = ReadAmount(ref reader, "forageRenewalGrams");
        long retired = ReadAmount(ref reader, "forageRetiredGrams");
        long timber = ReadAmount(ref reader, "timberGrowthGrams");
        reader.EndObject();
        return new Renewal(timber, fish, forage, retired);
    }

    public static void WriteDays<T>(CanonicalWriter writer, Ledger<T> ledger, Action<CanonicalWriter, T> write)
        where T : ICounters<T>
    {
        writer.Key("days").BeginArray();
        foreach (DayEntry<T> day in ledger.Days)
        {
            write(writer.BeginObject().Key("day").Number(day.Day).Key("totals"), day.Totals);
            writer.EndObject();
        }

        writer.EndArray();
    }

    public static void WriteMonthsAndOlder<T>(CanonicalWriter writer, Ledger<T> ledger, Action<CanonicalWriter, T> write)
        where T : ICounters<T>
    {
        writer.Key("months").BeginArray();
        foreach (MonthEntry<T> month in ledger.Months)
        {
            write(writer.BeginObject().Key("month").Number(month.Month).Key("totals"), month.Totals);
            writer.Key("year").Number(month.Year).EndObject();
        }

        write(writer.EndArray().Key("older"), ledger.Older);
    }

    public delegate T ReadValue<T>(ref CanonicalReader reader);

    public static ImmutableArray<DayEntry<T>> ReadDays<T>(ref CanonicalReader reader, ReadValue<T> read)
    {
        var days = ImmutableArray.CreateBuilder<DayEntry<T>>();
        reader.Key("days");
        reader.BeginArray();
        while (reader.NextInner(JsonTokenType.StartObject))
        {
            reader.Key("day");
            ulong day = reader.Unsigned();
            reader.Key("totals");
            days.Add(new DayEntry<T>(day, read(ref reader)));
            reader.EndObject();
        }

        return days.ToImmutable();
    }

    public static (ImmutableArray<MonthEntry<T>> Months, T Older) ReadMonthsAndOlder<T>(ref CanonicalReader reader, ReadValue<T> read)
    {
        var months = ImmutableArray.CreateBuilder<MonthEntry<T>>();
        reader.Key("months");
        reader.BeginArray();
        while (reader.NextInner(JsonTokenType.StartObject))
        {
            reader.Key("month");
            int month = reader.Int32();
            reader.Key("totals");
            T totals = read(ref reader);
            reader.Key("year");
            months.Add(new MonthEntry<T>(reader.Unsigned(), month, totals));
            reader.EndObject();
        }

        reader.Key("older");
        return (months.ToImmutable(), read(ref reader));
    }

    /// <summary>
    /// Requires the periods that a ledger has at this tick: the current day, the days closed before it up to the limit,
    /// then the months that the days before those fell in, and older sums only once the months are full.
    /// </summary>
    public static Ledger<T> Checked<T>(
        ImmutableArray<DayEntry<T>> days, ImmutableArray<MonthEntry<T>> months, T older, ulong clock, RecordRules rules)
        where T : ICounters<T>
    {
        ulong today = SimulationCalendar.DayAt(clock);
        ulong first = today > (ulong)rules.Days ? today - (ulong)rules.Days : 1;
        Require((ulong)days.Length == today - first + 1, $"expected days {first} to {today} but found {days.Length}");
        for (int i = 0; i < days.Length; i++)
        {
            Require(days[i].Day == first + (ulong)i, $"expected day {first + (ulong)i} but found {days[i].Day}");
        }

        var expected = new List<(ulong Year, int Month)>();
        if (first > 1)
        {
            SimulationDate last = SimulationCalendar.DateAt(SimulationCalendar.DayStart(first - 1));
            (ulong year, int month) = (last.Year, last.Month);
            while (year > 0 && expected.Count < rules.Months)
            {
                expected.Insert(0, (year, month));
                (year, month) = month == 1 ? (year - 1, 12) : (year, month - 1);
            }
        }

        Require(months.Select(m => (m.Year, m.Month)).SequenceEqual(expected), "the months do not follow from the closed days");
        bool hasOlder = expected.Count > 0 && expected[0] != (1UL, 1);
        Require(hasOlder || older.Equals(T.Zero), "there is nothing older yet");
        var ledger = new Ledger<T>(days, months, older);
        // Throws on overflow, so that no reader of a loaded world has to.
        _ = ledger.Lifetime;
        return ledger;
    }

    public static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }
}
