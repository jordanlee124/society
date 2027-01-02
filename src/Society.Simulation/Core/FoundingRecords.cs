using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Types of entity with their own ID counter.</summary>
public static class EntityTypes
{
    public const string Settlement = "settlement";
    public const string Household = "household";
    public const string Person = "person";
    public const string Event = "event";
}

/// <summary>A settlement at the cell of its camp, which is also its residents' provisional home.</summary>
public sealed record Settlement(ulong Id, int Column, int Row, ulong FoundedTick);

/// <summary>Fish or foraged food delivered on one day.</summary>
/// <param name="Day">Day of delivery, which is also the first meal it can be eaten at.</param>
public sealed record Lot(ulong Day, string Good, long Grams);

/// <summary>A shortage that has not ended.</summary>
/// <param name="FirstDay">Earliest short day of the window that started it.</param>
/// <param name="Missing">Milli-rations or grams of fuel missed so far.</param>
public sealed record Gap(ulong FirstDay, ulong StartEventId, long ShortDays, long Missing);

/// <summary>One owner of one inventory. Members are the people who name this household.</summary>
/// <param name="Stock">What is at the camp. Goods being carried or lying at the field are not in it.</param>
public sealed record Household(ulong Id, ulong SettlementId, Stock Stock)
{
    /// <summary>Divides the stock of fresh food by day of delivery. By day, then good.</summary>
    public ImmutableArray<Lot> Lots { get; init; } = [];

    /// <summary>Part of a gram of grain still to spoil, in millionths.</summary>
    public long LossRemainder { get; init; }

    public Gap? FoodGap { get; init; }

    public Gap? FuelGap { get; init; }

    public Ledger<Totals> Accounts { get; init; } = Ledger<Totals>.Start;
}

public static class Sexes
{
    public const string Female = "female";
    public const string Male = "male";
}

public static class LifeStatus
{
    public const string Alive = "alive";
}

/// <summary>One person. Parents and partner are people, and the birthplace is a settlement.</summary>
/// <param name="AgeAtEntryHours">Age on entering the world, so that founders need no negative birth tick.</param>
/// <param name="BirthplaceId">Null for a founder, who was born outside this world.</param>
public sealed record Person(
    ulong Id, ulong HouseholdId, string Sex, string Life, long AgeAtEntryHours, ulong EnteredTick,
    ulong? BirthplaceId, ulong? MotherId, ulong? FatherId, ulong? PartnerId, int HealthPpm, long XCm, long YCm)
{
    public const int HoursPerYear = 8_760;
    public const int FullHealthPpm = 1_000_000;

    public long AgeHoursAt(ulong tick) => checked(AgeAtEntryHours + (long)(tick - EnteredTick));

    public long AgeYearsAt(ulong tick) => AgeHoursAt(tick) / HoursPerYear;
}

/// <summary>Kinds and reasons of the one event that a founding attempt records at tick 0.</summary>
public static class FoundingEvents
{
    public const string Founded = "settlement-founded";
    public const string Failed = "founding-failed";
    public const string BestViableSite = "best-viable-site";
    public const string NoViableSite = "no-viable-site";

    /// <summary>Whether the kind is reserved for world initialisation.</summary>
    public static bool IsReserved(string kind) => kind is Founded or Failed;
}

/// <summary>Why a cell cannot hold a camp. Each rejected cell counts once, at the first match in <see cref="InOrder"/>.</summary>
public static class SiteRejections
{
    public const string Water = "water";
    public const string Ground = "ground";
    public const string Occupied = "occupied";
    public const string NoWater = "no-water";
    public const string NoWood = "no-wood";

    /// <summary>Every reason in the order it is tested.</summary>
    public static IReadOnlyList<string> InOrder { get; } = [Water, Ground, Occupied, NoWater, NoWood];
}

/// <summary>A viable camp cell with the scores it was ranked by.</summary>
/// <param name="GeographyPpm"><see cref="SiteScore.TotalPpm"/>, before wood is considered.</param>
public sealed record FoundingCandidate(
    int Column, int Row, int FoundingPpm, int GeographyPpm, int WaterPpm, int FoodPpm, int GroundPpm,
    int TradePpm, int FloodRiskPpm, int WoodPpm, long WoodDistanceCm);

/// <summary>What the founders knew when they chose. Never changes, whatever happens to the land and goods later.</summary>
/// <param name="OpeningStock">Whole camp's stock by good. All zero on a failure.</param>
/// <param name="Rejected">Cells refused for each of <see cref="SiteRejections.InOrder"/>, including zero counts.</param>
public sealed record FoundingFacts(
    int EligibleCount, Stock OpeningStock, ImmutableSortedDictionary<string, int> Rejected,
    FoundingCandidate? RunnerUp, FoundingCandidate? Winner) : EventFacts;

/// <summary>The founding attempt and the records that follow from it at one tick. Lists are in ID order.</summary>
public sealed record FoundingView(
    HistoryEvent Event, IReadOnlyList<Settlement> Settlements,
    IReadOnlyList<Household> Households, IReadOnlyList<Person> People);
