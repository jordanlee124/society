namespace Society.Simulation;

/// <summary>What one household needs for one day.</summary>
public readonly record struct DailyNeed(long FoodMilli, long FuelGrams);

/// <summary>Daily needs and protected seed. See "Meals, fuel and stores" in docs/subsistence.md.</summary>
public static class HouseholdNeeds
{
    /// <summary>The need of the living members on a day, by their ages when it starts.</summary>
    public static DailyNeed On(ulong day, ulong householdId, WorldRecords records) =>
        Of(day, records.People.Where(p => p.HouseholdId == householdId && p.Life == LifeStatus.Alive), records.Catalogue);

    /// <summary>
    /// Grain at home that the household keeps back for sowing. Uses the morning's paths and today's outstanding sowing
    /// trips, so seed already carried out is not counted twice.
    /// </summary>
    /// <param name="day">The day whose date decides. At a midnight meal that is the day just ended.</param>
    public static long ProtectedSeedGrams(ulong day, Household household, WorldRecords records)
    {
        // Skips the walkers and the search for most of the year.
        Catalogue catalogue = records.Catalogue;
        if (!IsSeedSeason(day, catalogue.Crop))
        {
            return 0;
        }

        long onTheWay = 0;
        foreach (Walker walker in records.Transport.Walkers)
        {
            if (walker.Activity == Activities.Sow && HouseholdOf(walker.PersonId, records) == household.Id)
            {
                onTheWay += walker.PlannedUnits - Math.Min(walker.PlannedUnits, WorkRates.UnitsDone(
                    walker.Activity, walker.WorkedSeconds, walker.Tool, SimulationCalendar.SeasonAt(walker.DepartTick), catalogue));
            }
        }

        Settlement camp = records.Settlements.First(s => s.Id == household.SettlementId);
        CampSearch search = CampSearch.Of(
            records.Terrain, records.CellOf(camp), records.Transport.Wear, catalogue.Walking);
        return ProtectedSeedGrams(
            day, household.Stock, records.Environment.FieldOf(household.Id), onTheWay, search,
            cell => records.Environment.FieldAt(cell) is not null, catalogue);
    }

    /// <param name="home">Goods at home. Its tools are those the household normally has, whoever is using them today.</param>
    /// <param name="onTheWayM2">Area that today's trips have still to sow with seed they took along.</param>
    internal static long ProtectedSeedGrams(
        ulong day, Stock home, Field? field, long onTheWayM2, CampSearch search, Func<int, bool> isClaimed, Catalogue catalogue)
    {
        CropRules crop = catalogue.Crop;
        long leftM2 = crop.MaxAreaM2 - (field?.SownM2 ?? 0) - onTheWayM2;
        if (!IsSeedSeason(day, crop) || leftM2 <= 0 || home.Grain == 0)
        {
            return 0;
        }

        // Cells are nearest first, so if the first free one is too far then all of them are.
        int? land = field?.Cell;
        if (land is null)
        {
            foreach (int cell in search.SitesFor(catalogue).Fields)
            {
                if (!isClaimed(cell))
                {
                    land = cell;
                    break;
                }
            }
        }

        long sowing = WorkRates.SecondsFor(Activities.Sow, 1, home.Tools > 0, Season.Spring, catalogue);
        return land is { } reachable && search.SecondsTo(reachable) is { } seconds
            && 2L * seconds + sowing <= catalogue.Walking.TripSeconds
            ? Math.Min(home.Grain, leftM2 * crop.SeedGramsPerM2)
            : 0;
    }

    internal static DailyNeed Of(ulong day, IEnumerable<Person> living, Catalogue catalogue)
    {
        NutritionRules rules = catalogue.Nutrition;
        ulong start = SimulationCalendar.DayStart(day);
        long fuelEach = rules.FuelGramsPerPerson[(int)SimulationCalendar.SeasonAt(start)];
        long food = 0;
        long fuel = 0;
        foreach (Person person in living)
        {
            long years = person.AgeYearsAt(start);
            food += years < rules.SmallChildUnderYears ? rules.SmallChildMilliRations
                : years < rules.OlderChildUnderYears ? rules.OlderChildMilliRations
                : rules.AdultDailyMilliRations;
            fuel += fuelEach;
        }

        return new DailyNeed(food, fuel);
    }

    /// <summary>Parts of food in some goods, with every kind of food counted.</summary>
    internal static long PartsIn(Stock goods, NutritionRules rules) => Goods.All.Sum(good => goods[good] * PartsPerGram(good, rules));

    /// <summary>Parts of food in a gram. Zero for what cannot be eaten.</summary>
    internal static long PartsPerGram(string good, NutritionRules rules) => good switch
    {
        Goods.Grain => Catalogue.PartsPerRation / rules.GrainGramsPerRation,
        Goods.Fish => Catalogue.PartsPerRation / rules.FishGramsPerRation,
        Goods.ForagedFood => Catalogue.PartsPerRation / rules.ForageGramsPerRation,
        _ => 0,
    };

    private static bool IsSeedSeason(ulong day, CropRules crop) =>
        SimulationCalendar.DateAt(SimulationCalendar.DayStart(day)).Month is var month && (month >= crop.CloseMonth || month < crop.TendMonth);

    /// <summary>People are in ID order.</summary>
    private static ulong? HouseholdOf(ulong personId, WorldRecords records)
    {
        int at = records.People.AsSpan().BinarySearch(new ById(personId));
        return at < 0 ? null : records.People[at].HouseholdId;
    }

    private readonly struct ById(ulong id) : IComparable<Person>
    {
        public int CompareTo(Person? other) => id.CompareTo(other!.Id);
    }
}
