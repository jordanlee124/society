using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>
/// What households choose for themselves, from "Daily orders" in docs/subsistence.md. Each test builds the records of one
/// morning by hand, so that a single gram decides.
/// </summary>
public class MorningPlannerTests
{
    // The worked camp with a second forest to the east. Lake, shore, camp, good soil, forest, forest.
    private const int Shore = WorkedCamp.Shore;
    private const int Soil = WorkedCamp.Field;
    private const int Wood = WorkedCamp.Wood;
    private const int FarWood = WorkedCamp.Wood + 1;

    // 07:00 on 10 January, 1 April, 1 June, 1 July and 8 August. August is after the harvest began and before seed is kept.
    private const ulong January = 9 * 24 + 7;
    private const ulong April = 90 * 24 + 7;
    private const ulong June = 151 * 24 + 7;
    private const ulong July = 181 * 24 + 7;
    private const ulong August = 219 * 24 + 7;

    // Household 1 eats 3,200 milli-rations a day, which is 38,400 parts or 1,920 g of grain, 4,800 g of fish or 7,680 g of
    // foraged food. Seven days take 13,440 g of grain. In summer it burns 4,000 g of wood a day and in spring 6,000.
    private const long WeekOfGrain = 13_440;
    private const long DayOfFish = 4_800;
    private const long SummerFuel = 4_000;
    private const long SpringFuel = 6_000;
    private const long FullSeed = 45_000;
    private const long Plenty = 1_000_000;

    private static readonly TerrainMap Map = TerrainMap.Create(6, 1, [.. WorkedCamp.Map.Cells, WorkedCamp.Map.Cells[Wood]]);

    /// <summary>
    /// Each row stands just below or exactly at one threshold. The field has 100 g of cut grain waiting, which is worth far
    /// less than a day's gathering, so that looking for food and hauling lead to different cells.
    /// </summary>
    [Theory]
    // Fuel for one day comes before hunger.
    [InlineData(SummerFuel - 1, 0, 0, Activities.Wood, Wood)]
    [InlineData(SummerFuel, 0, 0, Activities.Forage, Shore)]
    // Food for seven days, of any kind, if fresh food lasts less than one.
    [InlineData(SummerFuel, WeekOfGrain - 1, 0, Activities.Forage, Shore)]
    [InlineData(SummerFuel, WeekOfGrain, 0, Activities.Haul, Soil)]
    [InlineData(SummerFuel, 0, DayOfFish - 1, Activities.Forage, Shore)]
    [InlineData(SummerFuel, 0, DayOfFish, Activities.Haul, Soil)]
    // Six days of grain and just under one of fish are not quite seven days together.
    [InlineData(SummerFuel, 11_520, DayOfFish - 1, Activities.Forage, Shore)]
    [InlineData(SummerFuel, 11_521, DayOfFish - 1, Activities.Haul, Soil)]
    // Grain that lies cut comes before fresh food for two days and wood for three.
    [InlineData(SummerFuel, Plenty, 0, Activities.Haul, Soil)]
    public void UrgentNeedsComeBeforeHauling(long fuel, long grain, long fish, string activity, int cell) =>
        Assert.Equal((activity, cell), First(August, Records(new Stock(fuel, fish, 0, grain, 1), Cut(stored: 100))));

    [Theory]
    [InlineData(1, Activities.Haul, 1)] // Grain on the ground goes first, however little.
    [InlineData(0, Activities.Cut, 60)]
    public void HaulingComesBeforeFieldWork(long stored, string activity, long units)
    {
        // 60 of 100 m² still stand.
        MorningPlan plan = Plan(August, Records(new Stock(Plenty, 0, 0, Plenty, 1), Cut(stored) with { SownM2 = 100, TendedM2 = 100, CutM2 = 40, SpringRainPercent = 100, RipeGrams = 9_600 }));
        Assert.Equal((activity, Soil, units), (plan.Trips[0].Activity, plan.Trips[0].Site, plan.Trips[0].PlannedUnits));
    }

    [Theory]
    [InlineData(April, 0, 0, Activities.Sow)]
    [InlineData(June, 100, 0, Activities.Tend)]
    [InlineData(July, 100, 100, Activities.Cut)]
    public void FieldWorkInSeasonComesBeforeFreshFoodAndSpareWood(ulong tick, int sown, int tended, string activity)
    {
        // A day of fuel, no fresh food, and grain far beyond a week and the seed.
        Field field = Field.Claimed(Soil, 1) with { SownM2 = sown, TendedM2 = tended };
        field = tick == July ? field with { SpringRainPercent = 100, RipeGrams = 9_600 } : field;
        Assert.Equal((activity, Soil), First(tick, Records(new Stock(SpringFuel, 0, 0, Plenty, 1), field)));
        // Without anything to do in the field the next need is fresh food.
        Field idle = tick == April ? field with { SownM2 = 3_000 } : Field.Claimed(Soil, 1);
        Assert.NotEqual(Soil, First(tick, Records(new Stock(SpringFuel, 0, 0, Plenty, 1), idle))!.Value.Cell);
    }

