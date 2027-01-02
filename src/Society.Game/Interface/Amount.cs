using System.Globalization;
using Society.Simulation;

namespace Society.Game;

/// <summary>Quantities and dates in words. Exact unless a method says otherwise. Has no Godot types.</summary>
public static class Amount
{
    public static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    public static string Cell(int column, int row) => $"{Number(column)}, {Number(row)}";

    public static string Kilograms(long grams) => $"{Number(grams / 1_000m)} kg";

    public static string Rations(long milli) => milli == 1_000 ? "1 ration" : $"{Number(milli / 1_000m)} rations";

    /// <summary>From tenths of a day, which the view has already rounded down.</summary>
    public static string Days(long tenths) => tenths == 10 ? "1 day" : $"{Number(tenths / 10m)} days";

    public static string People(int count) => count == 1 ? "1 person" : $"{Number(count)} people";

    /// <summary>What an activity counts: kilograms, or square metres for work on an area.</summary>
    public static string Units(string activity, long units) =>
        activity is Activities.Sow or Activities.Tend or Activities.Cut ? $"{Number(units)} m²" : Kilograms(units);

    /// <summary>The date that an hour starts on, for use inside a sentence.</summary>
    public static string Date(ulong tick)
    {
        SimulationDate date = SimulationCalendar.DateAt(tick);
        return string.Create(CultureInfo.InvariantCulture, $"year {date.Year}, month {date.Month}, day {date.Day}");
    }

    /// <summary>A good as a player reads it, for the start of a line.</summary>
    public static string Good(string good) => good switch
    {
        Goods.Firewood => "Firewood",
        Goods.Fish => "Fish",
        Goods.ForagedFood => "Wild food",
        Goods.Grain => "Grain",
        Goods.Tools => "Tools",
        _ => throw new ArgumentOutOfRangeException(nameof(good), good, "Unknown good."),
    };

    public static string Quantity(string good, long quantity) => good == Goods.Tools ? Number(quantity) : Kilograms(quantity);

    public static string UpperFirst(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Joins with commas and a last "and".</summary>
    public static string List(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
}
