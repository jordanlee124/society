using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Choosing a site and creating the founders, from docs/founding.md.</summary>
public class FoundingTests
{
    // Worked out by hand from the two documented formulas.
    private static readonly FoundingCandidate West = new(0, 0, 744_000, 680_000, 1_000_000, 600_000, 1_000_000, 0, 0, 1_000_000, 20_000);
    private static readonly FoundingCandidate Middle = new(1, 0, 732_000, 665_000, 950_000, 600_000, 1_000_000, 0, 0, 1_000_000, 10_000);
    private static readonly FoundingCandidate East = new(2, 0, 720_000, 650_000, 900_000, 600_000, 1_000_000, 0, 0, 1_000_000, 0);

    private const string NoGoods = "{\"firewood\":0,\"fish\":0,\"foraged-food\":0,\"grain\":0,\"tools\":0}";
    private const string NoRenewal = "{\"fishRenewalGrams\":0,\"forageRenewalGrams\":0,\"forageRetiredGrams\":0,\"timberGrowthGrams\":0}";
    private const string NoTotals = "{\"cutGrams\":0,\"eaten\":" + NoGoods + ",\"extracted\":" + NoGoods + ",\"foodDueMilli\":0,\"foodMissingMilli\":0,"
        + "\"fuelDueGrams\":0,\"fuelMissingGrams\":0,\"labourSeconds\":0,\"seedGrams\":0,\"spoiled\":" + NoGoods + ",\"travelSeconds\":0,\"uncutLossGrams\":0}";

    // Mother, father, older child, younger child.
    private static readonly int[][] AgesYears =
    [
        [28, 30, 7, 2], [32, 31, 10, 4], [35, 37, 13, 6], [26, 29, 5, 1], [38, 36, 15, 9], [31, 33, 8, 3],
        [34, 35, 12, 7], [29, 27, 6, 2], [36, 40, 14, 8], [30, 32, 9, 5], [33, 34, 11, 4], [27, 28, 6, 1],
    ];

    [Fact]
    public void SmallRiverRanksItsThreeCells()
    {
        FoundingSurvey all = Survey(FoundingMaps.SmallRiver);
        Assert.Equal((3, West, Middle), (all.EligibleCount, all.Winner, all.RunnerUp));
        Assert.Equal((0, 0, 0, 0, 0), FoundingMaps.Counts(all));

        FoundingSurvey reserved = Survey(FoundingMaps.SmallRiver, 0);
        Assert.Equal((2, Middle, East), (reserved.EligibleCount, reserved.Winner, reserved.RunnerUp));
        Assert.Equal((0, 0, 1, 0, 0), FoundingMaps.Counts(reserved));

        FoundingSurvey full = Survey(FoundingMaps.SmallRiver, 0, 1, 2);
        Assert.Equal((0, null, null), (full.EligibleCount, full.Winner, full.RunnerUp));
        Assert.Equal((0, 0, 3, 0, 0), FoundingMaps.Counts(full));
    }

    [Fact]
    public void WoodScoreFallsFromFullCreditToTheReach()
    {
        (long DistanceCm, int Ppm)[] expected =
            [(0, 1_000_000), (50_000, 1_000_000), (50_001, 999_994), (125_000, 500_000), (199_999, 7), (200_000, 0)];
        Assert.All(expected, e => Assert.Equal(e.Ppm, FoundingSurvey.WoodPpm(e.DistanceCm, FoundingMaps.Rules)));
        Assert.Equal(800_000, FoundingSurvey.FoundingPpm(750_000, 1_000_000, FoundingMaps.Rules));
        Assert.Equal(700_000, FoundingSurvey.FoundingPpm(750_000, 500_000, FoundingMaps.Rules));
        Assert.Equal(743_999, FoundingSurvey.FoundingPpm(680_001, 999_994, FoundingMaps.Rules)); // 743,999.6
        Assert.Equal(123, FoundingSurvey.FoundingPpm(123, 1_000_000, FoundingMaps.Rules with { WoodWeightPercent = 0 }));
        Assert.Equal(456, FoundingSurvey.FoundingPpm(123, 456, FoundingMaps.Rules with { WoodWeightPercent = 100 }));
    }

