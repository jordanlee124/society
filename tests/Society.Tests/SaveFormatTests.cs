using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class SaveFormatTests
{
    private static readonly byte[] TinyState = CanonicalState.Encode(WorldFixtures.CreateTinyWorld());

    [Fact]
    public void HeaderHasTheDocumentedLayout()
    {
        byte[] file = SaveContainer.Pack(TinyState);

        Assert.Equal("SOCSAVE\0"u8.ToArray(), file[..8]);
        Assert.Equal([1, 0, 0, 0], file[8..12]);
        Assert.Equal((ulong)file.Length - 60, BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(12)));
        Assert.Equal((ulong)TinyState.Length, BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(20)));
        Assert.Equal(SHA256.HashData(TinyState), file[28..60]);
        using var brotli = new BrotliStream(new MemoryStream(file[60..]), CompressionMode.Decompress);
        using var payload = new MemoryStream();
        brotli.CopyTo(payload);
        Assert.Equal(TinyState, payload.ToArray());
    }

    [Fact]
    public void StoredDigestIsTheRootDigest()
    {
        WorldState world = SaveFiles.BusyWorld();
        byte[] file = SaveContainer.Pack(CanonicalState.Encode(world));
        Assert.Equal(CanonicalState.Digest(world).Root, Convert.ToHexStringLower(file.AsSpan(28, 32)));
    }

    [Fact]
    public void DamagedFilesAreNamed()
    {
        byte[] good = SaveContainer.Pack(TinyState);
        byte[] wrongDigest = [.. good];
        wrongDigest[28] ^= 1;
        byte[] brokenStream = [.. good];
        brokenStream[^3] ^= 0xFF;

        Refused(SaveErrors.InvalidHeader, []);
        Refused(SaveErrors.InvalidHeader, good[..59]);
        Refused(SaveErrors.InvalidHeader, [(byte)'X', .. good[1..]]);
        Refused(SaveErrors.CorruptSave, good[..60]);
        Refused(SaveErrors.CorruptSave, good[..^1]);
        Refused(SaveErrors.CorruptSave, [.. good, 0]);
        Refused(SaveErrors.CorruptSave, wrongDigest);
        Refused(SaveErrors.CorruptSave, brokenStream);
        // The file length agrees in the next two, so only the stream itself is wrong.
        Refused(SaveErrors.CorruptSave, SaveFiles.WithUInt64([.. good, 0], 12, (ulong)good.Length - 59));
        Refused(SaveErrors.CorruptSave, SaveFiles.WithUInt64(good[..^4], 12, (ulong)good.Length - 64));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(1 << 30)]
    public void StatedSizeMustMatchTheDecodedBytes(int change)
    {
        ulong size = change == 0 ? 0 : (ulong)Math.Min(TinyState.Length + (long)change, SaveContainer.MaxBytes);
        Refused(SaveErrors.CorruptSave, SaveFiles.WithUInt64(SaveContainer.Pack(TinyState), 20, size));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(20)]
    public void SizesBeyondTheLimitAreRefusedBeforeReadingOn(int offset)
    {
        byte[] file = SaveContainer.Pack(TinyState);
        Refused(SaveErrors.CorruptSave, SaveFiles.WithUInt64(file, offset, (1UL << 30) + 1));
        Refused(SaveErrors.CorruptSave, SaveFiles.WithUInt64(file, offset, ulong.MaxValue));
    }

    [Fact]
    public void ExpandingStreamStopsAtTheStatedSize()
    {
        // 64 MiB of spaces packs into a few bytes. The header admits to 100 of them.
        byte[] bomb = SaveFiles.WithUInt64(SaveContainer.Pack(Encoding.ASCII.GetBytes(new string(' ', 1 << 26))), 20, 100);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Refused(SaveErrors.CorruptSave, bomb);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 22);
    }

    [Fact]
    public void OversizedStateIsNotPacked()
    {
        Assert.Equal(SaveErrors.CorruptSave,
            Assert.Throws<SaveException>(() => SaveContainer.Pack(TinyState, TinyState.Length - 1)).Code);
        SaveContainer.Pack(TinyState, TinyState.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void OtherContainerVersionsAreRefused(uint version)
    {
        byte[] file = SaveContainer.Pack(TinyState);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), version);
        string message = Refused(SaveErrors.UnsupportedContainer, file);
        Assert.Contains("version 1 but found " + version, message);
    }

    [Theory]
    [InlineData("schemaVersion", -1, SaveErrors.UnsupportedSchema)]
    [InlineData("schemaVersion", 1, SaveErrors.UnsupportedSchema)]
    [InlineData("rulesVersion", -1, SaveErrors.IncompatibleRules)]
    [InlineData("rulesVersion", 1, SaveErrors.IncompatibleRules)]
    public void OlderAndNewerStateIsRefused(string field, int change, string code)
    {
        int current = field == "schemaVersion" ? WorldState.SchemaVersion : SimulationInfo.RulesVersion;
        string message = Refused(code, Tiny($"\"{field}\":{current}", $"\"{field}\":{current + change}"));
        Assert.Contains($"expected {current} but found {current + change}", message);
    }

    [Fact]
    public void OtherContentIsRefused()
    {
        string other = new('a', 64);
        string message = Refused(SaveErrors.ContentMismatch, Tiny(CanonicalState.ContentDigest, other));
        Assert.Contains($"expected {CanonicalState.ContentDigest} but found {other}", message);
    }

    [Fact]
    public void VersionsAreCheckedInOrderBeforeAnUnknownLayout()
    {
        const string Digest = "\"contentDigest\":\"0000000000000000000000000000000000000000000000000000000000000000\"";
        Refused(SaveErrors.UnsupportedSchema, Payload($"{{\"aaa\":[{{}}],\"core\":{{\"added\":[1],{Digest},\"rulesVersion\":99,\"schemaVersion\":99}}}}"));
        Refused(SaveErrors.IncompatibleRules, Payload($"{{\"core\":{{{Digest},\"rulesVersion\":99,\"schemaVersion\":{WorldState.SchemaVersion}}}}}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"schemaVersion\":\"3\"")]
    [InlineData("\"schemaVersion\":-3")]
    [InlineData("\"schemaVersion\":3.5")]
    [InlineData("\"schemaVersion\":null")]
    public void MissingOrMalformedVersionIsInvalidState(string version)
    {
        string message = Refused(SaveErrors.InvalidState, Tiny($"\"schemaVersion\":{WorldState.SchemaVersion},", version.Length > 0 ? version + "," : ""));
        Assert.Contains("core.schemaVersion", message);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"core\":[]}")]
    [InlineData("{\"core\":{")]
    [InlineData("not json")]
    public void OtherDocumentsAreInvalidState(string payload) => Refused(SaveErrors.InvalidState, Payload(payload));

    // Each row breaks one rule of the state from SaveFiles.BusyWorld and names the field that the error must report.
    [Theory]
    [InlineData("\"clock\":23", "\"clock\":25", "core.pendingCommands[0].dueTick")]
    [InlineData("\"clock\":23", "\"clock\":18", "history.events[0].tick")]
    [InlineData("\"clock\":23", "\"clock\":023", "core")]
    [InlineData("\"clock\":23", "\"clock\":-1", "core.clock")]
    [InlineData("\"clock\":23,", "", "core.clock")]
    [InlineData("\"commandCursor\":2", "\"commandCursor\":1", "core.pendingCommands[0].sequence")]
    [InlineData("\"heightCells\":2", "\"heightCells\":0", "core.widthCells")]
    [InlineData("\"heightCells\":2", "\"heightCells\":4097", "core.widthCells")]
    [InlineData("\"heightCells\":2", "\"heightCells\":4096", "terrain.cells")]
    [InlineData("\"heightCells\":2", "\"heightCells\":1", "terrain.cells[2]")]
    [InlineData("\"event\":2", "\"event\":1", "core.nextIds.event")]
    [InlineData("\"event\":2,", "", "history.events[0].id")]
    [InlineData("\"work\":3", "\"work\":2", "core.scheduledWork[1].sequence")]
    [InlineData("\"kind\":\"first\",\"sequence\":1", "\"kind\":\"first\",\"sequence\":0", "core.pendingCommands[0].sequence")]
    [InlineData("\"kind\":\"first\"", "\"kind\":\"no spaces\"", "core.pendingCommands[0].kind")]
    [InlineData("{\"id\":9,\"type\":\"ghost\"}", "{\"id\":0,\"type\":\"ghost\"}", "core.pendingCommands[0]")]
    [InlineData("\"sequence\":2,\"subject\"", "\"sequence\":1,\"subject\"", "core.scheduledWork[1].sequence")]
    [InlineData("\"dueTick\":26", "\"dueTick\":24", "core.scheduledWork[1].sequence")]
    [InlineData("\"settings\":{}", "\"settings\":{\"coastline\":1}", "core.settings")]
    [InlineData("\"settings\":{}", "\"settings\":{\"hills\":true}", "core")]
    [InlineData("\"tick\":20", "\"tick\":24", "history.events[0].tick")]
    [InlineData("\"tick\":20", "\"tick\":0", "history.events[0].tick")]
    [InlineData("15000,15000,15000,20000", "5000,5000,15000,5000", "terrain: Two rivers")]
    [InlineData("15000,15000,15000,20000", "15000,15000,5000,5000", "terrain: A river cannot flow back")]
    [InlineData("[1201,165,800,800000", "[1201,165,-1,800000", "terrain: Cell (0, 0) needs annual rain")]
    [InlineData("[1201,165,800,800000", "[1201,165,30001,800000", "terrain: Cell (0, 0) needs annual rain")]
    [InlineData("[1201,165,800,800000", "[1201,165,800,-1", "terrain: Cell (0, 0) needs fertility")]
    [InlineData("[1200,165,800,800000", "[1200,165,800,1000001", "terrain: Cell (1, 0) needs fertility")]
    [InlineData("[1201,165,800,800000", "[1201,-1001,800,800000", "terrain: Cell (0, 0) needs temperature")]
    [InlineData("[1201,165,800,800000", "[1201,1001,800,800000", "terrain: Cell (0, 0) needs temperature")]
    [InlineData("[1201,165,800,800000", "[-1200001,165,800,800000", "terrain: Cell (0, 0) needs elevation")]
    [InlineData("[1201,165,800,800000", "[1000001,165,800,800000", "terrain: Cell (0, 0) needs elevation")]
    [InlineData("[1201,165,800,800000", "[2147483648,165,800,800000", "terrain.cells[0]")]
    [InlineData("1201,165,800,800000,\"grass\"", "1201,165,800,800000,\"sea\"", "terrain: Cell (0, 0) is sea above")]
    [InlineData("20000,950,400", "20000,950,951", "terrain: The river")]
    [InlineData("20000,950,400", "20000,950,-1", "terrain: The river")]
    [InlineData("\"grass\"", "\"swamp\"", "terrain.cells[0]")]
    [InlineData("\"salt-pan\"]", "\"salt-pan\",1]", "terrain.cells[3]")]
    [InlineData("[1,0,\"iron-ore\",6500]", "[1,2,\"iron-ore\",6500]", "terrain")]
    [InlineData("[1,0,\"iron-ore\",6500]", "[1,0,\"iron-ore\",-1]", "terrain")]
    [InlineData("[1,0,\"iron-ore\",6500]", "[1,0,\"iron-ore\",6500],[0,0,\"stone\",5]", "canonical")]
    [InlineData("[1,0,\"iron-ore\",6500]", "[1,0,\"gold\",6500]", "terrain.deposits[0]")]
    [InlineData("15000,20000,950", "15000,19999,950", "terrain")]
    [InlineData("\"revision\":1", "\"revision\": 1", "canonical")]
    [InlineData("first", "f\\u0069rst", "canonical")]
    [InlineData("\"commandCursor\":2", "\"commandCursor\":2,\"commandCursor\":2", "core.contentDigest")]
    public void InconsistentStateNamesTheField(string find, string replace, string where)
    {
        string message = Refused(SaveErrors.InvalidState, SaveFiles.WithState(SaveFiles.BusyWorld(), find, replace));
        Assert.Contains(where, message);
    }

    [Theory]
    [InlineData(-1_200_000, -1_000, 0, 0)]
    [InlineData(1_000_000, 1_000, 30_000, 1_000_000)]
    public void TerrainLimitsAreInclusiveForLiveMapsAndSaves(int elevation, int temperature, int rain, int fertility)
    {
        var cell = new CellView(elevation, temperature, rain, fertility, Biomes.Rock, false);
        TerrainMap map = TerrainMap.CreateFlat(1, 1).WithCell(0, 0, cell);
        Assert.Equal(cell, SaveFiles.RoundTrip(new WorldState(0, map)).Terrain.Cells[0]);
        foreach (CellView beyond in new[]
        {
            cell with { ElevationCm = elevation + Math.Sign(elevation) },
            cell with { TemperatureDeciC = temperature + Math.Sign(temperature) },
            cell with { AnnualRainMm = rain == 0 ? -1 : rain + 1 },
            cell with { FertilityPpm = fertility == 0 ? -1 : fertility + 1 },
        })
        {
            Assert.Throws<ArgumentException>(() => map.WithCell(0, 0, beyond));
            Assert.Throws<ArgumentException>(() => TerrainMap.Create(1, 1, [beyond]));
        }
    }

    [Fact]
    public void DuplicateSequencesAreRefused()
    {
        var world = new WorldState(0, TerrainMap.CreateFlat(1, 1));
        world.TryEnqueue(new PendingCommand(5, 1, "a", default));
        world.TryEnqueue(new PendingCommand(6, 2, "b", default));
        string message = Refused(SaveErrors.InvalidState, SaveFiles.WithState(world, "\"sequence\":2", "\"sequence\":1"));
        Assert.Contains("core.pendingCommands[1].sequence: 1 is used twice", message);
    }

    [Fact]
    public void NothingIsProcessedAtTickZero() => Assert.Contains("core.commandCursor",
        Refused(SaveErrors.InvalidState, Tiny("\"commandCursor\":0", "\"commandCursor\":1")));

    [Theory]
    [InlineData("]}}", "]}}\n")]
    [InlineData("]}}", "]}} {}")]
    [InlineData("]}}", "]},\"zoo\":{}}")]
    [InlineData("]}}", "]}")]
    public void ExtraOrMissingEndsAreRefused(string find, string replace) => Refused(SaveErrors.InvalidState, Tiny(find, replace));

    [Fact]
    public void EveryCodeHasAnAction()
    {
        foreach (var field in typeof(SaveErrors).GetFields())
        {
            Assert.NotEmpty(SaveErrors.ActionFor((string)field.GetValue(null)!));
        }
    }

    private static byte[] Tiny(string find, string replace) =>
        SaveFiles.WithState(WorldFixtures.CreateTinyWorld(), find, replace);

    private static byte[] Payload(string text) => SaveContainer.Pack(Encoding.UTF8.GetBytes(text));

    private static string Refused(string code, byte[] file)
    {
        var error = Assert.Throws<SaveException>(() => SaveFiles.Load(file));
        Assert.True(error.Code == code, $"Expected {code} but got: {error.Message}");
        return error.Message;
    }
}