    [Theory]
    // Two days of fresh food and three of wood, with nothing to do in the field.
    [InlineData(SummerFuel, 2 * DayOfFish - 1, Activities.Forage, Shore)]
    [InlineData(SummerFuel, 2 * DayOfFish, Activities.Wood, Wood)]
    [InlineData(3 * SummerFuel - 1, 2 * DayOfFish, Activities.Wood, Wood)]
    [InlineData(3 * SummerFuel, 2 * DayOfFish - 1, Activities.Forage, Shore)]
    [InlineData(3 * SummerFuel, 2 * DayOfFish, null, -1)]
    public void SparingGrainComesBeforeSpareWoodAndThenRest(long fuel, long fish, string? activity, int cell)
    {
        WorldRecords records = Records(new Stock(fuel, fish, 0, Plenty, 1), Cut(stored: 0));
        if (activity is null)
        {
            MorningPlan plan = Plan(August, records);
            Assert.Equal((WalkOutcomes.NoTask, 0, 0), (plan.Outcome, plan.Trips.Length, plan.Claims.Length));
            return;
        }

        Assert.Equal((activity, cell), First(August, records));
    }

    [Fact]
    public void ANeedThatCannotBeMetGivesWayToTheNext()
    {
        // Nothing to burn and no timber left. The household looks for food instead of waiting at home.
        WorldRecords records = Records(Stock.Empty with { Tools = 1 }, Cut(stored: 0),
            new Site(Wood, 0, 48_000, 0), new Site(FarWood, 0, 48_000, 0));
        Assert.Equal((Activities.Forage, Shore), First(August, records));
    }

    // In January a day gives 3,438 g of foraged food at 72 s or 17,190 parts. Fish has 8 parts in a gram.
    [Theory]
    [InlineData(2_149, Activities.Fish, Shore)] // 17,192 parts, in far fewer grams.
    [InlineData(2_148, Activities.Forage, Soil)] // 17,184.
    public void FoodIsComparedByWhatItFeeds(long fishLeft, string activity, int cell) =>
        Assert.Equal((activity, cell), First(January, Records(new Stock(Plenty, 0, 0, 0, 1), null, new Site(Shore, fishLeft, 48_000, 0))));

    [Fact]
    public void AHungryHouseholdTakesGrainIfItFeedsMore()
    {
        // 20 kg waiting at the field are worth 400,000 parts, and a full day of gathering 28,625.
        MorningPlan plan = Plan(August, Records(new Stock(SummerFuel, 0, 0, 0, 1), Cut(stored: 50_000)));
        Assert.Equal((Activities.Haul, 20_000L), (plan.Trips[0].Activity, plan.Trips[0].PlannedUnits));
        // 1,500 g are 30,000 parts and 1,431 g are 28,620.
        Assert.Equal((Activities.Haul, Soil), First(August, Records(new Stock(SummerFuel, 0, 0, 0, 1), Cut(stored: 1_500))));
        Assert.Equal((Activities.Forage, Shore), First(August, Records(new Stock(SummerFuel, 0, 0, 0, 1), Cut(stored: 1_431))));
        // Ripe grain counts like grain on the ground. 15 m² give 1,440 g, and 14 m² 1,344.
        Field ripe = Cut(stored: 0) with { SownM2 = 100, TendedM2 = 100, SpringRainPercent = 100, RipeGrams = 9_600 };
        Assert.Equal((Activities.Cut, Soil), First(August, Records(new Stock(SummerFuel, 0, 0, 0, 1), ripe with { CutM2 = 85 })));
        Assert.Equal((Activities.Forage, Shore), First(August, Records(new Stock(SummerFuel, 0, 0, 0, 1), ripe with { CutM2 = 86 })));
    }

    [Fact]
    public void SparingGrainNeverFetchesGrain()
    {
        // With stores for months, the first adult hauls and the second only looks for fresh food. Nobody goes to the field twice.
        MorningPlan plan = Plan(August, Records(new Stock(Plenty, 0, 0, Plenty, 1), Cut(stored: 50_000)));
        Assert.Equal([(1UL, Activities.Haul), (2UL, Activities.Forage)], plan.Trips.Select(t => (t.PersonId, t.Activity)));
    }

