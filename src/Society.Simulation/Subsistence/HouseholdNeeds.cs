namespace Society.Simulation;

/// <summary>What one household needs for one day.</summary>
public readonly record struct DailyNeed(long FoodMilli, long FuelGrams);

/// <summary>Daily needs and protected seed. See "Meals, fuel and stores" in docs/subsistence.md.</summary>
public static class HouseholdNeeds
{
    /// <summary>The need of the living members on a day, by their ages when it starts.</summary>
    public static DailyNeed On(ulong day, ulong householdId, WorldRecords records) => throw new NotImplementedException("P2.2");

    /// <summary>
    /// Grain at home that the household keeps back for sowing. Uses the morning's paths and today's outstanding sowing
    /// trips, so seed already carried out is not counted twice.
    /// </summary>
    /// <param name="day">The day whose date decides. At a midnight meal that is the day just ended.</param>
    public static long ProtectedSeedGrams(ulong day, Household household, WorldRecords records) => throw new NotImplementedException("P2.2");
}
