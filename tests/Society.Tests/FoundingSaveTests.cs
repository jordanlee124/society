using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Saving, loading and refusing founded worlds within one process.</summary>
public class FoundingSaveTests
{
    private const string MiddleCandidate = "{\"column\":1,\"floodRiskPpm\":0,\"foodPpm\":600000,\"foundingPpm\":732000,"
        + "\"geographyPpm\":665000,\"groundPpm\":1000000,\"row\":0,\"tradePpm\":0,\"waterPpm\":950000,\"woodDistanceCm\":10000,\"woodPpm\":1000000}";
    private const string Grass = "[100,120,800,600000,\"grass\"]";
    private const string FirstCell = "\"cells\":[" + Grass + ",";
    private const string EndOfEvents = "]},\"settlements\":{";
    private const string NoRecords = "{\"households\":[],\"people\":[],\"settlements\":[]}";
    private const string OneSettlement = "{\"households\":[],\"people\":[],\"settlements\":[{\"column\":0,\"foundedTick\":0,\"id\":1,\"row\":0}]}";

    [Theory]
    [InlineData("river", 0)]
    [InlineData("river", 23)]
    [InlineData("lone", 0)]
    [InlineData("sea", 0)]
    [InlineData("sea", 23)]
    public void LoadedWorldContinuesLikeTheOriginal(string name, ulong savedTick)
    {
        WorldState control = World(name);
        WorldSimulation.CreateStandard(control).Run(savedTick);
        WorldState loaded = SaveFiles.RoundTrip(control);

        Assert.Equal(FoundingMaps.Text(control), FoundingMaps.Text(loaded));
        Assert.Equal(["core", "history", "settlements", "terrain", "transport"], CanonicalState.Digest(loaded).Subsystems.Select(s => s.Key));
        Assert.Equal(control.People, loaded.People);
        Assert.NotNull(loaded.Founding);

        WorldSimulation.CreateStandard(control).Run(168 - savedTick);
        WorldSimulation.CreateStandard(loaded).Run(168 - savedTick);
        Assert.Equal(FoundingMaps.Text(control), FoundingMaps.Text(loaded));
        Assert.Equal(0UL, Assert.Single(loaded.Events).Tick);
    }

