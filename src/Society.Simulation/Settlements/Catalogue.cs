using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Ages in completed years of one four-person founding household.</summary>
public readonly record struct FounderAges(int Mother, int Father, int OlderChild, int YoungerChild);

/// <summary>How access to wood counts towards a camp site.</summary>
public sealed record SiteRules(long WoodFullCreditCm, long WoodReachCm, int WoodWeightPercent);

/// <summary>The balance values in <c>data/phase2.json</c>, validated.</summary>
public sealed class Catalogue
{
    private Catalogue()
    {
    }

    /// <summary>The definitions embedded in this assembly, read and validated once.</summary>
    public static Catalogue Current => throw new NotImplementedException();

    public int Version => throw new NotImplementedException();

    /// <summary>SHA-256 of the canonical form, so that whitespace and key order do not matter.</summary>
    public string Digest => throw new NotImplementedException();

    public ImmutableArray<FounderAges> Founders => throw new NotImplementedException();

    /// <summary>Opening quantity of each of <see cref="Goods.All"/> for every household.</summary>
    public ImmutableSortedDictionary<string, long> StockPerHousehold => throw new NotImplementedException();

    public long AdultDailyMilliRations => throw new NotImplementedException();

    public long GrainGramsPerRation => throw new NotImplementedException();

    public SiteRules Site => throw new NotImplementedException();

    /// <exception cref="FormatException">A field is missing, extra, repeated, of the wrong type or out of range.</exception>
    public static Catalogue Parse(ReadOnlySpan<byte> utf8Json) => throw new NotImplementedException();
}