    [Theory]
    [InlineData(Biomes.Grass, 0)]
    [InlineData(Biomes.Forest, 0)]
    [InlineData(Biomes.Tundra, 0)]
    [InlineData(Biomes.Desert, 0)]
    [InlineData(Biomes.Rock, 1)]
    [InlineData(Biomes.Wetland, 1)]
    [InlineData(Biomes.SaltPan, 1)]
    public void SomeBiomesCannotHoldACamp(string biome, int ground)
    {
        FoundingSurvey survey = Survey(FoundingMaps.Row(
            50, 5, FoundingMaps.Grass with { BiomeKey = biome }, FoundingMaps.Grass, FoundingMaps.Forest));
        Assert.Equal((0, ground, 0, 0, 0), FoundingMaps.Counts(survey));
        Assert.Equal(3 - ground, survey.EligibleCount);
    }

    [Theory]
    [InlineData(1_499, 0)]
    [InlineData(1_500, 2)] // Both sides of a 15% slope.
    [InlineData(6_001, 2)] // Too steep to walk.
    public void SteepGroundCannotHoldACamp(int riseCm, int ground)
    {
        CellView high = FoundingMaps.Grass with { ElevationCm = 100 + riseCm };
        FoundingSurvey survey = Survey(FoundingMaps.Row(50, 5, high, FoundingMaps.Grass, FoundingMaps.Forest));
        Assert.Equal(ground, FoundingMaps.Counts(survey).Ground);
    }

    [Fact]
    public void EachCellIsRejectedAtTheFirstReason()
    {
        // There is no fresh water or wood at all, so every cell also fails the last two conditions.
        TerrainMap map = FoundingMaps.Row(0, 0, FoundingMaps.Sea, FoundingMaps.Rock, FoundingMaps.Grass, FoundingMaps.Grass);
        Assert.Equal((1, 1, 1, 1, 0), FoundingMaps.Counts(Survey(map, 0, 1, 2)));
        Assert.Equal((1, 1, 0, 2, 0), FoundingMaps.Counts(Survey(map)));
    }

    [Fact]
    public void SeaAloneFails() => Assert.Equal((6, 0, 0, 0, 0), Failure(FoundingMaps.AllSea));

    [Fact]
    public void SeasonalWaterAloneFails() => Assert.Equal((0, 0, 0, 3, 0),
        Failure(FoundingMaps.Row(50, 4, FoundingMaps.Grass, FoundingMaps.Grass, FoundingMaps.Forest)));

    [Fact]
    public void ForestBehindALakeIsOutOfReach() => Assert.Equal((1, 1, 0, 0, 1),
        Failure(FoundingMaps.Row(0, 0, FoundingMaps.Grass, FoundingMaps.Lake, FoundingMaps.SteepForest)));

    [Fact]
    public void ForestTwentyStepsAwayIsOutOfReach()
    {
        // Rock fills the way. At 20 steps the forest itself is just as far from the river.
        Assert.Equal((0, 19, 0, 1, 1), Failure(Steps(20)));

        // At 19 steps the scores are (80 × 680,000 + 20 × 66,667) / 100 and (80 × 395,000 + 20 × 1,000,000) / 100.
        FoundingSurvey near = Survey(Steps(19));
        Assert.Equal((0, 18, 0, 0, 0), FoundingMaps.Counts(near));
        Assert.Equal(2, near.EligibleCount);
        Assert.Equal(new FoundingCandidate(0, 0, 557_333, 680_000, 1_000_000, 600_000, 1_000_000, 0, 0, 66_667, 190_000), near.Winner);
        Assert.Equal(new FoundingCandidate(19, 0, 516_000, 395_000, 50_000, 600_000, 1_000_000, 0, 0, 1_000_000, 0), near.RunnerUp);

        static TerrainMap Steps(int steps) => FoundingMaps.Row(
            50, 5, [FoundingMaps.Grass, .. Enumerable.Repeat(FoundingMaps.Rock, steps - 1), FoundingMaps.Forest]);
    }

