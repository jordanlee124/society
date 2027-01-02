using System.Collections.Immutable;

namespace Society.Simulation;

public enum Season
{
    Winter,
    Spring,
    Summer,
    Autumn,
}

/// <summary>The season in progress. Its name, temperature and local rain follow from these.</summary>
/// <param name="StartTick">Start of the season, with the year included.</param>
/// <param name="RainPercent">Rain this season as a share of normal, for the whole region.</param>
public sealed record Weather(ulong StartTick, int RainPercent)
{
    public Season Season => SimulationCalendar.SeasonAt(StartTick);
}

/// <summary>Land that one household has claimed for good, with this year's crop.</summary>
/// <param name="Cell">Row-major cell index.</param>
/// <param name="SpringRainPercent">Rain that fixed the yield, from July until the close in October. Null otherwise.</param>
/// <param name="RipeGrams">Yield fixed in July, cut or not. Zero outside July to September.</param>
/// <param name="StoredGrams">Cut grain lying at the field.</param>
/// <param name="LossRemainder">Part of a gram still to spoil, in millionths.</param>
public sealed record Field(
    int Cell, ulong HouseholdId, int SownM2, int TendedM2, int CutM2, int? SpringRainPercent,
    long RipeGrams, long StoredGrams, long LossRemainder)
{
    public static Field Claimed(int cell, ulong householdId) => new(cell, householdId, 0, 0, 0, null, 0, 0, 0);
}

/// <summary>Wild stock of one cell. Saved only where it differs from what the land starts with.</summary>
public sealed record Site(int Cell, long FishGrams, long ForageGrams, long TimberGrams);

/// <summary>Weather, claimed fields and wild stocks of the region.</summary>
/// <param name="Fields">By cell. A household has at most one.</param>
/// <param name="Sites">By cell, without those at their full stock.</param>
public sealed record WorldEnvironment(
    Weather Weather, ImmutableArray<Field> Fields, ImmutableArray<Site> Sites, Ledger<Renewal> Renewals)
{
    public static WorldEnvironment Start(Weather weather) => new(weather, [], [], Ledger<Renewal>.Start);

    public Field? FieldOf(ulong householdId)
    {
        foreach (Field field in Fields)
        {
            if (field.HouseholdId == householdId)
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>The field in a cell, or null.</summary>
    public Field? FieldAt(int cell)
    {
        int at = Find(Fields, cell, f => f.Cell);
        return at < 0 ? null : Fields[at];
    }

    /// <summary>The stock of a cell that is not full, or null for one that is.</summary>
    public Site? SiteAt(int cell)
    {
        int at = Find(Sites, cell, s => s.Cell);
        return at < 0 ? null : Sites[at];
    }

    private static int Find<T>(ImmutableArray<T> sorted, int cell, Func<T, int> key)
    {
        int low = 0;
        int high = sorted.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            int at = key(sorted[middle]);
            if (at == cell)
            {
                return middle;
            }

            (low, high) = at < cell ? (middle + 1, high) : (low, middle - 1);
        }

        return -1;
    }
}
