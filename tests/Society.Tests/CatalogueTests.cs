using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>The starter catalogue and the rules for refusing one, from docs/phase-2-balance.md.</summary>
public class CatalogueTests
{
    // sha256sum of the starter text with sorted keys and no whitespace, worked out without the loader, and the digest in
    // the document. P2.2 raised the version to 3, so it replaces 43d38135….
    private const string Digest = "6ebe156e4ba217e77ba5b6f5e6465937f45623f6ce317981f3d5321ca3eaffc4";

    private const string Starter = StarterCatalogue.Json;

    [Fact]
    public void EmbeddedDefinitionsAreTheStarterValues()
    {
        Catalogue current = Catalogue.Current;
        Assert.Same(current, Catalogue.Current);
        Assert.Equal(Digest, current.Digest);
        Assert.Equal(Digest, Parse(Starter).Digest);
        Assert.Equal(Digest, CanonicalState.ContentDigest);
        Assert.Equal(3, current.Version);
        Assert.Equal(12, current.Founders.Length);
        Assert.Equal(new FounderAges(28, 30, 7, 2), current.Founders[0]);
        Assert.Equal(new FounderAges(27, 28, 6, 1), current.Founders[11]);
        Assert.Equal(new Stock(24_000, 0, 0, 144_000, 1), current.StockPerHousehold);
        Assert.Equal(FoundingMaps.Rules, current.Site);
        Assert.Equal(new WalkingRules(18, 7, 17, 28_800, 120, 15, 60, 12, 6, 2), current.Walking);
        Assert.Equal(new CropRules(4, 6, 7, 10, 3_000, 400_000, 150_000, 1_800, 15, 120, 90, 18, 72, 110, 500_000), current.Crop);
        Assert.Equal(new RecordRules(90, 24, 3, 30, 30), current.Records);
        Assert.Equal(new WorkRules(7, 2, 3, 40_000, 20_000, 600_000), current.Work);
        NutritionRules food = current.Nutrition;
        Assert.Equal((1_000L, 600L, 1_500L, 2_400L), (food.AdultDailyMilliRations, food.GrainGramsPerRation, food.FishGramsPerRation, food.ForageGramsPerRation));
        Assert.Equal((5, 500, 14, 700), (food.SmallChildUnderYears, food.SmallChildMilliRations, food.OlderChildUnderYears, food.OlderChildMilliRations));
        Assert.Equal((3, 10_000, 3), (food.FreshMeals, food.GrainLossPpmPerMonth, food.SeedReleaseAfterMisses));
        Assert.Equal([3_000L, 1_500, 1_000, 2_000], food.FuelGramsPerPerson);
        Assert.Equal((50, 150), (current.Weather.MinRainPercent, current.Weather.MaxRainPercent));
        Assert.Equal([25, 30, 15, 30], current.Weather.NormalRainPercent);
        Assert.Equal([-80, 0, 80, 0], current.Weather.TemperatureOffsetsDeciC);
        WildRules wild = current.Wild;
        Assert.Equal((90_000L, 450L, 48_000L, 100), (wild.FishGramsPerSeason, wild.FishGramsPerHour, wild.ForageGramsPerSeason, wild.RiverMeanLps));
        Assert.Equal((100_000_000L, 5_000L, 750_000L), (wild.WoodCapacityGrams, wild.WoodGramsPerHour, wild.WoodRegrowthGramsPerSeason));
        Assert.Equal([432L, 528, 720, 720], wild.ForageGramsPerHour);
    }

    [Fact]
    public void LayoutDoesNotChangeTheDigest()
    {
        JsonNode reversed = Reversed(JsonNode.Parse(Starter)!);
        Assert.StartsWith("{\"work\":{\"withoutToolPpm\":600000,\"loadGrams\"", reversed.ToJsonString());
        Assert.Equal(Digest, Parse(reversed.ToJsonString()).Digest);
        Assert.Equal(Digest, Parse(reversed.ToJsonString(new JsonSerializerOptions { WriteIndented = true })).Digest);
    }