    [Fact]
    public void OneSurvivorHasNoRunnerUp()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.OneSurvivor);
        FoundingFacts facts = Facts(world);
        Assert.Equal((1, West, null), (facts.EligibleCount, facts.Winner, facts.RunnerUp));
        Assert.Equal(2, facts.Rejected["ground"]);
        Assert.Equal(48, world.People.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(8760)]
    [InlineData(ulong.MaxValue)]
    public void ExactTiesFollowTheDocumentedDraw(ulong seed)
    {
        int[] order = FoundingMaps.TiedOrder(seed);
        FoundingCandidate[] tied = [.. new[] { 0, 2, 4, 6, 8 }.Select(c => East with
        {
            Column = c, GeographyPpm = 680_000, WaterPpm = 1_000_000, FoundingPpm = 744_000,
        })];
        var best = (tied.Single(c => c.Column == order[0]), tied.Single(c => c.Column == order[1]));

        FoundingSurvey survey = FoundingSurvey.Of(seed, FoundingMaps.Tied, FoundingMaps.Rules);
        Assert.Equal(best, (survey.Winner, survey.RunnerUp));
        for (int turn = 0; turn < tied.Length; turn++)
        {
            FoundingCandidate[] turned = [.. tied[turn..], .. tied[..turn]];
            Assert.Equal(best, FoundingSurvey.BestTwo(seed, 9, turned));
            Assert.Equal(best, FoundingSurvey.BestTwo(seed, 9, turned.Reverse()));
        }

        // The score comes first, whatever the draw.
        FoundingCandidate lower = best.Item1 with { FoundingPpm = 743_999 };
        Assert.True(FoundingSurvey.CompareRank(seed, 9, best.Item1, best.Item2) < 0);
        Assert.True(FoundingSurvey.CompareRank(seed, 9, best.Item2, best.Item1) > 0);
        Assert.True(FoundingSurvey.CompareRank(seed, 9, best.Item2, lower) < 0);
        Assert.Equal(FoundingMaps.Text(FoundingMaps.Founded(FoundingMaps.Tied, seed: seed)),
            FoundingMaps.Text(FoundingMaps.Founded(FoundingMaps.Tied, seed: seed)));
    }

    [Fact]
    public void TiesAreDrawnByRowMajorIndex()
    {
        // In the lower row the cell index differs from the column.
        TerrainMap map = TerrainMap.Create(9, 2, [.. Enumerable.Repeat(FoundingMaps.Sea with { ElevationCm = -500 }, 9), .. FoundingMaps.Tied.Cells]);
        for (ulong seed = 0; seed < 8; seed++)
        {
            FoundingMaps.AssertSame(FoundingMaps.Expected(seed, map), Survey(map, seed));
        }
    }

    [Fact]
    public void BestTwoAcceptsFewerCandidates()
    {
        Assert.Equal((null, null), FoundingSurvey.BestTwo(0, 3, []));
        Assert.Equal((Middle, null), FoundingSurvey.BestTwo(0, 3, [Middle]));
        Assert.Equal((West, Middle), FoundingSurvey.BestTwo(0, 3, [East, Middle, West]));
    }

    [Fact]
    public void EveryPersonFollowsTheRoster()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.SmallRiver);
        Assert.Equal(48, world.People.Length);
        for (int i = 0; i < 48; i++)
        {
            ulong id = (ulong)i + 1;
            ulong household = (ulong)(i / 4) + 1;
            ulong mother = (household - 1) * 4 + 1;
            int column = i % 4;
            bool child = column >= 2;
            bool female = column == 0 || (child && (column == 2) == (household % 2 == 1));
            long ageHours = AgesYears[i / 4][column] * 8_760L + 37 * (i + 1) % 365 * 24;
            Assert.Equal(new Person(
                id, household, female ? "female" : "male", "alive", ageHours, 0, null,
                child ? mother : null, child ? mother + 1 : null,
                column switch { 0 => mother + 1, 1 => mother, _ => null }, 1_000_000, 5_000, 5_000), world.People[i]);
        }

        // Seven years and 111 days.
        Person third = world.People[2];
        Assert.Equal(new Person(3, 1, "female", "alive", 63_984, 0, null, 1, 2, null, 1_000_000, 5_000, 5_000), third);
        Assert.Equal((7L, 7L, 8L), (third.AgeYearsAt(0), third.AgeYearsAt(6_095), third.AgeYearsAt(6_096)));
        Assert.Equal(24, world.People.Count(p => p.AgeYearsAt(0) >= 18));
    }

    [Fact]
    public void OpeningAccountsHaveOneOwner()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.SmallRiver);
        Assert.Equal([new Settlement(1, 0, 0, 0)], world.Settlements);
        Assert.Equal(Enumerable.Range(1, 12).Select(i => (ulong)i), world.Households.Select(h => h.Id));
        Assert.All(world.Households, h =>
        {
            Assert.Equal(1UL, h.SettlementId);
            Assert.Equal([("firewood", 24_000L), ("fish", 0), ("foraged-food", 0), ("grain", 144_000), ("tools", 1)], h.Stock.Select(s => (s.Key, s.Value)));
            Assert.Equal(4, world.People.Count(p => p.HouseholdId == h.Id));
            Assert.Equal((0, 0L, null, null), (h.Lots.Length, h.LossRemainder, h.FoodGap, h.FuelGap));
            Assert.Equal((1, 1UL, Totals.Zero, 0), (h.Accounts.Days.Length, h.Accounts.Days[0].Day, h.Accounts.Lifetime, h.Accounts.Months.Length));
        });
        (string, long)[] camp = [("firewood", 288_000), ("fish", 0), ("foraged-food", 0), ("grain", 1_728_000), ("tools", 12)];
        Assert.Equal(camp, WorldState.TotalStock(world.Households).Select(s => (s.Key, s.Value)));
        // 2,880 rations, which is 72 days of the 40 that the camp needs.
        Assert.Equal(2_880, WorldState.TotalStock(world.Households).Grain / Catalogue.Current.Nutrition.GrainGramsPerRation);

        // The event remembers the same totals once. Only the households hold goods.
        Assert.Equal(camp, Facts(world).OpeningStock.Select(s => (s.Key, s.Value)));
        Assert.Equal(13, FoundingMaps.Text(world).Split("\"stock\":").Length);
        Assert.Equal([("event", 2UL), ("household", 13UL), ("person", 49UL), ("settlement", 2UL)], world.NextIds.Select(n => (n.Key, n.Value)));
    }

    [Fact]
    public void RosterIssuesIdsInOrderAndAllowsNoTools()
    {
        Catalogue catalogue = CatalogueTests.Parse(CatalogueTests.Edited("\"tools\": 1", "\"tools\": 0"));
        var issued = new List<string>();
        FounderGroup group = FounderRoster.Create(catalogue, new Settlement(7, 2, 3, 0), type =>
        {
            issued.Add(type);
            return 100 + (ulong)issued.Count(t => t == type);
        });

        Assert.Equal([.. Enumerable.Repeat("household", 12), .. Enumerable.Repeat("person", 48)], issued);
        Assert.All(group.Households, h => Assert.Equal((7UL, 0L), (h.SettlementId, h.Stock["tools"])));
        Assert.Equal((101UL, 101UL, 102UL), (group.People[2].HouseholdId, group.People[2].MotherId!.Value, group.People[2].FatherId!.Value));
        Assert.All(group.People, p => Assert.Equal((25_000L, 35_000L), (p.XCm, p.YCm)));
    }

    [Fact]
    public void SuccessIsEncodedAsDocumented()
    {
        string text = FoundingMaps.Text(FoundingMaps.Founded(FoundingMaps.SmallRiver));
        string actors = string.Join(",", Enumerable.Range(1, 48).Select(i => $$"""{"id":{{i}},"type":"person"}"""));
        Assert.Contains("\"history\":{\"events\":[{\"actors\":[" + actors + "],"
            + "\"causes\":[],\"cell\":[0,0],\"facts\":{\"eligibleCount\":3,"
            + "\"openingStock\":{\"firewood\":288000,\"fish\":0,\"foraged-food\":0,\"grain\":1728000,\"tools\":12},"
            + "\"rejected\":{\"ground\":0,\"no-water\":0,\"no-wood\":0,\"occupied\":0,\"water\":0},"
            + "\"runnerUp\":{\"column\":1,\"floodRiskPpm\":0,\"foodPpm\":600000,\"foundingPpm\":732000,\"geographyPpm\":665000,"
            + "\"groundPpm\":1000000,\"row\":0,\"tradePpm\":0,\"waterPpm\":950000,\"woodDistanceCm\":10000,\"woodPpm\":1000000},"
            + "\"winner\":{\"column\":0,\"floodRiskPpm\":0,\"foodPpm\":600000,\"foundingPpm\":744000,\"geographyPpm\":680000,"
            + "\"groundPpm\":1000000,\"row\":0,\"tradePpm\":0,\"waterPpm\":1000000,\"woodDistanceCm\":20000,\"woodPpm\":1000000}},"
            + "\"id\":1,\"kind\":\"settlement-founded\",\"reason\":\"best-viable-site\","
            + "\"subject\":{\"id\":1,\"type\":\"settlement\"},\"tick\":0}]},\"settlements\":{\"households\":["
            + "{\"days\":[{\"day\":1,\"totals\":" + NoTotals + "}],\"foodGap\":null,\"fuelGap\":null,\"id\":1,\"lossRemainder\":0,\"lots\":[],"
            + "\"months\":[],\"older\":" + NoTotals + ",\"settlementId\":1,"
            + "\"stock\":{\"firewood\":24000,\"fish\":0,\"foraged-food\":0,\"grain\":144000,\"tools\":1}},", text);
        Assert.Contains("\"people\":[{\"ageAtEntryHours\":246168,\"birthplaceId\":null,\"enteredTick\":0,\"fatherId\":null,"
            + "\"healthPpm\":1000000,\"householdId\":1,\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":2,"
            + "\"sex\":\"female\",\"xCm\":5000,\"yCm\":5000},", text);
        Assert.Contains("],\"settlements\":[{\"column\":0,\"foundedTick\":0,\"id\":1,\"row\":0}]},\"terrain\":{", text);
        // P2.2 raised both to 6 and added environment. Nothing in it differs from a full and unclaimed region yet.
        Assert.Contains("\"environment\":{\"days\":[{\"day\":1,\"totals\":" + NoRenewal + "}],\"fields\":[],\"months\":[],\"older\":" + NoRenewal
            + ",\"sites\":[],\"weather\":{\"rainPercent\":108,\"startTick\":0}},\"history\":", text);
        Assert.Contains("\"rulesVersion\":6,", text);
        Assert.Contains("\"schemaVersion\":6,", text);
        Assert.EndsWith(",\"transport\":{\"dispatchTick\":null,\"outcome\":\"pending\",\"walkers\":[],\"wear\":[]}}", text);
    }

    [Fact]
    public void FailureIsEncodedAsDocumented()
    {
        string text = FoundingMaps.Text(FoundingMaps.Founded(FoundingMaps.AllSea));
        Assert.Contains("\"history\":{\"events\":[" + FailureEvent(0) + "]},"
            + "\"settlements\":{\"households\":[],\"people\":[],\"settlements\":[]},\"terrain\":{", text);
        Assert.Contains("\"nextIds\":{\"event\":2},", text);
    }

    [Fact]
    public void OtherEventsHaveEmptyEvidence()
    {
        WorldState world = WithNote(new WorldState(0, TerrainMap.CreateFlat(1, 1)), 1);
        Assert.Contains("\"history\":{\"events\":[{\"actors\":[],\"causes\":[],\"cell\":null,\"facts\":{},\"id\":1,\"kind\":\"note\","
            + "\"reason\":null,\"subject\":null,\"tick\":1}]},"
            + "\"settlements\":{\"households\":[],\"people\":[],\"settlements\":[]}", FoundingMaps.Text(world));
        Assert.Null(world.Founding);
    }

    [Theory]
    [InlineData(FoundingEvents.Founded)]
    [InlineData(FoundingEvents.Failed)]
    [InlineData(SubsistenceEvents.FirstHarvest)]
    [InlineData(SubsistenceEvents.CropFailed)]
    [InlineData(SubsistenceEvents.ShortageStarted)]
    [InlineData(SubsistenceEvents.ShortageEnded)]
    public void SystemsCannotRecordAnEventWithoutItsFacts(string kind)
    {
        var world = new WorldState(0, TerrainMap.CreateFlat(1, 1));
        new WorldSimulation(world, [new RecordingSystem(StepPhase.Commit, "test",
            context => Assert.Throws<ArgumentException>(() => context.Record(kind)))]).Step();
        Assert.Empty(world.Events);
        Assert.Empty(world.NextIds);
        Assert.Null(world.Founding);
    }

    [Fact]
    public void ViewsKeepTheFoundingOfTheirTick()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.SmallRiver);
        var host = new WorldHost(WorldSimulation.CreateStandard(world));
        Assert.True(host.IsPaused);
        IWorldView first = host.Current;
        FoundingView founding = first.Founding!;
        Person[] people = [.. founding.People];
        Household[] households = [.. founding.Households];
        Assert.True(host.TryStep());

        Assert.Equal((0UL, 1UL), (first.Tick, host.Current.Tick));
        Assert.Same(founding, first.Founding);
        Assert.Equal(people, founding.People);
        Assert.Equal(households, founding.Households);
        Assert.Equal((1, 12, 48), (founding.Settlements.Count, founding.Households.Count, founding.People.Count));
        Assert.Equal(world.Events.Single(), host.Current.Founding!.Event);
        Assert.Equal(people, host.Current.Founding.People);

        FoundingView failed = new WorldHost(new WorldSimulation(FoundingMaps.Founded(FoundingMaps.AllSea))).Current.Founding!;
        Assert.Equal("founding-failed", failed.Event.Kind);
        Assert.Equal((0, 0, 0), (failed.Settlements.Count, failed.Households.Count, failed.People.Count));
    }

    [Fact]
    public void OrdinaryWorldsHaveNoFounders()
    {
        foreach (WorldState world in new[]
        {
            WorldState.Generate(42, 16, 16, new TerrainSettings()), WorldFixtures.CreateTinyWorld(),
            new WorldState(42, FoundingMaps.SmallRiver),
        })
        {
            WorldSimulation.CreateStandard(world).Run(24);
            Assert.Null(world.Founding);
            Assert.Null(new WorldHost(WorldSimulation.CreateStandard(world)).Current.Founding);
            Assert.Equal((0, 0, 0, 0), (world.Events.Count, world.Settlements.Length, world.Households.Length, world.People.Length));
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(32, true)] // Fails, with every reason but an occupied cell.
    [InlineData(7, false)]
    [InlineData(42, true)]
    public void SmallRegionsMatchASecondCalculation(ulong seed, bool coast)
    {
        TerrainMap map = TerrainGenerator.Generate(seed, 64, 48, new TerrainSettings(coast));
        FoundingSurvey actual = Survey(map, seed);
        FoundingMaps.AssertSame(FoundingMaps.Expected(seed, map), actual);
        Assert.Equal(64 * 48, actual.EligibleCount + actual.Rejected.Values.Sum());
    }

    /// <summary>A failure on the 3 × 2 sea, as the canonical state writes it.</summary>
    internal static string FailureEvent(ulong tick, ulong id = 1) =>
        "{\"actors\":[],\"causes\":[],\"cell\":null,\"facts\":{\"eligibleCount\":0,"
        + "\"openingStock\":" + NoGoods + ","
        + "\"rejected\":{\"ground\":0,\"no-water\":0,\"no-wood\":0,\"occupied\":0,\"water\":6},"
        + "\"runnerUp\":null,\"winner\":null},\"id\":" + id + ",\"kind\":\"founding-failed\","
        + "\"reason\":\"no-viable-site\",\"subject\":null,\"tick\":" + tick + "}";

    /// <summary>Runs to a tick and records one ordinary event there.</summary>
    internal static WorldState WithNote(WorldState world, ulong tick)
    {
        new WorldSimulation(world, [new RecordingSystem(StepPhase.Commit, "note", context =>
        {
            if (context.Boundary.Tick == tick)
            {
                context.Record("note");
            }
        })]).Run(tick - world.Tick);
        return world;
    }

    private static FoundingFacts Facts(WorldState world) => Assert.IsType<FoundingFacts>(world.Events.Single().Facts);

    private static FoundingSurvey Survey(TerrainMap map, params int[] occupied) =>
        FoundingSurvey.Of(42, map, FoundingMaps.Rules, occupied.ToImmutableHashSet());

    private static FoundingSurvey Survey(TerrainMap map, ulong seed) => FoundingSurvey.Of(seed, map, FoundingMaps.Rules);

    /// <summary>Checks that nobody and nothing was created, then returns the rejections in the order they are tested.</summary>
    private static (int, int, int, int, int) Failure(TerrainMap map)
    {
        WorldState world = FoundingMaps.Founded(map);
        HistoryEvent entry = world.Events.Single();
        Assert.Equal((1UL, 0UL, "founding-failed", "no-viable-site"), (entry.Id, entry.Tick, entry.Kind, entry.Reason));
        Assert.True(entry.Subject.IsAbsent);
        Assert.Equal((0, 0, 0, 0), (world.Settlements.Length, world.Households.Length, world.People.Length, entry.Actors.Length));
        FoundingFacts facts = Facts(world);
        Assert.Equal((0, null, null), (facts.EligibleCount, facts.Winner, facts.RunnerUp));
        Assert.Equal(Stock.Empty, facts.OpeningStock);
        Assert.Equal([("event", 2UL)], world.NextIds.Select(n => (n.Key, n.Value)));
        return FoundingMaps.Counts(Survey(map));
    }
}

