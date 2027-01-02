using System.Text;
using System.Text.Json.Nodes;
using Society.Simulation;

/// <summary>
/// The P2.2 catalogue, copied from docs/phase-2-balance.md and not from the data file, so that a changed data file is
/// noticed. Smaller fixtures change single values of it and have a digest of their own.
/// </summary>
internal static class StarterCatalogue
{
    public const string Json = """
        {
          "crop": {
            "closeMonth": 10,
            "cutMonth": 7,
            "cutSecondsPerM2": 72,
            "maxAreaM2": 3000,
            "maxRainCreditPercent": 110,
            "maxSlopeExclusivePpm": 150000,
            "minFertilityPpm": 400000,
            "normalGramsPerM2": 120,
            "preferredWalkSeconds": 1800,
            "seedGramsPerM2": 15,
            "sowMonth": 4,
            "sowSecondsPerM2": 90,
            "tendMonth": 6,
            "tendSecondsPerM2": 18,
            "untendedPpm": 500000
          },
          "founders": {
            "agesYears": [
              [28, 30, 7, 2],
              [32, 31, 10, 4],
              [35, 37, 13, 6],
              [26, 29, 5, 1],
              [38, 36, 15, 9],
              [31, 33, 8, 3],
              [34, 35, 12, 7],
              [29, 27, 6, 2],
              [36, 40, 14, 8],
              [30, 32, 9, 5],
              [33, 34, 11, 4],
              [27, 28, 6, 1]
            ],
            "stockPerHousehold": {
              "firewood": 24000,
              "fish": 0,
              "foraged-food": 0,
              "grain": 144000,
              "tools": 1
            }
          },
          "nutrition": {
            "adultDailyMilliRations": 1000,
            "fishGramsPerRation": 1500,
            "forageGramsPerRation": 2400,
            "freshMeals": 3,
            "fuelGramsPerPerson": [3000, 1500, 1000, 2000],
            "grainGramsPerRation": 600,
            "grainLossPpmPerMonth": 10000,
            "olderChildMilliRations": 700,
            "olderChildUnderYears": 14,
            "seedReleaseAfterMisses": 3,
            "smallChildMilliRations": 500,
            "smallChildUnderYears": 5
          },
          "records": {
            "days": 90,
            "months": 24,
            "shortageRecoveryDays": 30,
            "shortageStartDays": 3,
            "shortageWindowDays": 30
          },
          "site": {
            "woodFullCreditCm": 50000,
            "woodReachCm": 200000,
            "woodWeightPercent": 20
          },
          "version": 3,
          "walking": {
            "adultYears": 18,
            "dailySeconds": 28800,
            "endHour": 17,
            "fordSeconds": 120,
            "nightlyDecay": 2,
            "pathDiscountPercent": 15,
            "pathEndsBelow": 6,
            "pathStartsAt": 12,
            "startHour": 7,
            "wearCap": 60
          },
          "weather": {
            "maxRainPercent": 150,
            "minRainPercent": 50,
            "normalRainPercent": [25, 30, 15, 30],
            "temperatureOffsetsDeciC": [-80, 0, 80, 0]
          },
          "wild": {
            "fishGramsPerHour": 450,
            "fishGramsPerSeason": 90000,
            "forageGramsPerHour": [432, 528, 720, 720],
            "forageGramsPerSeason": 48000,
            "riverMeanLps": 100,
            "woodCapacityGrams": 100000000,
            "woodGramsPerHour": 5000,
            "woodRegrowthGramsPerSeason": 750000
          },
          "work": {
            "foodBufferDays": 7,
            "freshBufferDays": 2,
            "fuelBufferDays": 3,
            "haulGramsPerHour": 40000,
            "loadGrams": 20000,
            "withoutToolPpm": 600000
          }
        }
        """;

    /// <param name="edits">A path such as wild.fishGramsPerHour, and the JSON to put there.</param>
    public static Catalogue With(params (string Path, string Value)[] edits)
    {
        JsonNode root = JsonNode.Parse(Json)!;
        foreach (var (path, value) in edits)
        {
            string[] keys = path.Split('.');
            JsonNode owner = keys[..^1].Aggregate(root, (node, key) => node[key]!);
            _ = owner[keys[^1]] ?? throw new ArgumentException($"The catalogue has no {path}.");
            owner[keys[^1]] = JsonNode.Parse(value);
        }

        return Catalogue.Parse(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    /// <summary>Only the first household of the roster: two adults, and children of seven and two.</summary>
    public static Catalogue OneHousehold(params (string Path, string Value)[] edits) =>
        With([("founders.agesYears", "[[28, 30, 7, 2]]"), .. edits]);
}