    [Fact]
    public void EveryValueChangesTheDigest()
    {
        // Lowering a starter value by one stays within every limit, except for these. A null has no other legal value, or
        // one that the document leaves open. The shares of rain have to keep their sum, so they change below.
        var others = new Dictionary<string, long?>
        {
            ["$.version"] = null, ["$.nutrition.adultDailyMilliRations"] = null, ["$.crop.cutMonth"] = null, ["$.crop.closeMonth"] = null,
            ["$.crop.sowMonth"] = 5, ["$.nutrition.grainGramsPerRation"] = 500, ["$.nutrition.fishGramsPerRation"] = 1_200,
            ["$.nutrition.forageGramsPerRation"] = 2_000, ["$.records.shortageRecoveryDays"] = 31, ["$.founders.stockPerHousehold.fish"] = 1,
            ["$.founders.stockPerHousehold.foraged-food"] = 1, ["$.weather.normalRainPercent[0]"] = null, ["$.weather.normalRainPercent[1]"] = null,
            ["$.weather.normalRainPercent[2]"] = null, ["$.weather.normalRainPercent[3]"] = null,
        };
        string[] paths = [.. Numbers(JsonNode.Parse(Starter)!).Select(n => n.GetPath())];
        Assert.Equal(15 + 12 * 4 + 5 + 15 + 5 + 3 + 1 + 10 + 10 + 11 + 6, paths.Length);
        Assert.Empty(others.Keys.Except(paths));
        var digests = new HashSet<string> { Digest };
        for (int i = 0; i < paths.Length; i++)
        {
            JsonNode root = JsonNode.Parse(Starter)!;
            JsonValue number = Numbers(root).ElementAt(i);
            if (others.TryGetValue(paths[i], out long? other) && other is null)
            {
                continue;
            }

            number.ReplaceWith(other ?? number.GetValue<long>() - 1);
            Assert.True(digests.Add(Parse(root.ToJsonString()).Digest), $"{paths[i]} did not change the digest.");
        }

        Assert.True(digests.Add(StarterCatalogue.With(("weather.normalRainPercent", "[24, 31, 15, 30]")).Digest));
        Assert.True(digests.Add(StarterCatalogue.With(("weather.normalRainPercent", "[25, 30, 14, 31]")).Digest));
    }

    [Fact]
    public void EveryFieldIsRequiredAndNoOtherIsAllowed()
    {
        string[] paths = [.. Fields(JsonNode.Parse(Starter)!).Select(f => f.Owner.GetPath() + "." + f.Key)];
        Assert.Equal(10 + 15 + 2 + 5 + 12 + 5 + 3 + 10 + 4 + 8 + 6, paths.Length);
        for (int i = 0; i < paths.Length; i++)
        {
            JsonNode missing = JsonNode.Parse(Starter)!;
            var (owner, key) = Fields(missing).ElementAt(i);
            owner.Remove(key);
            Refused(missing.ToJsonString(), "without " + paths[i]);

            JsonNode extra = JsonNode.Parse(Starter)!;
            Fields(extra).ElementAt(i).Owner.Add("zoo", 1);
            Refused(extra.ToJsonString(), "with an extra field beside " + paths[i]);

            foreach (JsonNode? wrong in new JsonNode?[] { null, "1", true, 1.5, new JsonObject(), new JsonArray() })
            {
                JsonNode mistyped = JsonNode.Parse(Starter)!;
                (owner, key) = Fields(mistyped).ElementAt(i);
                owner[key] = wrong?.DeepClone();
                Refused(mistyped.ToJsonString(), $"with {wrong?.ToJsonString() ?? "null"} at {paths[i]}");
            }
        }
    }

    [Theory]
    [InlineData("\"version\": 3", "\"version\": 3, \"version\": 3")]
    [InlineData("\"tools\": 1", "\"tools\": 1, \"tools\": 1")]
    [InlineData("\"woodReachCm\": 200000,", "\"woodReachCm\": 200000, \"woodReachCm\": 200000,")]
    [InlineData("\"site\": {", "\"site\": {}, \"site\": {")]
    [InlineData("\"agesYears\": [", "\"agesYears\": [], \"agesYears\": [")]
    public void RepeatedFieldsAreRefused(string find, string replace) => Refused(Edited(find, replace));

