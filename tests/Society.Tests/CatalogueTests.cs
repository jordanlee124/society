using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>The starter catalogue and the rules for refusing one, from docs/phase-2-balance.md.</summary>
public class CatalogueTests
{
    private const string Digest = "7354e46cee4f7b92920ec22248e3ad747d2633e9678c92ba45b24b2faa01fbda";

    // Copied from the document, so that a changed data file is noticed here.
    internal const string Starter = """
        {
          "founders": {
            "agesYears": [
              [28, 30, 7, 2], [32, 31, 10, 4], [35, 37, 13, 6],
              [26, 29, 5, 1], [38, 36, 15, 9], [31, 33, 8, 3],
              [34, 35, 12, 7], [29, 27, 6, 2], [36, 40, 14, 8],
              [30, 32, 9, 5], [33, 34, 11, 4], [27, 28, 6, 1]
            ],
            "stockPerHousehold": {
              "firewood": 24000,
              "grain": 72000,
              "tools": 1
            }
          },
          "nutrition": {
            "adultDailyMilliRations": 1000,
            "grainGramsPerRation": 600
          },
          "site": {
            "woodFullCreditCm": 50000,
            "woodReachCm": 200000,
            "woodWeightPercent": 20
          },
          "version": 1
        }
        """;

    [Fact]
    public void EmbeddedDefinitionsAreTheStarterValues()
    {
        Catalogue current = Catalogue.Current;
        Assert.Same(current, Catalogue.Current);
        Assert.Equal(Digest, current.Digest);
        Assert.Equal(Digest, Parse(Starter).Digest);
        Assert.Equal(Digest, CanonicalState.ContentDigest);
        Assert.Equal(1, current.Version);
        Assert.Equal(12, current.Founders.Length);
        Assert.Equal(new FounderAges(28, 30, 7, 2), current.Founders[0]);
        Assert.Equal(new FounderAges(27, 28, 6, 1), current.Founders[11]);
        Assert.Equal([("firewood", 24_000L), ("grain", 72_000L), ("tools", 1L)], current.StockPerHousehold.Select(s => (s.Key, s.Value)));
        Assert.Equal((1_000L, 600L), (current.AdultDailyMilliRations, current.GrainGramsPerRation));
        Assert.Equal(FoundingMaps.Rules, current.Site);
    }

    [Fact]
    public void LayoutDoesNotChangeTheDigest()
    {
        JsonNode reversed = Reversed(JsonNode.Parse(Starter)!);
        Assert.StartsWith("{\"version\":1,\"site\":{\"woodWeightPercent\"", reversed.ToJsonString());
        Assert.Equal(Digest, Parse(reversed.ToJsonString()).Digest);
        Assert.Equal(Digest, Parse(reversed.ToJsonString(new JsonSerializerOptions { WriteIndented = true })).Digest);
    }

    [Fact]
    public void EveryValueChangesTheDigest()
    {
        // Lowering any single starter value by one stays within every limit. The version is fixed.
        int count = Numbers(JsonNode.Parse(Starter)!).Count(n => n.GetPath() != "$.version");
        Assert.Equal(12 * 4 + 3 + 2 + 3, count);
        var digests = new HashSet<string> { Digest };
        for (int i = 0; i < count; i++)
        {
            JsonNode root = JsonNode.Parse(Starter)!;
            JsonValue number = Numbers(root).Where(n => n.GetPath() != "$.version").ElementAt(i);
            number.ReplaceWith(number.GetValue<long>() - 1);
            Assert.True(digests.Add(Parse(root.ToJsonString()).Digest), $"Value {i} did not change the digest.");
        }
    }