/// <summary>The five full-size regions of docs/testing.md. A class of its own, so that it runs beside the others.</summary>
public class FoundingReferenceTests
{
    [Theory]
    [InlineData(0, 244, 219, 20_000, 244, 219, 20_000, 952_512, Biomes.Grass)]
    [InlineData(7, 192, 55, 20_000, 192, 55, 20_000, 856_621, Biomes.Grass)]
    [InlineData(16, 321, 124, 480_000, 198, 479, 20_000, 842_192, Biomes.Grass)]
    [InlineData(42, 263, 259, 0, 263, 259, 0, 878_012, Biomes.Forest)]
    [InlineData(8760, 40, 416, 220_000, 148, 351, 50_000, 884_948, Biomes.Grass)]
    public void CampMatchesTheReferenceSurvey(
        ulong seed, int bestColumn, int bestRow, long bestForestCm, int column, int row, long forestCm, int foundingPpm, string biome)
    {
        TerrainMap map = RegionalMaps.Of(seed);
        SiteMap sites = SiteMap.Of(map);
        // MaxBy keeps the first of equal scores, in row order.
        int best = Enumerable.Range(0, map.Cells.Length).MaxBy(i => FoundingMaps.Site(sites, 512, i).Score.TotalPpm);
        Assert.Equal((bestColumn, bestRow, bestForestCm), (best % 512, best / 512, FoundingMaps.ForestDistances(map, sites)[best]));

        FoundingSurvey survey = FoundingSurvey.Of(seed, map, FoundingMaps.Rules);
        FoundingCandidate camp = survey.Winner!;
        Assert.Equal((column, row, forestCm, foundingPpm), (camp.Column, camp.Row, camp.WoodDistanceCm, camp.FoundingPpm));
        Assert.Equal(biome, map.Cells[row * 512 + column].BiomeKey);
        Assert.Equal(512 * 512, survey.EligibleCount + survey.Rejected.Values.Sum());
        FoundingMaps.AssertSame(FoundingMaps.Expected(seed, map), survey);
    }
}