    [Theory]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 2, 1]")]
    [InlineData("[28, 30, 7, 2]", "28")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, \"7\", 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7.5, 2]")]
    [InlineData("\"grain\": 144000", "\"grain\": 9223372036854775808")]
    [InlineData("\"version\": 3,", "\"version\": 3}{")]
    [InlineData("\"version\": 3", "\"version\": ")]
    public void BadShapesAreRefused(string find, string replace) => Refused(Edited(find, replace));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void OtherDocumentsAreRefused(string json) => Refused(json);

    // Each pair of rows is one limit: the last accepted value, then the first refused one. Household 1 has persons
    // 1 to 4, whose birthdays fall 37, 74, 111 and 148 days into the year. Household 3 has 333, 5, 42 and 79.
    [Theory]
    [InlineData("\"version\": 3", "\"version\": 3", "\"version\": 2")]
    [InlineData("\"version\": 3", "\"version\": 3", "\"version\": 4")]
    [InlineData("\"woodFullCreditCm\": 50000", "\"woodFullCreditCm\": 0", "\"woodFullCreditCm\": -1")]
    [InlineData("\"woodFullCreditCm\": 50000", "\"woodFullCreditCm\": 199999", "\"woodFullCreditCm\": 200000")]
    [InlineData("\"woodReachCm\": 200000", "\"woodReachCm\": 50001", "\"woodReachCm\": 50000")]
    [InlineData("\"woodWeightPercent\": 20", "\"woodWeightPercent\": 0", "\"woodWeightPercent\": -1")]
    [InlineData("\"woodWeightPercent\": 20", "\"woodWeightPercent\": 100", "\"woodWeightPercent\": 101")]
    [InlineData("\"firewood\": 24000", "\"firewood\": 0", "\"firewood\": -1")]
    [InlineData("\"grain\": 144000", "\"grain\": 0", "\"grain\": -1")]
    [InlineData("\"tools\": 1", "\"tools\": 0", "\"tools\": -1")]
    [InlineData("\"fish\": 0", "\"fish\": 1", "\"fish\": -1")]
    [InlineData("\"foraged-food\": 0", "\"foraged-food\": 1", "\"foraged-food\": -1")]
    [InlineData("[35, 37, 13, 6]", "[18, 37, 1, 0]", "[17, 37, 1, 0]")]
    [InlineData("[28, 30, 7, 2]", "[28, 18, 1, 0]", "[28, 17, 1, 0]")]
    [InlineData("[28, 30, 7, 2]", "[80, 30, 7, 2]", "[81, 30, 7, 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 80, 7, 2]", "[28, 81, 7, 2]")]
    [InlineData("[38, 36, 15, 9]", "[38, 36, 15, 9]", "[38, 36, 16, 9]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 0]", "[28, 30, 7, -1]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 6]", "[28, 30, 6, 7]")]
    [InlineData("[28, 30, 7, 2]", "[24, 30, 7, 2]", "[23, 30, 7, 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 24, 7, 2]", "[28, 23, 7, 2]")]
    // The day, budget and departures have to fit each other, and so do the three wear levels.
    [InlineData("\"adultYears\": 18", "\"adultYears\": 1", "\"adultYears\": 0")]
    [InlineData("\"startHour\": 7", "\"startHour\": 9", "\"startHour\": 10")]
    [InlineData("\"startHour\": 7", "\"startHour\": 1", "\"startHour\": 0")]
    [InlineData("\"endHour\": 17", "\"endHour\": 15", "\"endHour\": 14")]
    [InlineData("\"endHour\": 17", "\"endHour\": 24", "\"endHour\": 25")]
    [InlineData("\"dailySeconds\": 28800", "\"dailySeconds\": 36000", "\"dailySeconds\": 36001")]
    [InlineData("\"dailySeconds\": 28800", "\"dailySeconds\": 1", "\"dailySeconds\": 0")]
    [InlineData("\"fordSeconds\": 120", "\"fordSeconds\": 0", "\"fordSeconds\": -1")]
    [InlineData("\"pathDiscountPercent\": 15", "\"pathDiscountPercent\": 99", "\"pathDiscountPercent\": 100")]
    [InlineData("\"pathDiscountPercent\": 15", "\"pathDiscountPercent\": 0", "\"pathDiscountPercent\": -1")]
    [InlineData("\"wearCap\": 60", "\"wearCap\": 12", "\"wearCap\": 11")]
    [InlineData("\"pathStartsAt\": 12", "\"pathStartsAt\": 60", "\"pathStartsAt\": 61")]
    [InlineData("\"pathStartsAt\": 12", "\"pathStartsAt\": 6", "\"pathStartsAt\": 5")]
    [InlineData("\"pathEndsBelow\": 6", "\"pathEndsBelow\": 12", "\"pathEndsBelow\": 13")]
    [InlineData("\"pathEndsBelow\": 6", "\"pathEndsBelow\": 1", "\"pathEndsBelow\": 0")]
    [InlineData("\"nightlyDecay\": 2", "\"nightlyDecay\": 1", "\"nightlyDecay\": 0")]
    // Her birthday offset gives the mother of household 3 the last days of the sixteenth year.
    [InlineData("[35, 37, 13, 6]", "[29, 37, 13, 6]", "[28, 37, 13, 6]")]
    // P2.2. Crop months, areas and soil.
    [InlineData("\"sowMonth\": 4", "\"sowMonth\": 5", "\"sowMonth\": 6")]
    [InlineData("\"sowMonth\": 4", "\"sowMonth\": 4", "\"sowMonth\": 3")]
    [InlineData("\"tendMonth\": 6", "\"tendMonth\": 5", "\"tendMonth\": 4")]
    [InlineData("\"tendMonth\": 6", "\"tendMonth\": 6", "\"tendMonth\": 7")]
    [InlineData("\"cutMonth\": 7", "\"cutMonth\": 7", "\"cutMonth\": 6")]
    [InlineData("\"cutMonth\": 7", "\"cutMonth\": 7", "\"cutMonth\": 10")]
    [InlineData("\"closeMonth\": 10", "\"closeMonth\": 10", "\"closeMonth\": 9")]
    [InlineData("\"closeMonth\": 10", "\"closeMonth\": 10", "\"closeMonth\": 13")]
    [InlineData("\"maxAreaM2\": 3000", "\"maxAreaM2\": 10000", "\"maxAreaM2\": 10001")]
    [InlineData("\"maxAreaM2\": 3000", "\"maxAreaM2\": 1", "\"maxAreaM2\": 0")]
    [InlineData("\"minFertilityPpm\": 400000", "\"minFertilityPpm\": 1000000", "\"minFertilityPpm\": 1000001")]
    [InlineData("\"minFertilityPpm\": 400000", "\"minFertilityPpm\": 0", "\"minFertilityPpm\": -1")]
    [InlineData("\"maxSlopeExclusivePpm\": 150000", "\"maxSlopeExclusivePpm\": 1000000", "\"maxSlopeExclusivePpm\": 1000001")]
    [InlineData("\"untendedPpm\": 500000", "\"untendedPpm\": 1000000", "\"untendedPpm\": 1000001")]
    [InlineData("\"untendedPpm\": 500000", "\"untendedPpm\": 0", "\"untendedPpm\": -1")]
    [InlineData("\"preferredWalkSeconds\": 1800", "\"preferredWalkSeconds\": 1", "\"preferredWalkSeconds\": 0")]
    [InlineData("\"maxRainCreditPercent\": 110", "\"maxRainCreditPercent\": 100", "\"maxRainCreditPercent\": 99")]
    [InlineData("\"maxRainCreditPercent\": 110", "\"maxRainCreditPercent\": 150", "\"maxRainCreditPercent\": 151")]
    [InlineData("\"seedGramsPerM2\": 15", "\"seedGramsPerM2\": 1", "\"seedGramsPerM2\": 0")]
    [InlineData("\"normalGramsPerM2\": 120", "\"normalGramsPerM2\": 1", "\"normalGramsPerM2\": 0")]
    [InlineData("\"normalGramsPerM2\": 120", "\"normalGramsPerM2\": 121", "\"normalGramsPerM2\": 9223372036854775807")]
    [InlineData("\"sowSecondsPerM2\": 90", "\"sowSecondsPerM2\": 1", "\"sowSecondsPerM2\": 0")]
    [InlineData("\"tendSecondsPerM2\": 18", "\"tendSecondsPerM2\": 1", "\"tendSecondsPerM2\": 0")]
    [InlineData("\"cutSecondsPerM2\": 72", "\"cutSecondsPerM2\": 1", "\"cutSecondsPerM2\": 0")]
    // Meals. Every food has to divide the 12,000 parts of a ration, and needs rise with age.
    [InlineData("\"adultDailyMilliRations\": 1000", "\"adultDailyMilliRations\": 1000", "\"adultDailyMilliRations\": 999")]
    [InlineData("\"adultDailyMilliRations\": 1000", "\"adultDailyMilliRations\": 1000", "\"adultDailyMilliRations\": 1001")]
    [InlineData("\"grainGramsPerRation\": 600", "\"grainGramsPerRation\": 12000", "\"grainGramsPerRation\": 601")]
    [InlineData("\"grainGramsPerRation\": 600", "\"grainGramsPerRation\": 500", "\"grainGramsPerRation\": 0")]
    [InlineData("\"fishGramsPerRation\": 1500", "\"fishGramsPerRation\": 1200", "\"fishGramsPerRation\": 1400")]
    [InlineData("\"forageGramsPerRation\": 2400", "\"forageGramsPerRation\": 3000", "\"forageGramsPerRation\": 24000")]
    [InlineData("\"smallChildUnderYears\": 5", "\"smallChildUnderYears\": 13", "\"smallChildUnderYears\": 14")]
    [InlineData("\"smallChildMilliRations\": 500", "\"smallChildMilliRations\": 1", "\"smallChildMilliRations\": 0")]
    [InlineData("\"smallChildMilliRations\": 500", "\"smallChildMilliRations\": 699", "\"smallChildMilliRations\": 701")]
    [InlineData("\"olderChildMilliRations\": 700", "\"olderChildMilliRations\": 999", "\"olderChildMilliRations\": 1001")]
    [InlineData("\"grainLossPpmPerMonth\": 10000", "\"grainLossPpmPerMonth\": 0", "\"grainLossPpmPerMonth\": -1")]
    [InlineData("\"grainLossPpmPerMonth\": 10000", "\"grainLossPpmPerMonth\": 1000000", "\"grainLossPpmPerMonth\": 1000001")]
    [InlineData("\"fuelGramsPerPerson\": [3000,", "\"fuelGramsPerPerson\": [1,", "\"fuelGramsPerPerson\": [0,")]
    [InlineData("\"fuelGramsPerPerson\": [3000,", "\"fuelGramsPerPerson\": [3001,", "\"fuelGramsPerPerson\": [3000, 3000,")]
    [InlineData("\"fuelGramsPerPerson\": [3000,", "\"fuelGramsPerPerson\": [3001,", "\"fuelGramsPerPerson\": [")]
    [InlineData("\"seedReleaseAfterMisses\": 3", "\"seedReleaseAfterMisses\": 1", "\"seedReleaseAfterMisses\": 0")]
    [InlineData("\"seedReleaseAfterMisses\": 3", "\"seedReleaseAfterMisses\": 90", "\"seedReleaseAfterMisses\": 91")]
    // Fresh food must last at least as long as the buffer that sends people for it.
    [InlineData("\"freshMeals\": 3", "\"freshMeals\": 2", "\"freshMeals\": 1")]
    [InlineData("\"freshBufferDays\": 2", "\"freshBufferDays\": 3", "\"freshBufferDays\": 4")]
    // Shortage days nest: start, window, recovery, kept days.
    [InlineData("\"shortageStartDays\": 3", "\"shortageStartDays\": 30", "\"shortageStartDays\": 31")]
    [InlineData("\"shortageStartDays\": 3", "\"shortageStartDays\": 1", "\"shortageStartDays\": 0")]
    [InlineData("\"shortageWindowDays\": 30", "\"shortageWindowDays\": 3", "\"shortageWindowDays\": 2")]
    [InlineData("\"shortageWindowDays\": 30", "\"shortageWindowDays\": 30", "\"shortageWindowDays\": 31")]
    [InlineData("\"shortageRecoveryDays\": 30", "\"shortageRecoveryDays\": 90", "\"shortageRecoveryDays\": 91")]
    [InlineData("\"days\": 90", "\"days\": 30", "\"days\": 29")]
    [InlineData("\"months\": 24", "\"months\": 1", "\"months\": 0")]
    // Rain shares total 100, and the limits hold normal rain between them. Temperatures may have either sign.
    [InlineData("[25, 30, 15, 30]", "[0, 30, 40, 30]", "[25, 30, 15, 31]")]
    [InlineData("[25, 30, 15, 30]", "[24, 31, 15, 30]", "[25, 30, 45]")]
    [InlineData("[25, 30, 15, 30]", "[24, 31, 15, 30]", "[-5, 60, 15, 30]")]
    [InlineData("\"minRainPercent\": 50", "\"minRainPercent\": 100", "\"minRainPercent\": 101")]
    [InlineData("\"maxRainPercent\": 150", "\"maxRainPercent\": 110", "\"maxRainPercent\": 99")]
    [InlineData("[-80, 0, 80, 0]", "[80, -1, -80, 1]", "[-80, 0, 80]")]
    // Land and work.
    [InlineData("\"fishGramsPerHour\": 450", "\"fishGramsPerHour\": 1", "\"fishGramsPerHour\": 0")]
    [InlineData("\"fishGramsPerHour\": 450", "\"fishGramsPerHour\": 451", "\"fishGramsPerHour\": 9223372036854775807")]
    [InlineData("\"fishGramsPerSeason\": 90000", "\"fishGramsPerSeason\": 1", "\"fishGramsPerSeason\": 0")]
    [InlineData("[432, 528, 720, 720]", "[1, 1, 1, 1]", "[432, 528, 720, 0]")]
    [InlineData("\"forageGramsPerSeason\": 48000", "\"forageGramsPerSeason\": 1", "\"forageGramsPerSeason\": 0")]
    [InlineData("\"woodCapacityGrams\": 100000000", "\"woodCapacityGrams\": 1", "\"woodCapacityGrams\": 0")]
    [InlineData("\"woodGramsPerHour\": 5000", "\"woodGramsPerHour\": 1", "\"woodGramsPerHour\": 0")]
    [InlineData("\"woodRegrowthGramsPerSeason\": 750000", "\"woodRegrowthGramsPerSeason\": 0", "\"woodRegrowthGramsPerSeason\": -1")]
    [InlineData("\"haulGramsPerHour\": 40000", "\"haulGramsPerHour\": 1", "\"haulGramsPerHour\": 0")]
    [InlineData("\"haulGramsPerHour\": 40000", "\"haulGramsPerHour\": 40001", "\"haulGramsPerHour\": 9223372036854775807")]
    [InlineData("\"loadGrams\": 20000", "\"loadGrams\": 15", "\"loadGrams\": 14")]
    [InlineData("\"withoutToolPpm\": 600000", "\"withoutToolPpm\": 1", "\"withoutToolPpm\": 0")]
    [InlineData("\"withoutToolPpm\": 600000", "\"withoutToolPpm\": 1000000", "\"withoutToolPpm\": 1000001")]
    public void LimitsAreInclusive(string find, string accepted, string refused)
    {
        Assert.Equal(64, Parse(Edited(find, accepted)).Digest.Length);
        Refused(Edited(find, refused));
    }

    [Theory]
    [InlineData("surveySeconds")]
    [InlineData("surveyWalkers")]
    [InlineData("departureGapHours")]
    public void TheOldSurveyControlsAreRefused(string key) => Refused(Edited("\"wearCap\": 60", $"\"{key}\": 1, \"wearCap\": 60"));

    [Fact]
    public void OpeningStockMustFitItsTotal() =>
        // Twelve households overflow a 64-bit total from this gram on.
        Refused(Edited("\"grain\": 144000", "\"grain\": 768614336404564651"));

    [Fact]
    public void AtLeastOneHouseholdIsRequired()
    {
        Assert.Single(StarterCatalogue.OneHousehold().Founders);
        Assert.Throws<FormatException>(() => StarterCatalogue.With(("founders.agesYears", "[]")));
    }

    internal static Catalogue Parse(string json) => Catalogue.Parse(Encoding.UTF8.GetBytes(json));

    internal static string Edited(string find, string replace)
    {
        Assert.Equal(2, Starter.Split(find).Length);
        return Starter.Replace(find, replace);
    }

    private static void Refused(string json, string what = "")
    {
        Exception? error = Record.Exception(() => Parse(json));
        Assert.True(error is FormatException, $"Expected a FormatException {what} but got {error?.GetType().Name ?? "a catalogue"}: {json}");
    }

    private static IEnumerable<(JsonObject Owner, string Key)> Fields(JsonNode node) => node is not JsonObject owner ? []
        : owner.ToArray().SelectMany(f => Fields(f.Value!).Prepend((owner, f.Key)));

    private static IEnumerable<JsonValue> Numbers(JsonNode node) => node switch
    {
        JsonObject fields => fields.SelectMany(f => Numbers(f.Value!)),
        JsonArray items => items.SelectMany(i => Numbers(i!)),
        _ => [(JsonValue)node],
    };

    private static JsonNode Reversed(JsonNode node) => node is not JsonObject fields ? node.DeepClone()
        : new JsonObject(fields.Reverse().Select(f => KeyValuePair.Create<string, JsonNode?>(f.Key, Reversed(f.Value!))));
}