    [Fact]
    public void EveryFieldIsRequiredAndNoOtherIsAllowed()
    {
        string[] paths = [.. Fields(JsonNode.Parse(Starter)!).Select(f => f.Owner.GetPath() + "." + f.Key)];
        Assert.Equal(14, paths.Length);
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
    [InlineData("\"version\": 1", "\"version\": 1, \"version\": 1")]
    [InlineData("\"tools\": 1", "\"tools\": 1, \"tools\": 1")]
    [InlineData("\"woodReachCm\": 200000,", "\"woodReachCm\": 200000, \"woodReachCm\": 200000,")]
    [InlineData("\"grainGramsPerRation\": 600", "\"grainGramsPerRation\": 600, \"\\u0067rainGramsPerRation\": 600")]
    [InlineData("\"site\": {", "\"site\": {}, \"site\": {")]
    [InlineData("\"agesYears\": [", "\"agesYears\": [], \"agesYears\": [")]
    public void RepeatedFieldsAreRefused(string find, string replace) => Refused(Edited(find, replace));

    [Theory]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 2, 1]")]
    [InlineData("[28, 30, 7, 2]", "28")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, \"7\", 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7.5, 2]")]
    [InlineData("\"grain\": 72000", "\"grain\": 9223372036854775808")]
    [InlineData("\"version\": 1", "\"version\": 1}{")]
    [InlineData("\"version\": 1", "\"version\": ")]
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
    [InlineData("\"version\": 1", "\"version\": 1", "\"version\": 0")]
    [InlineData("\"version\": 1", "\"version\": 1", "\"version\": 2")]
    [InlineData("\"adultDailyMilliRations\": 1000", "\"adultDailyMilliRations\": 1", "\"adultDailyMilliRations\": 0")]
    [InlineData("\"grainGramsPerRation\": 600", "\"grainGramsPerRation\": 1", "\"grainGramsPerRation\": 0")]
    [InlineData("\"woodFullCreditCm\": 50000", "\"woodFullCreditCm\": 0", "\"woodFullCreditCm\": -1")]
    [InlineData("\"woodFullCreditCm\": 50000", "\"woodFullCreditCm\": 199999", "\"woodFullCreditCm\": 200000")]
    [InlineData("\"woodReachCm\": 200000", "\"woodReachCm\": 50001", "\"woodReachCm\": 50000")]
    [InlineData("\"woodWeightPercent\": 20", "\"woodWeightPercent\": 0", "\"woodWeightPercent\": -1")]
    [InlineData("\"woodWeightPercent\": 20", "\"woodWeightPercent\": 100", "\"woodWeightPercent\": 101")]
    [InlineData("\"firewood\": 24000", "\"firewood\": 0", "\"firewood\": -1")]
    [InlineData("\"grain\": 72000", "\"grain\": 0", "\"grain\": -1")]
    [InlineData("\"tools\": 1", "\"tools\": 0", "\"tools\": -1")]
    // Twelve households overflow a 64-bit total from one gram more.
    [InlineData("\"grain\": 72000", "\"grain\": 768614336404564650", "\"grain\": 768614336404564651")]
    [InlineData("[35, 37, 13, 6]", "[18, 37, 1, 0]", "[17, 37, 1, 0]")]
    [InlineData("[28, 30, 7, 2]", "[28, 18, 1, 0]", "[28, 17, 1, 0]")]
    [InlineData("[28, 30, 7, 2]", "[80, 30, 7, 2]", "[81, 30, 7, 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 80, 7, 2]", "[28, 81, 7, 2]")]
    [InlineData("[38, 36, 15, 9]", "[38, 36, 15, 9]", "[38, 36, 16, 9]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 0]", "[28, 30, 7, -1]")]
    [InlineData("[28, 30, 7, 2]", "[28, 30, 7, 6]", "[28, 30, 6, 7]")]
    [InlineData("[28, 30, 7, 2]", "[24, 30, 7, 2]", "[23, 30, 7, 2]")]
    [InlineData("[28, 30, 7, 2]", "[28, 24, 7, 2]", "[28, 23, 7, 2]")]
    // Her birthday offset gives the mother of household 3 the last days of the sixteenth year.
    [InlineData("[35, 37, 13, 6]", "[29, 37, 13, 6]", "[28, 37, 13, 6]")]
    public void LimitsAreInclusive(string find, string accepted, string refused)
    {
        Assert.Equal(64, Parse(Edited(find, accepted)).Digest.Length);
        Refused(Edited(find, refused));
    }

    [Fact]
    public void AtLeastOneHouseholdIsRequired()
    {
        int start = Starter.IndexOf('[') + 1;
        int end = Starter.LastIndexOf(']');
        Assert.Single(Parse(Starter[..start] + "[28, 30, 7, 2]" + Starter[end..]).Founders);
        Refused(Starter[..start] + Starter[end..]);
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
