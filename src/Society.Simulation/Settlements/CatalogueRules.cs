using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Ages in completed years of one four-person founding household.</summary>
public readonly record struct FounderAges(int Mother, int Father, int OlderChild, int YoungerChild);

/// <summary>How access to wood counts towards a camp site.</summary>
public sealed record SiteRules(long WoodFullCreditCm, long WoodReachCm, int WoodWeightPercent);

/// <summary>Time budgets, fords and wear for people on foot. Terrain speeds are in <see cref="SiteMap"/>.</summary>
/// <param name="StartHour">When the day's orders are given and everyone with a trip leaves.</param>
/// <param name="EndHour">Nobody walks or works from this hour on.</param>
/// <param name="DailySeconds">What one person may spend on travel and work in a day.</param>
/// <param name="PathDiscountPercent">Saved from the walking time of an edge with a path, but not from its fords.</param>
/// <param name="WearCap">Most passes an edge can hold.</param>
/// <param name="PathStartsAt">Passes at which wear becomes a path.</param>
/// <param name="PathEndsBelow">Passes below which a path is lost.</param>
/// <param name="NightlyDecay">Passes every edge loses at midnight.</param>
public sealed record WalkingRules(
    int AdultYears, int StartHour, int EndHour, int DailySeconds, int FordSeconds, int PathDiscountPercent,
    int WearCap, int PathStartsAt, int PathEndsBelow, int NightlyDecay)
{
    /// <summary>Most seconds that one trip can take, there and back with the work.</summary>
    public int TripSeconds => Math.Min(DailySeconds, (EndHour - StartHour) * 3_600);
}

/// <summary>One crop a year. Months are from 1 to 12, and each operation runs from its month to the next one named.</summary>
/// <param name="MaxRainCreditPercent">Most that a wet spring can raise a rain-fed yield to.</param>
/// <param name="PreferredWalkSeconds">One-way walk within which fertility decides the field.</param>
/// <param name="UntendedPpm">Share of the normal yield on sown ground that nobody tended.</param>
public sealed record CropRules(
    int SowMonth, int TendMonth, int CutMonth, int CloseMonth, int MaxAreaM2, int MinFertilityPpm, int MaxSlopeExclusivePpm,
    int PreferredWalkSeconds, long SeedGramsPerM2, long NormalGramsPerM2, int SowSecondsPerM2, int TendSecondsPerM2,
    int CutSecondsPerM2, int MaxRainCreditPercent, int UntendedPpm);

/// <summary>Daily needs and how food keeps.</summary>
/// <param name="FuelGramsPerPerson">A day's fuel for each living person, by <see cref="Season"/>.</param>
/// <param name="FreshMeals">Midnight meals that fish and foraged food last for, from the day of delivery.</param>
/// <param name="SeedReleaseAfterMisses">Short meals in a row after which the next one may use protected seed.</param>
public sealed record NutritionRules(
    long AdultDailyMilliRations, long GrainGramsPerRation, long FishGramsPerRation, long ForageGramsPerRation,
    int SmallChildUnderYears, int SmallChildMilliRations, int OlderChildUnderYears, int OlderChildMilliRations,
    int FreshMeals, ImmutableArray<long> FuelGramsPerPerson, int GrainLossPpmPerMonth, int SeedReleaseAfterMisses);

/// <summary>How long totals are kept, and when a run of short days becomes history.</summary>
/// <param name="Days">Closed days kept, beside the current one.</param>
public sealed record RecordRules(
    int Days, int Months, int ShortageStartDays, int ShortageWindowDays, int ShortageRecoveryDays);

/// <summary>Seasonal weather. Lists are by <see cref="Season"/>.</summary>
public sealed record WeatherRules(
    int MinRainPercent, int MaxRainPercent, ImmutableArray<int> NormalRainPercent, ImmutableArray<int> TemperatureOffsetsDeciC);

/// <summary>What unfarmed land yields. Lists are by <see cref="Season"/>.</summary>
/// <param name="RiverMeanLps">Least mean flow of a permanent channel with fish.</param>
public sealed record WildRules(
    long FishGramsPerSeason, long FishGramsPerHour, long ForageGramsPerSeason, ImmutableArray<long> ForageGramsPerHour,
    int RiverMeanLps, long WoodCapacityGrams, long WoodGramsPerHour, long WoodRegrowthGramsPerSeason);

/// <summary>Loads, pace and the stocks below which a household sends someone out.</summary>
/// <param name="WithoutToolPpm">Pace of wood, sowing, tending and cutting without a tool.</param>
public sealed record WorkRules(
    int FoodBufferDays, int FreshBufferDays, int FuelBufferDays, long HaulGramsPerHour, long LoadGrams, int WithoutToolPpm);