    [Fact]
    public void TerrainOnlyWorldsLoadWithoutFounders()
    {
        foreach (WorldState world in new[] { World("plain"), SaveFiles.BusyWorld(), WorldFixtures.CreateTinyWorld() })
        {
            WorldState loaded = SaveFiles.RoundTrip(world);
            Assert.Null(loaded.Founding);
            Assert.Empty(loaded.People);
            Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(loaded));
        }
    }

    [Fact]
    public void LaterStockPositionAndHealthAreKeptBesideTheOpeningFacts()
    {
        // Since P2.4 a saved position must follow from the walk, so person 1 moves by surveying the forest at tick 8.
        WorldState loaded = SaveFiles.Load(Edited(FoundingMaps.Text(FoundingMaps.Founded(FoundingMaps.SmallRiver, ticks: 8)),
            "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000,\"grain\":72000,\"tools\":1}",
            "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":0,\"grain\":71999,\"tools\":2}",
            "\"healthPpm\":1000000,\"householdId\":1,\"id\":4", "\"healthPpm\":0,\"householdId\":1,\"id\":4"));

        Assert.Equal([0L, 71_999, 2], loaded.Households[0].Stock.Values);
        Assert.Equal((25_000L, 5_000L), (loaded.People[0].XCm, loaded.People[0].YCm));
        Assert.Equal((5_000L, 5_000L), (loaded.People[2].XCm, loaded.People[2].YCm));
        Assert.Equal(0, loaded.People[3].HealthPpm);
        Assert.Equal([288_000L, 864_000, 12], loaded.Founding!.Event.Facts!.OpeningStock.Values);
        Assert.Equal([264_000L, 863_999, 13], WorldState.TotalStock(loaded.Households).Values);
    }

    [Fact]
    public void LaterTerrainDoesNotMoveTheCamp()
    {
        WorldState world = World("river");
        string chosen = Events(FoundingMaps.Text(world));
        new WorldSimulation(world, [new RecordingSystem(StepPhase.Commit, "dry", context => context.ReplaceTerrain(
            FoundingMaps.Row(0, 0, FoundingMaps.Rock, FoundingMaps.Rock, FoundingMaps.Rock)))]).Step();

        WorldState loaded = SaveFiles.RoundTrip(world);
        Assert.Equal(chosen, Events(FoundingMaps.Text(loaded)));
        Assert.Equal((0, 0), (loaded.Settlements.Single().Column, loaded.Settlements.Single().Row));
    }

    // Each row takes a valid save and breaks one rule. Pairs of texts are what to find, exactly once, and its replacement.
    // "river" and "sea" are at tick 0. "noted" is the river at tick 5 with one ordinary event, number 2.
    [Theory]
    // The event itself.
    [InlineData("noted", "\"subject\":null,\"tick\":5", "\"subject\":null,\"tick\":0")]
    [InlineData("plain", "\"tick\":1}", "\"tick\":0}")]
    [InlineData("aged-sea", "\"tick\":0}", "\"tick\":3}")]
    [InlineData("noted", "\"tick\":0}", "\"tick\":1}")]
    [InlineData("river", "\"event\":2", "\"event\":1")]
    [InlineData("river", "\"id\":1,\"kind\":\"settlement-founded\"", "\"id\":2,\"kind\":\"settlement-founded\"", "\"event\":2", "\"event\":3")]
    [InlineData("river", "\"kind\":\"settlement-founded\"", "\"kind\":\"founding-failed\"")]
    [InlineData("river", "\"kind\":\"settlement-founded\"", "\"kind\":\"note\"")]
    [InlineData("river", "\"reason\":\"best-viable-site\"", "\"reason\":\"no-viable-site\"")]
    [InlineData("river", "\"reason\":\"best-viable-site\"", "\"reason\":null")]
    [InlineData("river", "\"reason\":\"best-viable-site\",", "")]
    [InlineData("river", "\"subject\":{\"id\":1,\"type\":\"settlement\"}", "\"subject\":{\"id\":2,\"type\":\"settlement\"}")]
    [InlineData("river", "\"subject\":{\"id\":1,\"type\":\"settlement\"}", "\"subject\":{\"id\":1,\"type\":\"household\"}")]
    [InlineData("river", "\"subject\":{\"id\":1,\"type\":\"settlement\"}", "\"subject\":null")]
    [InlineData("sea", "\"cell\":null", "\"cell\":[0,0]")]
    // Causes and actors.
    [InlineData("river", "\"causes\":[]", "\"causes\":[1]")]
    [InlineData("noted", "\"causes\":[],\"cell\":null", "\"causes\":[2],\"cell\":null")]
    [InlineData("noted", "\"causes\":[],\"cell\":null", "\"causes\":[3],\"cell\":null")]
    [InlineData("noted", "\"causes\":[],\"cell\":null", "\"causes\":[0],\"cell\":null")]
    [InlineData("noted", "\"causes\":[],\"cell\":null", "\"causes\":[1,1],\"cell\":null")]
    [InlineData("noted", "{\"actors\":[],", "{\"actors\":[{\"id\":49,\"type\":\"person\"}],")]
    [InlineData("noted", "{\"actors\":[],", "{\"actors\":[{\"id\":2,\"type\":\"person\"},{\"id\":1,\"type\":\"person\"}],")]
    [InlineData("noted", "{\"actors\":[],", "{\"actors\":[{\"id\":1,\"type\":\"person\"},{\"id\":1,\"type\":\"person\"}],")]
    [InlineData("river", ",{\"id\":48,\"type\":\"person\"}]", "]")]
    [InlineData("river", "{\"id\":48,\"type\":\"person\"}]", "{\"id\":49,\"type\":\"person\"}]")]
    [InlineData("river", "{\"id\":48,\"type\":\"person\"}]", "{\"id\":47,\"type\":\"person\"}]")]
    [InlineData("river", "[{\"id\":1,\"type\":\"person\"},{\"id\":2,\"type\":\"person\"}", "[{\"id\":2,\"type\":\"person\"},{\"id\":1,\"type\":\"person\"}")]
    // Cells.
    [InlineData("river", "\"cell\":[0,0]", "\"cell\":[1,0]")]
    [InlineData("river", "\"cell\":[0,0]", "\"cell\":[3,0]")]
    [InlineData("river", "\"cell\":[0,0]", "\"cell\":[0,-1]")]
    [InlineData("river", "\"cell\":[0,0]", "\"cell\":[0]")]
    [InlineData("river", "\"cell\":[0,0]", "\"cell\":null")]
    [InlineData("noted", "\"column\":0,\"foundedTick\"", "\"column\":1,\"foundedTick\"")]
    [InlineData("noted", "\"column\":0,\"foundedTick\"", "\"column\":3,\"foundedTick\"")]
    [InlineData("noted", "\"foundedTick\":0", "\"foundedTick\":1")]
    [InlineData("noted", "\"winner\":{\"column\":0", "\"winner\":{\"column\":2")]
    // Counts, scores, rank and opening stock, after tick 0 so that the saved terrain cannot refuse them first.
    [InlineData("noted", "\"eligibleCount\":3", "\"eligibleCount\":2")]
    [InlineData("noted", "\"occupied\":0", "\"occupied\":1")]
    [InlineData("noted", "\"eligibleCount\":3", "\"eligibleCount\":4", "\"occupied\":0", "\"occupied\":-1")]
    [InlineData("noted", "\"ground\":0,\"no-water\"", "\"no-water\"")]
    [InlineData("noted", "\"foundingPpm\":744000", "\"foundingPpm\":744001")]
    [InlineData("noted", "\"foundingPpm\":732000", "\"foundingPpm\":731999")]
    [InlineData("noted", "\"geographyPpm\":680000", "\"geographyPpm\":680001")]
    [InlineData("noted", "\"waterPpm\":1000000,\"woodDistanceCm\":20000", "\"waterPpm\":900000,\"woodDistanceCm\":20000")]
    [InlineData("noted", "\"woodDistanceCm\":20000,\"woodPpm\":1000000", "\"woodDistanceCm\":20000,\"woodPpm\":999999")]
    [InlineData("noted", "\"woodDistanceCm\":20000", "\"woodDistanceCm\":150000")]
    [InlineData("noted", "\"foodPpm\":600000,\"foundingPpm\":732000,\"geographyPpm\":665000", "\"foodPpm\":800000,\"foundingPpm\":780000,\"geographyPpm\":725000")]
    [InlineData("noted", "\"runnerUp\":{\"column\":1", "\"runnerUp\":{\"column\":0")]
    [InlineData("noted", "\"runnerUp\":{\"column\":1", "\"runnerUp\":{\"column\":3")]
    [InlineData("noted", "\"runnerUp\":" + MiddleCandidate, "\"runnerUp\":null")]
    [InlineData("aged-lone", "\"runnerUp\":null", "\"runnerUp\":" + MiddleCandidate)]
    [InlineData("aged-sea", "\"winner\":null", "\"winner\":" + MiddleCandidate)]
    [InlineData("aged-sea", "\"eligibleCount\":0", "\"eligibleCount\":1", "\"water\":6", "\"water\":5")]
    [InlineData("noted", "\"firewood\":288000", "\"firewood\":287999")]
    [InlineData("noted", "\"firewood\":288000", "\"firewood\":-1")]
    [InlineData("aged-sea", "\"firewood\":0", "\"firewood\":1")]
    // Links between people.
    [InlineData("noted", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":2", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":6")]
    [InlineData("noted", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":2", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":1")]
    [InlineData("noted", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":2", "\"id\":1,\"life\":\"alive\",\"motherId\":null,\"partnerId\":null")]
    [InlineData("noted", "\"id\":3,\"life\":\"alive\",\"motherId\":1", "\"id\":3,\"life\":\"alive\",\"motherId\":3")]
    [InlineData("noted", "\"id\":3,\"life\":\"alive\",\"motherId\":1", "\"id\":3,\"life\":\"alive\",\"motherId\":49")]
    [InlineData("noted", "\"id\":3,\"life\":\"alive\",\"motherId\":1", "\"id\":3,\"life\":\"alive\",\"motherId\":4")]
    [InlineData("noted", "\"id\":3,\"life\":\"alive\",\"motherId\":1", "\"id\":3,\"life\":\"alive\",\"motherId\":2")]
    [InlineData("noted", "\"id\":1,\"life\":\"alive\",\"motherId\":null", "\"id\":1,\"life\":\"alive\",\"motherId\":3")]
    [InlineData("noted", "\"householdId\":1,\"id\":3", "\"householdId\":13,\"id\":3")]
    [InlineData("noted", "\"householdId\":1,\"id\":3", "\"householdId\":2,\"id\":3")]
    // Values of one person.
    [InlineData("noted", "\"id\":3,\"life\":\"alive\"", "\"id\":3,\"life\":\"asleep\"")]
    [InlineData("noted", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\"", "\"motherId\":1,\"partnerId\":null,\"sex\":\"other\"")]
    [InlineData("noted", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\"", "\"motherId\":1,\"partnerId\":null,\"sex\":\"male\"")]
    [InlineData("noted", "\"ageAtEntryHours\":63984", "\"ageAtEntryHours\":-1")]
    [InlineData("noted", "\"ageAtEntryHours\":63984,\"birthplaceId\":null", "\"ageAtEntryHours\":63984,\"birthplaceId\":2")]
    [InlineData("noted", "\"ageAtEntryHours\":63984,\"birthplaceId\":null,\"enteredTick\":0", "\"ageAtEntryHours\":63984,\"birthplaceId\":null,\"enteredTick\":6")]
    [InlineData("noted", "\"healthPpm\":1000000,\"householdId\":1,\"id\":3", "\"healthPpm\":1000001,\"householdId\":1,\"id\":3")]
    [InlineData("noted", "\"healthPpm\":1000000,\"householdId\":1,\"id\":3", "\"healthPpm\":-1,\"householdId\":1,\"id\":3")]
    [InlineData("river", "\"healthPpm\":1000000,\"householdId\":1,\"id\":3", "\"healthPpm\":999999,\"householdId\":1,\"id\":3")]
    [InlineData("noted", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5000", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":30000")]
    [InlineData("noted", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5000", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":-1")]
    [InlineData("noted", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5000,\"yCm\":5000", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5000,\"yCm\":10000")]
    [InlineData("river", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5000", "\"motherId\":1,\"partnerId\":null,\"sex\":\"female\",\"xCm\":5001")]
    // Stock of one household.
    [InlineData("noted", "\"id\":1,\"settlementId\":1", "\"id\":1,\"settlementId\":2")]
    [InlineData("noted", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":-1")]
    [InlineData("noted", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000,", "\"id\":1,\"settlementId\":1,\"stock\":{")]
    [InlineData("noted", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\"", "\"id\":1,\"settlementId\":1,\"stock\":{\"coal\":0,\"firewood\"")]
    [InlineData("noted", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\"", "\"id\":1,\"settlementId\":1,\"stock\":{\"coal\"")]
    [InlineData("river", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":23999")]
    [InlineData("noted", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000", "\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":9223372036854775807")]
    // Values that only fail later, when a total or an age is worked out.
    [InlineData("noted", "\"clock\":5", "\"clock\":18446744073709551615")]
    [InlineData("aged-sea", "\"occupied\":0", "\"occupied\":1", "\"water\":6", "\"water\":5")]
    // Counters, and records that no founding explains.
    [InlineData("river", "\"person\":49", "\"person\":48")]
    [InlineData("river", "\"household\":13", "\"household\":12")]
    [InlineData("river", "\"settlement\":2", "\"settlement\":1")]
    [InlineData("river", "\"person\":49,", "")]
    [InlineData("river", "\"person\":49", "\"person\":1000")]
    [InlineData("sea", "\"nextIds\":{\"event\":2}", "\"nextIds\":{\"event\":2,\"person\":49}")]
    [InlineData("sea", NoRecords, OneSettlement, "\"nextIds\":{\"event\":2}", "\"nextIds\":{\"event\":2,\"settlement\":2}")]
    [InlineData("plain", NoRecords, OneSettlement, "\"nextIds\":{\"event\":2}", "\"nextIds\":{\"event\":2,\"settlement\":2}")]
    [InlineData("plain", "\"households\":[],", "")]
    public void OneBrokenRuleIsRefused(string world, params string[] edits) => Refused(Edited(world, edits));

    // Every row leaves the event, records and checksum consistent with each other, so only the land can contradict them.
    // The same edit is accepted at tick 5, because land and its evidence may part once time has passed.
    [Theory]
    // The camp is on open sea, on a lake, on rock, or the runner-up is on rock.
    [InlineData(FirstCell, "\"cells\":[[0,120,800,0,\"sea\"],")]
    [InlineData(FirstCell, "\"cells\":[[100,120,800,600000,\"lake\"],")]
    [InlineData(FirstCell, "\"cells\":[[100,120,800,600000,\"rock\"],")]
    [InlineData(FirstCell + Grass, FirstCell + "[100,120,800,600000,\"rock\"]")]
    // The forest is gone, or nearer than recorded.
    [InlineData("\"forest\"", "\"grass\"")]
    [InlineData(FirstCell + Grass, FirstCell + "[100,120,800,600000,\"forest\"]")]
    // A recorded distance is wrong, for the winner and then the runner-up. Both still earn full wood credit.
    [InlineData("\"woodDistanceCm\":20000", "\"woodDistanceCm\":30000")]
    [InlineData("\"woodDistanceCm\":10000", "\"woodDistanceCm\":0")]
    // The river is too weak to last the dry season, and the soil is poorer than recorded.
    [InlineData(",50,5]]", ",50,4]]")]
    [InlineData(FirstCell, "\"cells\":[[100,120,800,500000,\"grass\"],")]
    // The totals cover the map but miscount why cells were refused.
    [InlineData("\"eligibleCount\":3", "\"eligibleCount\":2", "\"no-wood\":0", "\"no-wood\":1")]
    public void EvidenceMustMatchTheLandAtTickZero(params string[] edits)
    {
        RefusedForItsLand(Edited("river", edits));

        WorldState later = SaveFiles.Load(Edited("noted", edits));
        Assert.Equal((0, 0), (later.Settlements.Single().Column, later.Settlements.Single().Row));
    }

    [Fact]
    public void RecordedFailureMustMatchTheLandAtTickZero()
    {
        TerrainMap treeless = FoundingMaps.Row(50, 5, FoundingMaps.Grass, FoundingMaps.Rock, FoundingMaps.Rock);
        string[] plantTrees = ["\"rock\"]]", "\"forest\"]]"];

        RefusedForItsLand(Edited(FoundingMaps.Text(FoundingMaps.Founded(treeless)), plantTrees));
        Assert.Empty(SaveFiles.Load(Edited(FoundingMaps.Text(FoundingMaps.Founded(treeless, ticks: 1)), plantTrees)).People);
    }

    [Fact]
    public void OnlyOneEventStartsAWorld()
    {
        foreach (string name in new[] { "river", "sea" })
        {
            string note = Events(FoundingMaps.Text(World("plain")))
                .Replace("\"id\":1", "\"id\":2").Replace("\"tick\":1", "\"tick\":0");
            foreach (string second in new[] { note, FoundingTests.FailureEvent(0, id: 2) })
            {
                Refused(Edited(name, EndOfEvents, "," + second + EndOfEvents, "\"event\":2", "\"event\":3"));
            }
        }
    }

    [Fact]
    public void RecordsStayInOrderAndMatchTheEvent()
    {
        string text = FoundingMaps.Text(World("noted"));
        string third = PersonRow(text, 3);
        string fourth = PersonRow(text, 4);
        string last = PersonRow(text, 48);
        const string First = "{\"id\":1,\"settlementId\":1,\"stock\":{\"firewood\":24000,\"grain\":72000,\"tools\":1}}";
        string second = First.Replace("\"id\":1", "\"id\":2");

        Refused(Edited("noted", third + "," + fourth, fourth + "," + third));
        Refused(Edited("noted", third + "," + fourth, third + "," + third));
        Refused(Edited("noted", First + "," + second, second + "," + First));
        Refused(Edited("noted", First + "," + second, First + "," + First));
        // Someone the event names is gone, then someone it does not name appears.
        Refused(Edited("noted", "," + last, ""));
        Refused(Edited("noted", last, last + "," + last.Replace("\"id\":48", "\"id\":49"), "\"person\":49", "\"person\":50"));
        // Nobody recorded how the camp began.
        Refused(Edited("noted", Events(text), ""));
    }

    [Fact]
    public void TiedCandidatesMustFollowTheDraw()
    {
        WorldState world = FoundingMaps.Founded(FoundingMaps.Tied, ticks: 1);
        int[] order = FoundingMaps.TiedOrder(world.Seed);
        string text = FoundingMaps.Text(world);
        Assert.Equal(text, FoundingMaps.Text(SaveFiles.Load(Edited(text))));

        // Everything agrees on the second cell, which has the same score and a higher draw.
        Refused(Edited(text,
            $"\"cell\":[{order[0]},0]", $"\"cell\":[{order[1]},0]",
            $"\"column\":{order[0]},\"foundedTick\"", $"\"column\":{order[1]},\"foundedTick\"",
            $"\"winner\":{{\"column\":{order[0]}", $"\"winner\":{{\"column\":{order[1]}",
            $"\"runnerUp\":{{\"column\":{order[1]}", $"\"runnerUp\":{{\"column\":{order[0]}"));
    }

    [Fact]
    public void OtherCatalogueIsRefused()
    {
        string other = CatalogueTests.Parse(CatalogueTests.Edited("\"tools\": 1", "\"tools\": 2")).Digest;
        var error = Assert.Throws<SaveException>(() => SaveFiles.Load(Edited("river", Catalogue.Current.Digest, other)));
        Assert.Equal(SaveErrors.ContentMismatch, error.Code);
    }

    [Fact]
    public void RefusedLoadLeavesTheLiveWorldAlone()
    {
        using var folder = new TemporaryFolder();
        string path = folder.File("world.society");
        byte[] bad = Edited("river", "\"person\":49", "\"person\":48");
        File.WriteAllBytes(path, bad);
        WorldState live = World("river");
        var host = new WorldHost(WorldSimulation.CreateStandard(live));
        host.TryStep();
        IWorldView view = host.Current;
        string before = host.Digest().Root;

        Assert.Equal(SaveErrors.InvalidState, Assert.Throws<SaveException>(() => new SaveSlot(path).Resume()).Code);

        Assert.Equal(before, host.Digest().Root);
        Assert.Same(view, host.Current);
        Assert.Equal(bad, File.ReadAllBytes(path));
        Assert.True(host.TryStep());
    }

    private static WorldState World(string name) => name switch
    {
        "river" => FoundingMaps.Founded(FoundingMaps.SmallRiver),
        "noted" => FoundingTests.WithNote(FoundingMaps.Founded(FoundingMaps.SmallRiver), 5),
        "lone" => FoundingMaps.Founded(FoundingMaps.OneSurvivor),
        "aged-lone" => FoundingMaps.Founded(FoundingMaps.OneSurvivor, ticks: 5),
        "sea" => FoundingMaps.Founded(FoundingMaps.AllSea),
        "aged-sea" => FoundingMaps.Founded(FoundingMaps.AllSea, ticks: 5),
        "plain" => FoundingTests.WithNote(new WorldState(42, FoundingMaps.SmallRiver), 1),
        _ => throw new ArgumentException(name),
    };

    private static byte[] Edited(string nameOrState, params string[] edits)
    {
        string text = nameOrState.StartsWith('{') ? nameOrState : FoundingMaps.Text(World(nameOrState));
        foreach (string[] edit in edits.Chunk(2))
        {
            Assert.True(text.Split(edit[0]).Length == 2, $"'{edit[0]}' must appear once in {text}");
            text = text.Replace(edit[0], edit[1]);
        }

        // A slip in an edit would be refused for the wrong reason.
        using JsonDocument parsed = JsonDocument.Parse(text);
        return SaveContainer.Pack(Encoding.UTF8.GetBytes(text));
    }

    private static string PersonRow(string text, int id) =>
        Regex.Match(text, $$"""\{"ageAtEntryHours":[^}]*"id":{{id}},"life"[^}]*\}""").Value;

    private static string Events(string text)
    {
        int start = text.IndexOf("\"events\":[", StringComparison.Ordinal) + "\"events\":[".Length;
        return text[start..text.IndexOf(EndOfEvents, StringComparison.Ordinal)];
    }

    private static void RefusedForItsLand(byte[] file)
    {
        var error = Assert.Throws<SaveException>(() => SaveFiles.Load(file));
        Assert.Equal(SaveErrors.InvalidState, error.Code);
        Assert.Contains("saved terrain", error.Message);
    }

    private static void Refused(byte[] file)
    {
        Exception? error = Record.Exception(() => SaveFiles.Load(file));
        Assert.True(error is SaveException { Code: SaveErrors.InvalidState }, $"Expected invalid-state but got: {error?.Message ?? "a loaded world"}");
    }
}
