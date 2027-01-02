using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Meals, work, wild stocks, fields and weather from docs/subsistence.md, one rule at a time.</summary>
public class SubsistenceTests
{
    private static readonly CellView Level = new(1_000, 120, 800, 300_000, Biomes.Grass, false);

    // ---- Weather

    [Theory]
    [InlineData(7, 0, 58)]
    [InlineData(7, 2_160, 131)]
    [InlineData(7, 4_344, 75)]
    [InlineData(7, 6_552, 58)]
    [InlineData(0, 2_160, 62)]
    [InlineData(0, 10_920, 133)]
    [InlineData(7, 10_920, 129)]
    [InlineData(16, 2_160, 138)]
    [InlineData(16, 10_920, 138)]
    [InlineData(42, 2_160, 114)]
    [InlineData(42, 10_920, 83)]
    [InlineData(8760, 2_160, 52)]
    [InlineData(8760, 10_920, 85)]
    public void RainFollowsTheDocumentedDraw(ulong seed, ulong start, int percent)
    {
        Assert.Equal(new Weather(start, percent), Definitions.Standard.WeatherAt(seed, start));
        // The whole season shares one draw.
        Assert.Equal(new Weather(start, percent), Definitions.Standard.WeatherAt(seed, start + 2_000));
    }

    [Fact]
    public void RegionsWithoutACampStillHaveSeasons()
    {
        foreach (WorldState world in new[]
        {
            WorldState.CreateFounders(7, FoundingMaps.AllSea, null), new WorldState(7, FoundingMaps.SmallRiver),
        })
        {
            int events = world.Events.Count;
            WorldSimulation simulation = WorldSimulation.CreateStandard(world);
            simulation.Run(2_159);
            Assert.Equal(new Weather(0, 58), world.Environment.Weather);
            simulation.Run(2);
            Assert.Equal(new Weather(2_160, 131), world.Environment.Weather);
            Assert.Equal((91, 91UL, Renewal.Zero), (world.Environment.Renewals.Days.Length, world.Environment.Renewals.Days[^1].Day, world.Environment.Renewals.Lifetime));
            Assert.Equal((0, 0, events), (world.Environment.Sites.Length, world.Environment.Fields.Length, world.Events.Count));
            Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(SaveFiles.RoundTrip(world)));
        }
    }

    // ---- Rates and yields

    // An hour is 3,600 s. Winter forage gives 432 g, and a tool-free worker is at 60%.
    [Theory]
    [InlineData(Activities.Forage, 3_286, false, 394)]
    [InlineData(Activities.Fish, 10_640, false, 1_330)]
    [InlineData(Activities.Fish, 10_639, false, 1_329)]
    [InlineData(Activities.Wood, 14_400, true, 20_000)]
    [InlineData(Activities.Wood, 24_000, false, 20_000)]
    [InlineData(Activities.Wood, 23_999, false, 19_999)]
    [InlineData(Activities.Haul, 1_623, false, 18_033)]
    [InlineData(Activities.Sow, 9_000, true, 100)]
    [InlineData(Activities.Sow, 9_000, false, 60)]
    [InlineData(Activities.Tend, 1_799, true, 99)]
    [InlineData(Activities.Cut, 7_128, true, 99)]
    [InlineData(Activities.Cut, 7_128, false, 59)]
    [InlineData(Activities.Cut, 0, true, 0)]
    public void WorkIsCountedInWholeUnits(string activity, long seconds, bool tool, long units) =>
        Assert.Equal(units, WorkRates.UnitsDone(activity, seconds, tool, Season.Winter, Catalogue.Current));

    [Fact]
    public void ToolsOnlyHelpTheWorkThatUsesThem()
    {
        foreach (string activity in new[] { Activities.Fish, Activities.Forage, Activities.Haul })
        {
            Assert.Equal(WorkRates.UnitsDone(activity, 5_000, false, Season.Summer, Catalogue.Current),
                WorkRates.UnitsDone(activity, 5_000, true, Season.Summer, Catalogue.Current));
        }

        Assert.Equal([432L, 528, 720, 720], Enum.GetValues<Season>().Select(s => WorkRates.UnitsDone(Activities.Forage, 3_600, false, s, Catalogue.Current)));
    }

    [Fact]
    public void PlannedTimeIsTheLeastThatDoesTheWork()
    {
        foreach (string activity in Activities.All)
        {
            foreach (bool tool in new[] { false, true })
            {
                foreach (long units in new long[] { 1, 2, 3, 7, 59, 100, 431, 1_330 })
                {
                    long seconds = WorkRates.SecondsFor(activity, units, tool, Season.Spring, Catalogue.Current);
                    Assert.True(WorkRates.UnitsDone(activity, seconds, tool, Season.Spring, Catalogue.Current) >= units);
                    Assert.True(WorkRates.UnitsDone(activity, seconds - 1, tool, Season.Spring, Catalogue.Current) < units);
                }
            }
        }
    }

    // Normal yield is 120 g for a square metre of perfect soil.
    [Theory]
    [InlineData(100, 100, 800_000, false, 100, 9_600)]
    [InlineData(100, 100, 800_000, false, 50, 4_800)]
    [InlineData(100, 100, 800_000, true, 50, 9_600)]
    [InlineData(100, 100, 800_000, true, 150, 9_600)] // A floodplain gains nothing from rain either.
    [InlineData(100, 100, 800_000, false, 131, 10_560)] // Rain is worth 110% at most.
    [InlineData(100, 100, 800_000, false, 110, 10_560)]
    [InlineData(100, 0, 800_000, false, 100, 4_800)]
    [InlineData(100, 40, 800_000, false, 100, 6_720)]
    [InlineData(3_000, 3_000, 1_000_000, false, 110, 396_000)]
    [InlineData(1, 0, 999_999, false, 99, 59)] // 59.39. Rounding after each step would give 58.
    [InlineData(0, 0, 800_000, false, 100, 0)]
    public void RipeGrainComesFromOneDivision(int sown, int tended, int fertility, bool reliable, int rain, long grams) =>
        Assert.Equal(grams, CropYield.Ripe(sown, tended, fertility, reliable, rain, Catalogue.Current.Crop));

    [Fact]
    public void CuttingCreditsTheWholeCropInTheEnd()
    {
        Assert.Equal(9_600, CropYield.Normal(100, 800_000, Catalogue.Current.Crop));
        Assert.Equal([0L, 4_704, 9_504, 9_600], new[] { 0, 49, 99, 100 }.Select(cut => CropYield.Cut(9_600, cut, 100)));
        Assert.Equal([33L, 66, 100], new[] { 1, 2, 3 }.Select(cut => CropYield.Cut(100, cut, 3)));
    }

    [Theory]
    [InlineData(400_000, Biomes.Grass, 1_000, true)]
    [InlineData(399_999, Biomes.Grass, 1_000, false)]
    [InlineData(900_000, Biomes.Forest, 1_000, false)]
    [InlineData(900_000, Biomes.Wetland, 1_000, false)]
    [InlineData(900_000, Biomes.Grass, 2_499, true)]
    [InlineData(900_000, Biomes.Grass, 2_500, false)] // A slope of exactly 15%.
    public void OnlyGoodLevelGrassCanBeAField(int fertility, string biome, int elevation, bool eligible)
    {
        TerrainMap map = TerrainMap.Create(2, 1, [Level with { FertilityPpm = fertility, BiomeKey = biome, ElevationCm = elevation }, Level]);
        Assert.Equal(eligible, CropYield.IsEligible(map, 0, Catalogue.Current.Crop));
    }

    // ---- Meals and stores

    [Fact]
    public void NeedsFollowAgeAndSeason()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.SmallRiver);
        // Household 1 has children of 7 and 2, household 3 of 13 and 6, household 5 of 15 and 9.
        Assert.Equal([3_200L, 3_400, 3_700], new ulong[] { 1, 3, 5 }.Select(id => HouseholdNeeds.On(1, id, world.Records).FoodMilli));
        Assert.Equal(40_000, world.Households.Sum(h => HouseholdNeeds.On(1, h.Id, world.Records).FoodMilli));
        Assert.Equal([12_000L, 6_000, 4_000, 8_000], new ulong[] { 1, 91, 182, 274 }.Select(day => HouseholdNeeds.On(day, 1, world.Records).FuelGrams));
        // Person 4 is 2 years and 148 days old, so the fifth birthday falls on day 948.
        Assert.Equal([3_200L, 3_400], new ulong[] { 947, 948 }.Select(day => HouseholdNeeds.On(day, 1, world.Records).FoodMilli));
    }

    [Fact]
    public void FreshFoodFeedsThreeMealsAndThenSpoils()
    {
        // 4,800 g of fish a day fill everyone.
        WorldSimulation simulation = WorkedCamp.Start(Rates(("wild.fishGramsPerHour", "20000")), Day1(new WorkOrder(1, Activities.Fish, WorkedCamp.Shore, 20_000)));
        Household Home() => simulation.World.Households[0];
        simulation.Run(24);
        Assert.Equal([new Lot(1, Goods.Fish, 15_200)], Home().Lots);
        simulation.Run(24);
        Assert.Equal([new Lot(1, Goods.Fish, 10_400)], Home().Lots);
        Assert.Equal(new Stock(0, 10_400, 0, 144_000, 1), Home().Stock);
        simulation.Run(24);
        Assert.Empty(Home().Lots);
        Assert.Equal(new Stock(0, 0, 0, 144_000, 1), Home().Stock);
        Assert.Equal((14_400L, 5_600L), (Home().Accounts.Lifetime.Eaten.Fish, Home().Accounts.Lifetime.Spoiled.Fish));
        Assert.Equal(5_600, Home().Accounts.Closed[2].Totals.Spoiled.Fish);
    }

    [Fact]
    public void OldestFoodGoesFirstAndFishBeforeForage()
    {
        // A day needs 38,400 parts. Fish has 8 in a gram and foraged food 5.
        WorldSimulation simulation = WorkedCamp.Start(
            Rates(("wild.fishGramsPerHour", "20000"), ("wild.forageGramsPerHour", "[20000, 528, 720, 720]")), WalkMaps.Script(day => day switch
            {
                1 => [new WorkOrder(1, Activities.Fish, WorkedCamp.Shore, 1_001), new WorkOrder(2, Activities.Forage, WorkedCamp.Field, 10_000)],
                2 => [new WorkOrder(1, Activities.Fish, WorkedCamp.Shore, 5_000)],
                _ => [],
            }));
        simulation.Run(24);
        // 8,008 parts of fish, then 30,392 / 5 rounded up.
        Assert.Equal([new Lot(1, Goods.ForagedFood, 10_000 - 6_079)], simulation.World.Households[0].Lots);
        simulation.Run(24);
        // Yesterday's 3,921 g give 19,605 parts, and 18,795 / 8 is rounded up. No bite is carried over.
        Assert.Equal([new Lot(2, Goods.Fish, 5_000 - 2_350)], simulation.World.Households[0].Lots);
        Assert.Equal(144_000, simulation.World.Households[0].Stock.Grain);
        Assert.Equal(0, simulation.World.Households[0].Accounts.Lifetime.FoodMissingMilli);
    }

    [Fact]
    public void LotsOfTwoGoodsAreKeptByDayThenName()
    {
        WorldSimulation simulation = WorkedCamp.Start(
            Rates(("wild.fishGramsPerHour", "20000"), ("wild.forageGramsPerHour", "[20000, 528, 720, 720]")),
            Day1(new WorkOrder(1, Activities.Forage, WorkedCamp.Field, 9_000), new WorkOrder(2, Activities.Fish, WorkedCamp.Shore, 9_000)));
        simulation.Run(10);
        WorldState world = simulation.World;
        Assert.Equal([new Lot(1, Goods.Fish, 9_000), new Lot(1, Goods.ForagedFood, 9_000)], world.Households[0].Lots);
        Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(SaveFiles.Load(SavedText.Pack(FoundingMaps.Text(world)), world.Definitions)));
    }

    [Fact]
    public void SeedIsReleasedAfterThreeMissedMeals()
    {
        // 10 kg is less than the 45 kg that a field takes, so all of it is kept for sowing.
        WorldSimulation simulation = WorkedCamp.Start(Opening(10_000), Idle);
        WorldState world = simulation.World;
        Assert.Equal(10_000, HouseholdNeeds.ProtectedSeedGrams(1, world.Households[0], world.Records));
        foreach (long grain in new long[] { 10_000, 10_000, 10_000, 8_080, 8_080, 8_080, 8_080, 6_160 })
        {
            simulation.Run(24);
            Assert.Equal(grain, world.Households[0].Stock.Grain);
        }

        // One full meal stops it until three more were missed, although the shortage is still open.
        Assert.Equal([3_200L, 3_200, 3_200, 0, 3_200, 3_200, 3_200, 0], world.Households[0].Accounts.Days[..8].Select(d => d.Totals.FoodMissingMilli));
        Assert.Equal(72UL, Assert.Single(world.Events, e => e.Reason == SubsistenceEvents.Food).Tick);
    }

    [Fact]
    public void NothingIsKeptForSowingWithoutAField()
    {
        // The same store where no cell but the camp is fertile enough, and where the trial does not farm.
        TerrainMap poor = WorkedCamp.Map.WithCell(WorkedCamp.Field, 0, WorkedCamp.Map.Cells[WorkedCamp.Field] with { FertilityPpm = 399_999 });
        foreach (WorldSimulation simulation in new[]
        {
            WorkedCamp.Start(Opening(10_000), Idle, poor), WorkedCamp.Start(Opening(10_000), Idle with { Sowing = false }),
        })
        {
            simulation.Run(24);
            Assert.Equal(8_080, simulation.World.Households[0].Stock.Grain);
        }
    }

    // ---- Trips and reservations

    [Fact]
    public void ALongWalkLeavesLessTimeToFish()
    {
        // The camp has one shore 72 s to the west and another 720 s to the east, with a lake below each.
        CellView lake = Level with { BiomeKey = Biomes.Lake, IsOpenWater = true };
        CellView rock = Level with { BiomeKey = Biomes.Rock };
        const int Width = 13;
        const int Camp = 1;
        var cells = Enumerable.Repeat(Level, Width).Concat(Enumerable.Repeat(rock, Width)).ToArray();
        cells[Camp] = Level with { FertilityPpm = 1_000_000 };
        cells[Width] = lake;
        cells[Width + Camp + 10] = lake;
        cells[Width + Camp] = Level with { BiomeKey = Biomes.Forest };
        // A spring at the camp keeps it away from both shores.
        TerrainMap map = TerrainMap.Create(Width, 2, cells, [new RiverSegment(15_000, 5_000, 15_000, 0, 50, 5)]);
        WorldSimulation simulation = WorkedCamp.Start(options: WalkMaps.Script(_ =>
            [new WorkOrder(1, Activities.Fish, Camp - 1), new WorkOrder(2, Activities.Fish, Camp + 10)]), map: map);
        simulation.Run(7);
        WorldState world = simulation.World;
        Assert.Equal((Camp, 0), (world.Settlements[0].Column, world.Settlements[0].Row));
        Assert.Equal([72, 720], world.Transport.Walkers.Select(w => w.EdgeSeconds.Sum()));
        // 28,656 and 27,360 s at 450 g an hour.
        Assert.Equal([3_582L, 3_420], world.Transport.Walkers.Select(w => w.PlannedUnits));
        simulation.Run(10);
        Assert.Equal(7_002, world.Households[0].Stock.Fish);
    }

    [Theory]
    [InlineData(Activities.Fish)]
    [InlineData(Activities.Forage)] // Another job on the same land is refused as well.
    public void AReservedSiteTakesNobodyElse(string second)
    {
        WorldSimulation simulation = WorkedCamp.Start(options: Day1(
            new WorkOrder(2, Activities.Fish, WorkedCamp.Shore, 1_000), new WorkOrder(1, second, WorkedCamp.Shore, 1_000)));
        simulation.Run(24 - 1);
        Assert.Equal([2UL], simulation.World.Transport.Walkers.Select(w => w.PersonId));
        // 8,000 s for a kilogram and the way of one person.
        Assert.Equal((8_172L, 172L), (simulation.World.Households[0].Accounts.Today.LabourSeconds, simulation.World.Households[0].Accounts.Today.TravelSeconds));
        Assert.Equal(1_000, simulation.World.Households[0].Accounts.Today.Extracted.Fish);
    }

    [Fact]
    public void OneToolServesOnePerson()
    {
        WorldSimulation simulation = WorkedCamp.Start(options: Day1(
            new WorkOrder(2, Activities.Wood, WorkedCamp.Wood, 3_000), new WorkOrder(1, Activities.Sow, WorkedCamp.Field, 10)));
        simulation.Run(7);
        // Sowing is out of season in January, so nobody takes that order and the tool goes to the wood.
        Assert.Equal([(2UL, true)], simulation.World.Transport.Walkers.Select(w => (w.PersonId, w.Tool)));

        WorldSimulation april = WorkedCamp.Start(options: WalkMaps.Script(day => day == WorkedCamp.SowDay
            ? [new WorkOrder(2, Activities.Wood, WorkedCamp.Wood, 3_000), new WorkOrder(1, Activities.Sow, WorkedCamp.Field, 10)] : []));
        april.Run(2_167);
        Assert.Equal([(1UL, false, 1_500), (2UL, true, 2_160)], april.World.Transport.Walkers.Select(w => (w.PersonId, w.Tool, w.PlannedWorkSeconds)));
    }

    [Fact]
    public void ADayWithoutAnythingToDoLeavesEverybodyHome()
    {
        // A river that nobody can cross runs beside the camp, which is the whole of its world.
        WorldSimulation simulation = WorldSimulation.CreateStandard(WorldState.CreateFounders(42, WalkMaps.CutOff, null));
        WorldState world = simulation.World;
        Assert.Empty(CampSearch.Of(world.Terrain, 0, [], world.Definitions.Catalogue.Walking).Cells);
        simulation.Run(120);
        Assert.All(world.People, p => Assert.Equal((5_000L, 5_000L), (p.XCm, p.YCm)));
        Assert.All(world.Households, h =>
        {
            Assert.Equal((0L, 144_000L - h.Accounts.Lifetime.Eaten.Grain, 0L), (h.Stock.Firewood, h.Stock.Grain, h.Accounts.Lifetime.LabourSeconds));
            Assert.Equal(new Gap(3, h.Id + 1, 3, 36_000), h.FuelGap);
        });
        // One event for each home at the same midnight, in the order of their numbers.
        Assert.Equal(Enumerable.Range(1, 12).Select(i => ((ulong)i + 1, 120UL, (ulong)i)), world.Events.Skip(1).Select(e => (e.Id, e.Tick, e.Subject.Id)));
        simulation.Run(7);
        Assert.Equal("127 127 no-task", WalkMaps.Describe(world));
    }

    // ---- Forest

    [Fact]
    public void ACutForestTurnsToGrassBeforeTheRestGrowsBack()
    {
        var definitions = new Definitions(
            StarterCatalogue.OneHousehold(("wild.woodCapacityGrams", "40000"), ("wild.woodRegrowthGramsPerSeason", "10000")), (_, _, _) => 100);
        CellView forest = WorkedCamp.Map.Cells[WorkedCamp.Wood];
        TerrainMap map = TerrainMap.Create(6, 1, [.. WorkedCamp.Map.Cells, forest]);
        WorldSimulation simulation = WorkedCamp.Start(definitions, WalkMaps.Script(day => day switch
        {
            1 or 2 or 91 => [new WorkOrder(2, Activities.Wood, WorkedCamp.Wood, 20_000)],
            3 => [new WorkOrder(2, Activities.Wood, WorkedCamp.Wood + 1, 20_000)],
            _ => [],
        }), map);
        WorldState world = simulation.World;
        Assert.Equal(WorkedCamp.Camp, world.Settlements[0].Column);
        simulation.Run(2_159);
        // Bare ground stays forest until the season ends.
        Assert.Equal([new Site(4, 0, 48_000, 0), new Site(5, 0, 48_000, 20_000)], world.Environment.Sites);
        Assert.Equal((Biomes.Forest, 0UL), (world.Terrain.Cells[4].BiomeKey, world.Terrain.Revision));
        simulation.Step();
        Assert.Equal((forest with { BiomeKey = Biomes.Grass }, forest, 1UL), (world.Terrain.Cells[4], world.Terrain.Cells[5], world.Terrain.Revision));
        Assert.Equal([new Site(5, 0, 48_000, 30_000)], world.Environment.Sites);
        Assert.Equal(new Renewal(10_000, 0, 0, 0), world.Environment.Renewals.Lifetime);
        Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(SaveFiles.RoundTrip(world)));

        simulation.Run(7);
        Assert.Equal(WalkOutcomes.NoTask, world.Transport.Outcome);
    }

    // ---- Fields and harvest

    // Sown, tended and cut square metres of a field that gives 96 g for each.
    [Theory]
    [InlineData(100, 0, 0, SubsistenceEvents.MissedCut, 9_600, 9_600)]
    [InlineData(100, 40, 3_840, SubsistenceEvents.MissedCut, 9_600, 5_760)]
    [InlineData(0, 0, 0, SubsistenceEvents.MissedCut, 4_800, 4_800)]
    public void OctoberRecordsWhatNobodyCut(int tended, int cut, long cutGrams, string reason, long ripe, long lost)
    {
        WorldSimulation simulation = WorkedCamp.Start(options: Crop(100, tended, cut));
        WorldState world = simulation.World;
        simulation.Run(6_551);
        Assert.DoesNotContain(world.Events, e => e.Kind == SubsistenceEvents.CropFailed);
        simulation.Step();
        HistoryEvent entry = Assert.Single(world.Events, e => e.Kind == SubsistenceEvents.CropFailed);
        Assert.Equal((6_552UL, reason, new EntityRef("household", 1), (WorkedCamp.Field, 0)), (entry.Tick, entry.Reason, entry.Subject, entry.Cell!.Value));
        Assert.Equal(new CropFailureFacts(100, tended, cut, 800_000, 100, false, 9_600, ripe, lost), entry.Facts);
        Assert.Empty(entry.Actors);
        Assert.Empty(entry.Causes);
        Assert.Equal(Field.Claimed(WorkedCamp.Field, 1), world.Environment.Fields.Single());
        Totals sum = world.Households[0].Accounts.Lifetime;
        Assert.Equal((cutGrams, lost), (sum.CutGrams, sum.UncutLossGrams));
        Assert.Equal(cut > 0 ? 1 : 0, world.Events.Count(e => e.Kind == SubsistenceEvents.FirstHarvest));
    }

    [Fact]
    public void ACropWithoutGrainFailsForThatReason()
    {
        var definitions = new Definitions(StarterCatalogue.OneHousehold(("crop.untendedPpm", "0")), (_, _, _) => 100);
        WorldSimulation simulation = WorkedCamp.Start(definitions, Crop(100, 0, 0));
        simulation.Run(6_552);
        HistoryEvent entry = Assert.Single(simulation.World.Events, e => e.Kind == SubsistenceEvents.CropFailed);
        Assert.Equal((SubsistenceEvents.ZeroYield, new CropFailureFacts(100, 0, 0, 800_000, 100, false, 9_600, 0, 0)), (entry.Reason, entry.Facts));
    }

    [Fact]
    public void WhatCannotBeCarriedWaitsInTheField()
    {
        // Two days of sowing, one of tending, a day's cutting of 398 m², and the rest hauled in August.
        WorldSimulation simulation = WorkedCamp.Start(Opening(500_000), WalkMaps.Script(day => day switch
        {
            91 or 92 => [new WorkOrder(1, Activities.Sow, WorkedCamp.Field, 200)],
            152 => [new WorkOrder(1, Activities.Tend, WorkedCamp.Field)],
            182 => [new WorkOrder(1, Activities.Cut, WorkedCamp.Field)],
            213 => [new WorkOrder(2, Activities.Haul, WorkedCamp.Field)],
            _ => [],
        }));
        WorldState world = simulation.World;
        simulation.Run(4_344);
        long before = world.Households[0].Stock.Grain;
        // 28,800 - 144 s at 72 s each.
        simulation.Run(23);
        Field field = world.Environment.Fields.Single();
        Assert.Equal((400, 400, 398, 38_400L, 18_208L), (field.SownM2, field.TendedM2, field.CutM2, field.RipeGrams, field.StoredGrams));
        Assert.Equal(before + 20_000, world.Households[0].Stock.Grain);

        // The end of July takes 1% of 18,208 g. Its owner's account carries the loss.
        simulation.Run(212 * 24 - world.Tick);
        field = world.Environment.Fields.Single();
        Assert.Equal((18_026L, 80_000L), (field.StoredGrams, field.LossRemainder));
        simulation.Run(7);
        Walker hauler = Assert.Single(world.Transport.Walkers);
        Assert.Equal((18_026L, 1_623), (hauler.PlannedUnits, hauler.PlannedWorkSeconds));
        before = world.Households[0].Stock.Grain;
        simulation.Run(1);
        Assert.Equal((WalkStages.Done, 0L, before + 18_026), (world.Transport.Walkers[0].Stage, world.Environment.Fields[0].StoredGrams, world.Households[0].Stock.Grain));

        // Two square metres were left standing. 38,400 - 38,208 g.
        simulation.Run(6_552 - world.Tick);
        Assert.Equal(new CropFailureFacts(400, 400, 398, 800_000, 100, false, 38_400, 38_400, 192),
            Assert.Single(world.Events, e => e.Kind == SubsistenceEvents.CropFailed).Facts);
        // The remainder stays with the store, empty or not.
        Assert.Equal(Field.Claimed(WorkedCamp.Field, 1) with { LossRemainder = 80_000 }, world.Environment.Fields.Single());
    }

    /// <summary>
    /// One row with the camp at column 25. Column 0 is 25 grass edges or exactly 1,800 s to the west, and column 48 is 23
    /// edges to the east that take 1,801 s, because of five forest cells and rock on the way. Column 49 is further still.
    /// </summary>
    [Theory]
    [InlineData(0, "0:500 48:900")] // A second too far counts for more than better soil.
    [InlineData(48, "48:900")] // It still qualifies if there is nothing else.
    [InlineData(48, "48:500 49:900")] // Then the nearest wins, not the best.
    [InlineData(0, "0:900 20:500 24:500")] // Within the half hour the best soil wins, not the nearest.
    [InlineData(20, "0:900 20:900")] // Equal soil is settled by time,
    [InlineData(24, "24:900 26:900")] // and equal time by the lower index.
    [InlineData(null, "0:399 48:399")]
    public void AFieldIsChosenByTimeLimitThenSoil(int? expected, string fertile)
    {
        const int Camp = 25;
        CellView[] cells = [.. Enumerable.Repeat(Level, 50)];
        cells[Camp] = Level with { FertilityPpm = 1_000_000 };
        foreach (int position in new[] { 2, 3, 7, 9, 11 })
        {
            cells[Camp + position] = Level with { BiomeKey = Biomes.Forest };
        }

        cells[Camp + 5] = Level with { BiomeKey = Biomes.Rock };
        foreach (string[] field in fertile.Split(' ').Select(f => f.Split(':')))
        {
            int cell = int.Parse(field[0], System.Globalization.CultureInfo.InvariantCulture);
            cells[cell] = cells[cell] with { FertilityPpm = 1_000 * int.Parse(field[1], System.Globalization.CultureInfo.InvariantCulture) };
        }

        // The spring leaves the camp northwards, out of everybody's way.
        TerrainMap map = TerrainMap.Create(50, 1, cells, [new RiverSegment(255_000, 5_000, 255_000, 0, 50, 5)]);
        var definitions = new Definitions(StarterCatalogue.OneHousehold(
            ("founders.stockPerHousehold.firewood", "10000000"), ("founders.stockPerHousehold.grain", "10000000")), (_, _, _) => 100);
        WorldState world = WorldState.CreateFounders(7, map, null, definitions);
        Assert.Equal(Camp, world.Settlements.Single().Column);
        CampSearch search = CampSearch.Of(map, Camp, [], definitions.Catalogue.Walking);
        Assert.Equal((1_800, 1_801, 1_873), (search.SecondsTo(0)!.Value, search.SecondsTo(48)!.Value, search.SecondsTo(49)!.Value));

        // Nobody walks before April, so that no path changes the times. Then the household decides for itself.
        WalkMaps.With(world, Idle).Run(2_160);
        WorldSimulation.CreateStandard(world).Run(7);
        Walker[] sowing = [.. world.Transport.Walkers.Where(w => w.Activity == Activities.Sow)];
        if (expected is null)
        {
            Assert.Empty(sowing);
            Assert.Empty(world.Environment.Fields);
            return;
        }

        Assert.Equal(expected, Assert.Single(sowing).Site);
        Assert.Equal(Field.Claimed(expected.Value, 1), Assert.Single(world.Environment.Fields));
        // The forage is gone with the claim.
        Assert.Equal(48_000, world.Environment.Renewals.Lifetime.ForageRetiredGrams);
        Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(SaveFiles.RoundTrip(world)));
    }

    // ---- Order of work and caches

    [Theory]
    [InlineData(7, 0)]
    [InlineData(2_167, 12)] // 1 April, when every household claims its field.
    public void RecordsInAnotherOrderGetTheSameTrips(ulong morning, int claims)
    {
        TerrainMap map = TerrainGenerator.Generate(42, 64, 48, new TerrainSettings());
        WorldState world = WorldState.CreateFounders(42, map, new TerrainSettings());
        WorldSimulation.CreateStandard(world).Run(morning - 1);
        // A world keeps its records in ID order, so only the planner can be given them the other way round.
        MorningPlan plan = Plan(world.Records);
        MorningPlan turned = Plan(world.Records with
        {
            People = [.. world.People.Reverse()], Households = [.. world.Households.Reverse()],
        });
        Assert.True(plan.Trips.Length > 12);
        Assert.Equal(plan.Trips.Select(Trip), turned.Trips.Select(Trip));
        Assert.Equal(claims, plan.Claims.Length);
        Assert.Equal(plan.Claims, turned.Claims);

        MorningPlan Plan(WorldRecords records) => MorningPlanner.Plan(records, morning, world.Settlements.Single(), null, true);

        static string Trip(Walker w) => $"{w.PersonId} {w.Activity} {w.Tool} {w.PlannedUnits} {w.PlannedWorkSeconds} {string.Join(",", w.Cells)}";
    }

    [Fact]
    public void AWarmCacheChangesNothing()
    {
        TerrainMap map = TerrainGenerator.Generate(42, 64, 48, new TerrainSettings());
        WorldState warm = WorldState.CreateFounders(42, map, new TerrainSettings());
        WorldState cold = WorldState.CreateFounders(42, WalkMaps.Copy(map), new TerrainSettings());
        WorldSimulation simulation = WorldSimulation.CreateStandard(warm);
        int camp = warm.Records.CellOf(warm.Settlements.Single());
        for (int day = 0; day < 8; day++)
        {
            simulation.Run(24);
            cold = WalkMaps.Changed(cold, terrain: WalkMaps.Copy(cold.Terrain));
            WorldSimulation.CreateStandard(cold).Run(24);
            WalkingRules rules = warm.Definitions.Catalogue.Walking;
            CampSearch cached = CampSearch.Of(warm.Terrain, camp, warm.Transport.Wear, rules);
            CampSearch built = CampSearch.Build(warm.Terrain, camp, warm.Transport.Wear, rules);
            Assert.Equal(built.Cells, cached.Cells);
            Assert.Equal(built.Cells.Select(built.SecondsTo), built.Cells.Select(cached.SecondsTo));
            foreach (int cell in built.Cells.Where((_, i) => i % 97 == 0))
            {
                Assert.Equal(built.RouteTo(cell).Cells, cached.RouteTo(cell).Cells);
                Assert.Equal(built.RouteTo(cell).EdgeSeconds, cached.RouteTo(cell).EdgeSeconds);
            }
        }

        Assert.Equal(FoundingMaps.Text(warm), FoundingMaps.Text(cold));
    }

    // ---- Views

    [Fact]
    public void ViewsShowTheHouseholdItsFieldAndItsLand()
    {
        WorldSimulation simulation = WorkedCamp.Start();
        simulation.Run(23);
        var host = new WorldHost(simulation);
        Assert.True(host.TryStep());
        IWorldView first = host.Current;
        Assert.True(first.TryHousehold(1, out HouseholdView? home));
        // 143,280 g less the 45,000 g for 3,000 m², at 20 parts in a gram and 12 in a milli-ration.
        Assert.Equal((45_000L, 163_800L, new DailyNeed(3_200, 12_000)), (home.ProtectedSeedGrams, home.FoodMilli, home.Need));
        Assert.Equal((511L, 26L), (home.FoodTenthDays, home.FuelTenthDays));
        Assert.Equal([1UL, 2, 3, 4], home.Members);
        Assert.Null(home.Field);
        Assert.True(first.TrySite(WorkedCamp.Shore, 0, out SiteStockView? shore));
        Assert.Equal((new Site(1, 87_000, 48_000, 0), new Site(1, 90_000, 48_000, 0), null), (shore.Now, shore.Full, shore.Field));
        Assert.False(first.TrySite(5, 0, out _));
        Assert.False(first.TryHousehold(2, out _));
        Assert.Equal(new WeatherView(Season.Winter, 0, 100, -80, 25), first.Weather);
        Assert.Equal((40, 200), (first.Weather.TemperatureDeciC(WorkedCamp.Map.Cells[2]), first.Weather.RainMm(WorkedCamp.Map.Cells[2])));
        Assert.Empty(first.FieldsIn(new BoundsCm(0, 0, 50_000, 10_000)));

        while (host.Current.Tick < 4_353)
        {
            host.TryStep();
        }

        IWorldView later = host.Current;
        FieldView field = Assert.Single(later.FieldsIn(BoundsCm.OfCells(WorkedCamp.Field, 0, WorkedCamp.Field + 1, 1)));
        Assert.Equal((WorkedCamp.Field, 0, 3_000, 99), (field.Column, field.Row, field.TargetM2, field.Field.CutM2));
        Assert.Empty(later.FieldsIn(BoundsCm.OfCells(0, 0, WorkedCamp.Field, 1)));
        Assert.True(later.TrySite(WorkedCamp.Field, 0, out SiteStockView? claimed));
        Assert.Equal((0L, field), (claimed.Full.ForageGrams, claimed.Field));
        Assert.Equal([2UL, 3, 4], later.RecentEvents(3).Select(e => e.Id));
        Assert.Equal(120, later.Weather.RainMm(WorkedCamp.Map.Cells[2]));
        // The older view still shows its own day.
        Assert.True(first.TryHousehold(1, out HouseholdView? old));
        Assert.Equal(143_280, old.Household.Stock.Grain);
    }

    [Fact]
    public void HouseholdsArePagedByCamp()
    {
        IWorldView view = new WorldHost(WalkMaps.Simulation(FoundingMaps.SmallRiver)).Current;
        QueryPage<HouseholdView> first = view.HouseholdsOf(1, 0, 5);
        Assert.Equal([1UL, 2, 3, 4, 5], first.Rows.Select(h => h.Household.Id));
        Assert.Equal(5UL, first.Next!.Value);
        QueryPage<HouseholdView> last = view.HouseholdsOf(1, 10, 5);
        Assert.Equal([11UL, 12], last.Rows.Select(h => h.Household.Id));
        Assert.Null(last.Next);
        Assert.Empty(view.HouseholdsOf(2, 0, 5).Rows);
        // 800 mm with 30% of it in spring and 131% of that.
        Assert.Equal(314, new WeatherView(Season.Spring, 2_160, 131, 0, 30).RainMm(Level));
    }

    private static SubsistenceOptions Idle { get; } = new((_, _) => []);

    private static SubsistenceOptions Day1(params WorkOrder[] orders) => WalkMaps.Script(day => day == 1 ? orders : []);

    /// <summary>Sows in April, tends in June and cuts in July, each as far as asked.</summary>
    private static SubsistenceOptions Crop(int sown, int tended, int cut) => WalkMaps.Script(day => day switch
    {
        WorkedCamp.SowDay => [new WorkOrder(1, Activities.Sow, WorkedCamp.Field, sown)],
        WorkedCamp.TendDay when tended > 0 => [new WorkOrder(1, Activities.Tend, WorkedCamp.Field, tended)],
        WorkedCamp.CutDay when cut > 0 => [new WorkOrder(1, Activities.Cut, WorkedCamp.Field, cut)],
        _ => [],
    });

    private static Definitions Rates(params (string, string)[] edits) =>
        new(StarterCatalogue.OneHousehold([("founders.stockPerHousehold.firewood", "0"), .. edits]), (_, _, _) => 100);

    private static Definitions Opening(long grain) => new(
        StarterCatalogue.OneHousehold(("founders.stockPerHousehold.grain", grain.ToString(System.Globalization.CultureInfo.InvariantCulture))), (_, _, _) => 100);
}