    [Theory]
    [InlineData(SummerFuel - 1, 100_000_000, false)] // The first brings 20 kg, which lasts five days.
    [InlineData(SummerFuel, 8_000, false)] // All that is left of the nearer forest makes it exactly three days.
    [InlineData(SummerFuel, 7_999, true)]
    public void TheSecondAdultCountsTheWoodOfTheFirst(long fuel, long timber, bool goes)
    {
        MorningPlan plan = Plan(August, Records(
            new Stock(fuel, 2 * DayOfFish, 0, Plenty, 1), Cut(stored: 0), new Site(Wood, 0, 48_000, timber)));
        (ulong, string, int)[] expected = [(1, Activities.Wood, Wood), (2, Activities.Wood, FarWood)];
        Assert.Equal(expected[..(goes ? 2 : 1)], plan.Trips.Select(t => (t.PersonId, t.Activity, t.Site)));
    }

    [Theory]
    [InlineData(DayOfFish - 1, Activities.Haul)] // The basket of the first brings more than a day of fresh food.
    [InlineData(0, Activities.Forage)] // Its 28,625 parts alone are less than a day, so the second looks for food as well.
    public void TheSecondAdultCountsTheFoodOfTheFirst(long fish, string second)
    {
        MorningPlan plan = Plan(August, Records(new Stock(SummerFuel, fish, 0, 0, 1), Cut(stored: 100)));
        Assert.Equal([Activities.Forage, second], plan.Trips.Select(t => t.Activity));
    }

    [Theory]
    [InlineData(FullSeed + WeekOfGrain - 1, 0, Activities.Fish)]
    [InlineData(FullSeed + WeekOfGrain, 0, Activities.Sow)]
    // 1,000 m² are sown already, which leaves 30 kg to keep.
    [InlineData(30_000 + WeekOfGrain - 1, 1_000, Activities.Fish)]
    [InlineData(30_000 + WeekOfGrain, 1_000, Activities.Sow)]
    public void SeedIsNotFood(long grain, int sown, string activity)
    {
        // Nothing but fish is left to gather, so that looking for food cannot lead to the field.
        WorldRecords records = Records(new Stock(SpringFuel, 0, 0, grain, 1), sown == 0 ? null : Field.Claimed(Soil, 1) with { SownM2 = sown },
            new Site(Shore, 90_000, 0, 0), new Site(Soil, 0, 0, 0), new Site(Wood, 0, 0, 100_000_000), new Site(FarWood, 0, 0, 100_000_000));
        Assert.Equal(activity, First(April, records)!.Value.Activity);
    }

    [Fact]
    public void SeedOnItsWayIsTakenOffOnce()
    {
        // 28,656 s at 90 s each are 318 m², which take 4,770 g of seed along.
        WorldRecords records = Records(new Stock(SpringFuel, 0, 0, 100_000, 1), null);
        Assert.Equal(FullSeed, Protected(April, records, 0));
        MorningPlan plan = Plan(April, records);
        Walker sower = plan.Trips[0];
        Assert.Equal((Activities.Sow, 318L, new Stock(0, 0, 0, 4_770, 0)), (sower.Activity, sower.PlannedUnits, sower.Cargo));
        Assert.Equal([(Soil, 1UL)], plan.Claims);
        Assert.Equal(FullSeed - 4_770, Protected(April, Accepted(records, plan), 0));

        // With less than the target at home, what is left there is all kept. Fish for two days lets the sowing go first.
        records = Records(new Stock(SpringFuel, 2 * DayOfFish, 0, 6_000, 1), null);
        plan = Plan(April, records);
        Assert.Equal(4_770, plan.Trips[0].Cargo.Grain);
        Assert.Equal(6_000 - 4_770, Protected(April, Accepted(records, plan), 0));
    }

    [Fact]
    public void TheLastFieldLeavesNothingToKeepSeedFor()
    {
        // One cell of good soil and two households. Who chooses first follows from the draw.
        WorldRecords records = Two(April, new Stock(SpringFuel, 0, 0, 100_000, 1), Map);
        Assert.Equal((FullSeed, FullSeed), (Protected(April, records, 0), Protected(April, records, 1)));
        MorningPlan plan = Plan(April, records);
        ulong owner = DrawOrder(records, April)[0];
        Assert.Equal([(Soil, owner)], plan.Claims);
        Assert.Single(plan.Trips, t => t.Activity == Activities.Sow);
        WorldRecords later = Accepted(records, plan);
        Assert.Equal(FullSeed - 4_770, Protected(April, later, (int)owner - 1));
        Assert.Equal(0, Protected(April, later, owner == 1 ? 1 : 0));
    }

