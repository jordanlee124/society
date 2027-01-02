namespace Society.Simulation;

/// <summary>Numbers kept with an event. Which record it is follows from the event's kind.</summary>
public abstract record EventFacts;

/// <summary>Kinds and reasons of the events that food, fuel and farming record. Each has a household as its subject.</summary>
public static class SubsistenceEvents
{
    public const string FirstHarvest = "first-harvest";
    public const string CropFailed = "crop-failed";
    public const string ShortageStarted = "shortage-started";
    public const string ShortageEnded = "shortage-ended";

    public const string Cut = "cut";
    public const string ZeroYield = "zero-yield";
    public const string MissedCut = "missed-cut";
    public const string Food = "food";
    public const string Fuel = "fuel";

    public static bool IsReserved(string kind) => kind is FirstHarvest or CropFailed or ShortageStarted or ShortageEnded;
}

/// <param name="Grams">The first grain credited, not the whole crop.</param>
public sealed record HarvestFacts(int SownM2, int CutM2, int SpringRainPercent, long Grams) : EventFacts;

/// <param name="Reliable">Whether the field lay on a floodplain that is wet in every year.</param>
/// <param name="NormalGrams">Yield of the sown area if all of it were tended in a normal spring.</param>
/// <param name="LostGrams">Ripe crop left uncut.</param>
public sealed record CropFailureFacts(
    int SownM2, int TendedM2, int CutM2, int FertilityPpm, int SpringRainPercent, bool Reliable,
    long NormalGrams, long RipeGrams, long LostGrams) : EventFacts;

/// <summary>Milli-rations for food and grams for fuel.</summary>
/// <param name="Due">Need of the day that triggered the event.</param>
/// <param name="Available">What the household could use that day, before it used any.</param>
/// <param name="Missing">Sum over the short days of the episode so far.</param>
public sealed record ShortageFacts(ulong FirstDay, long ShortDays, long Due, long Available, long Missing) : EventFacts;
