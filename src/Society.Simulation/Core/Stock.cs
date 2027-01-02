using System.Collections;

namespace Society.Simulation;

/// <summary>Goods a household can hold. Bulk goods are in grams and tools in whole units.</summary>
public static class Goods
{
    public const string Firewood = "firewood";
    public const string Fish = "fish";
    public const string ForagedFood = "foraged-food";
    public const string Grain = "grain";
    public const string Tools = "tools";

    /// <summary>Every good in ordinal order. An inventory lists each one, including those it has none of.</summary>
    public static IReadOnlyList<string> All { get; } = [Firewood, Fish, ForagedFood, Grain, Tools];
}

/// <summary>A quantity of every good. Enumerates in the order of <see cref="Goods.All"/>, zeros included.</summary>
public readonly record struct Stock(long Firewood, long Fish, long ForagedFood, long Grain, long Tools)
    : IReadOnlyCollection<KeyValuePair<string, long>>
{
    public static Stock Empty => default;

    public long this[string good] => good switch
    {
        Goods.Firewood => Firewood,
        Goods.Fish => Fish,
        Goods.ForagedFood => ForagedFood,
        Goods.Grain => Grain,
        Goods.Tools => Tools,
        _ => throw new ArgumentOutOfRangeException(nameof(good), good, "Unknown good."),
    };

    public int Count => Goods.All.Count;

    public bool HasNegative => Firewood < 0 || Fish < 0 || ForagedFood < 0 || Grain < 0 || Tools < 0;

    public static Stock Of(string good, long quantity) => Empty.With(good, quantity);

    public Stock With(string good, long quantity) => good switch
    {
        Goods.Firewood => this with { Firewood = quantity },
        Goods.Fish => this with { Fish = quantity },
        Goods.ForagedFood => this with { ForagedFood = quantity },
        Goods.Grain => this with { Grain = quantity },
        Goods.Tools => this with { Tools = quantity },
        _ => throw new ArgumentOutOfRangeException(nameof(good), good, "Unknown good."),
    };

    public static Stock operator +(Stock a, Stock b) => new(
        a.Firewood + b.Firewood, a.Fish + b.Fish, a.ForagedFood + b.ForagedFood, a.Grain + b.Grain, a.Tools + b.Tools);

    public static Stock operator -(Stock a, Stock b) => new(
        a.Firewood - b.Firewood, a.Fish - b.Fish, a.ForagedFood - b.ForagedFood, a.Grain - b.Grain, a.Tools - b.Tools);

    public IEnumerator<KeyValuePair<string, long>> GetEnumerator()
    {
        foreach (string good in Goods.All)
        {
            yield return KeyValuePair.Create(good, this[good]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => string.Join(' ', this.Select(item => $"{item.Key}={item.Value}"));
}