    [Fact]
    public void TwoHouseholdsWantingOneFieldAreSettledByTheDraw()
    {
        // Two cells of soil at 72 and 144 s, the further one better. The winner takes it and the other the next best.
        CellView grass = WorkedCamp.Map.Cells[Soil];
        TerrainMap map = TerrainMap.Create(7, 1,
            [.. WorkedCamp.Map.Cells[..3], grass, grass with { FertilityPpm = 900_000 }, .. Map.Cells[4..]]);
        var winners = new HashSet<ulong>();
        for (ulong day = 0; day < 20; day++)
        {
            ulong tick = April + 24 * day;
            WorldRecords records = Two(tick, new Stock(SpringFuel, 0, 0, 100_000, 1), map);
            MorningPlan plan = Plan(tick, records);
            ulong[] order = DrawOrder(records, tick);
            Assert.Equal([(4, order[0]), (3, order[1])], plan.Claims.OrderByDescending(c => c.Cell));
            winners.Add(order[0]);
        }

        Assert.Equal(2, winners.Count);
    }

    [Fact]
    public void EveryHouseholdHasATurnBeforeTheSecondAdults()
    {
        // In summer foraging gives 28,655 parts at the soil, 28,625 at the shore and 28,490 in the nearer forest.
        var winners = new HashSet<ulong>();
        for (ulong day = 0; day < 20; day++)
        {
            ulong tick = August + 24 * day;
            WorldRecords records = Two(tick, new Stock(Plenty, 0, 0, 0, 1), Map);
            MorningPlan plan = Plan(tick, records);
            ulong[] order = DrawOrder(records, tick);
            // Adults 1 and 2 are of household 1, and 5 and 6 of household 2.
            ulong[] people = [order[0] * 4 - 3, order[1] * 4 - 3, order[0] * 4 - 2, order[1] * 4 - 2];
            Assert.Equal([Soil, Shore, Wood, FarWood], people.Select(id => plan.Trips.Single(t => t.PersonId == id).Site));
            winners.Add(order[0]);
        }

        Assert.Equal(2, winners.Count);
    }

    /// <summary>A field without a crop and with some cut grain on it, as on a day after the harvest.</summary>
    private static Field Cut(long stored) => Field.Claimed(Soil, 1) with { StoredGrams = stored };

    private static WorldRecords Records(Stock stock, Field? field, params Site[] sites) =>
        With(WorldState.CreateFounders(WorkedCamp.Seed, Map, null, WorkedCamp.Normal).Records, stock, field, sites);

    private static WorldRecords Two(ulong tick, Stock stock, TerrainMap map)
    {
        var definitions = new Definitions(StarterCatalogue.With(("founders.agesYears", "[[28, 30, 7, 2], [28, 30, 7, 2]]")), (_, _, _) => 100);
        WorldRecords records = WorldState.CreateFounders(WorkedCamp.Seed, map, null, definitions).Records;
        Assert.Equal(WorkedCamp.Camp, records.Settlements.Single().Column);
        // Nobody has had a birthday that changes what they eat or do.
        Assert.Equal(6_400, records.Households.Sum(h => HouseholdNeeds.On(SimulationCalendar.DayAt(tick), h.Id, records).FoodMilli));
        return With(records, stock, null, []);
    }

    private static WorldRecords With(WorldRecords records, Stock stock, Field? field, Site[] sites) => records with
    {
        Households = [.. records.Households.Select(h => h with { Stock = stock })],
        Environment = records.Environment with { Fields = field is null ? [] : [field], Sites = [.. sites] },
    };

    /// <summary>The records right after the trips of a plan have left.</summary>
    private static WorldRecords Accepted(WorldRecords records, MorningPlan plan) => records with
    {
        Households = [.. records.Households.Select(h => h with
        {
            Stock = plan.Trips.Where(t => records.People[(int)t.PersonId - 1].HouseholdId == h.Id).Aggregate(h.Stock, (left, t) => left - t.Cargo),
        })],
        Environment = records.Environment with { Fields = [.. plan.Claims.OrderBy(c => c.Cell).Select(c => Field.Claimed(c.Cell, c.HouseholdId))] },
        Transport = records.Transport with { Outcome = plan.Outcome, Walkers = plan.Trips },
    };

    /// <summary>Household, food draw, and the lower ID between equal draws.</summary>
    private static ulong[] DrawOrder(WorldRecords records, ulong tick) => [.. records.Households.Select(h => h.Id)
        .OrderBy(id => KeyedRandom.Draw(records.Seed, tick, id, 5, records.Settlements[0].Id)).ThenBy(id => id)];

    private static long Protected(ulong tick, WorldRecords records, int household) =>
        HouseholdNeeds.ProtectedSeedGrams(SimulationCalendar.DayAt(tick), records.Households[household], records);

    private static MorningPlan Plan(ulong tick, WorldRecords records) =>
        MorningPlanner.Plan(records, tick, records.Settlements.Single(), null, true);

    /// <summary>What the lowest adult does, who chooses first.</summary>
    private static (string Activity, int Cell)? First(ulong tick, WorldRecords records)
    {
        Walker? trip = Plan(tick, records).Trips.FirstOrDefault(t => t.PersonId == 1);
        return trip is null ? null : (trip.Activity, trip.Site);
    }
}
