using System.Text.Json;

namespace Society.Simulation;

/// <summary>
/// Rebuilds a world from its canonical state. Nothing is regenerated, enqueued or issued again:
/// collections are restored as saved, under the rules that a running world keeps.
/// </summary>
internal static class WorldStateReader
{
    public static WorldState Read(ReadOnlySpan<byte> payload, Definitions definitions)
    {
        CheckCompatibility(payload, definitions.Catalogue.Digest);
        var reader = new CanonicalReader(payload);
        WorldState world;
        try
        {
            world = ReadRoot(ref reader, payload.Length, definitions);
        }
        catch (Exception error) when (IsMalformed(error))
        {
            throw new SaveException(SaveErrors.InvalidState, $"{reader.Where}: {error.Message}", error);
        }

        byte[] encoded = CanonicalState.Encode(world);
        if (!payload.SequenceEqual(encoded))
        {
            throw new SaveException(SaveErrors.InvalidState,
                $"The state is not canonical from byte {payload.CommonPrefixLength(encoded)}.");
        }

        return world;
    }

    /// <summary>
    /// Finds the three version fields without assuming the rest of the layout, which another version may have changed.
    /// </summary>
    private static void CheckCompatibility(ReadOnlySpan<byte> payload, string contentDigest)
    {
        ulong? schema = null;
        ulong? rules = null;
        string? content = null;
        try
        {
            var json = new Utf8JsonReader(payload);
            bool found = json.Read() && json.TokenType == JsonTokenType.StartObject && FindCore(ref json);
            while (found && json.Read() && json.TokenType == JsonTokenType.PropertyName)
            {
                string field = json.GetString()!;
                json.Read();
                switch (field)
                {
                    case "schemaVersion":
                        schema = Once(schema, Version(json), field);
                        break;
                    case "rulesVersion":
                        rules = Once(rules, Version(json), field);
                        break;
                    case "contentDigest":
                        content = content is null ? Digest(json) : throw Invalid(field, "appears twice");
                        break;
                    default:
                        json.Skip();
                        break;
                }
            }
        }
        catch (Exception error) when (IsMalformed(error))
        {
            throw new SaveException(SaveErrors.InvalidState, $"core: {error.Message}", error);
        }

        Require(SaveErrors.UnsupportedSchema, "schemaVersion", schema?.ToString(), $"{WorldState.SchemaVersion}");
        Require(SaveErrors.IncompatibleRules, "rulesVersion", rules?.ToString(), $"{SimulationInfo.RulesVersion}");
        Require(SaveErrors.ContentMismatch, "contentDigest", content, contentDigest);

        // Leaves the reader at the start of the core object.
        static bool FindCore(ref Utf8JsonReader json)
        {
            while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
            {
                bool core = json.ValueTextEquals("core");
                json.Read();
                if (core)
                {
                    return json.TokenType == JsonTokenType.StartObject;
                }

                json.Skip();
            }

            return false;
        }

        static ulong? Version(Utf8JsonReader json) =>
            json.TokenType == JsonTokenType.Number && json.TryGetUInt64(out ulong value) ? value : null;

        static string? Digest(Utf8JsonReader json) =>
            json.TokenType == JsonTokenType.String && json.GetString() is { Length: 64 } value
                && value.All(char.IsAsciiHexDigitLower) ? value : null;

        static ulong? Once(ulong? earlier, ulong? value, string field) =>
            earlier is null ? value : throw Invalid(field, "appears twice");

        static void Require(string code, string field, string? actual, string expected)
        {
            if (actual is null)
            {
                throw Invalid(field, "is missing or malformed");
            }

            if (actual != expected)
            {
                throw new SaveException(code, $"core.{field}: expected {expected} but found {actual}.");
            }
        }

        static SaveException Invalid(string field, string problem) =>
            new(SaveErrors.InvalidState, $"core.{field}: {problem}.");
    }

    private static WorldState ReadRoot(ref CanonicalReader reader, int payloadBytes, Definitions definitions)
    {
        reader.BeginObject();
        reader.Section("core");
        reader.Key("core");
        reader.BeginObject();
        reader.Key("clock");
        ulong clock = reader.Unsigned();
        reader.Key("commandCursor");
        ulong cursor = reader.Unsigned();
        Require(clock > 0 || cursor == 0, "nothing can have been processed at tick 0");
        reader.Key("contentDigest");
        reader.Text();
        reader.Key("heightCells");
        int height = reader.Int32();
        reader.Key("nextIds");
        SortedDictionary<string, ulong> nextIds = ReadNextIds(ref reader);
        reader.Section("core");
        reader.Key("pendingCommands");
        reader.Section("core.pendingCommands");
        List<PendingCommand> commands = [.. ReadQueue(ref reader, clock, "target", cursor, ulong.MaxValue)
            .Select(e => new PendingCommand(e.DueTick, e.Sequence, e.Kind, e.Reference))];
        reader.Section("core");
        reader.Key("rulesVersion");
        reader.Unsigned();
        reader.Key("scheduledWork");
        reader.Section("core.scheduledWork");
        // Work takes its sequence from the "work" counter, so none can be at or beyond the next number.
        ulong nextWork = nextIds.GetValueOrDefault("work", 1UL);
        List<ScheduledWork> work = [.. ReadQueue(ref reader, clock, "subject", 0, nextWork - 1)
            .Select(e => new ScheduledWork(e.DueTick, e.Sequence, e.Kind, e.Reference))];
        reader.Section("core");
        reader.Key("schemaVersion");
        reader.Unsigned();
        reader.Key("seed");
        ulong seed = reader.Unsigned();
        reader.Key("settings");
        reader.Section("core.settings");
        reader.BeginObject();
        TerrainSettings? settings = null;
        while (reader.NextKey(out string setting))
        {
            settings = setting == "coastline" && settings is null
                ? new TerrainSettings(reader.Bool()) : throw new JsonException("unknown or repeated setting");
        }

        reader.Section("core");
        reader.Key("widthCells");
        int width = reader.Int32();
        WorldScale.ValidateDimensions(width, height);
        reader.EndObject();

        Catalogue catalogue = definitions.Catalogue;
        WorldEnvironment environment = EnvironmentReader.Read(ref reader, clock, catalogue);
        reader.Section("history");
        reader.Key("history");
        List<HistoryEvent> events = ReadHistory(ref reader, clock, nextIds.GetValueOrDefault(EntityTypes.Event, 1UL), width, height);

        var (settlements, households, people) = SettlementReader.ReadRecords(ref reader, width, height, clock, catalogue);
        reader.Section("settlements");
        HistoryEvent? founding = events.Count > 0 && FoundingEvents.IsReserved(events[0].Kind) ? events[0] : null;
        SettlementReader.CheckFounding(founding, settlements, households, people, nextIds, seed, width, height, clock, catalogue);
        RequireIssued(EntityTypes.Settlement, settlements.Length);
        RequireIssued(EntityTypes.Household, households.Length);
        RequireIssued(EntityTypes.Person, people.Length);
        reader.Section("history.events");
        foreach (EntityRef actor in events.SelectMany(e => e.Actors))
        {
            Require(Exists(actor), $"actor {actor.Type} {actor.Id} does not exist");
        }

        reader.Section("terrain");
        reader.Key("terrain");
        TerrainMap terrain = ReadTerrain(ref reader, width, height, payloadBytes);
        if (clock == 0 && founding is not null)
        {
            reader.Section("history.events");
            SettlementReader.CheckEvidence((FoundingFacts)founding.Facts!, terrain, seed, catalogue.Site);
        }

        Transport transport = TransportReader.Read(ref reader);
        var records = new WorldRecords(seed, catalogue, terrain, settlements, households, people, environment, transport);
        TransportReader.Check(records, clock);
        var audit = new SubsistenceAudit(records, events, definitions, clock);
        reader.Section("environment");
        audit.CheckEnvironment();
        reader.Section("settlements.households");
        audit.CheckHouseholds();
        reader.Section("history.events");
        audit.CheckEvents();
        reader.Section("transport");
        reader.EndObject();
        reader.End();
        return WorldState.Restore(seed, settings, terrain, clock, cursor, nextIds, commands, work, events,
            settlements, households, people, transport, environment, definitions);

        // Records run from ID 1 without gaps, as CheckFounding required.
        void RequireIssued(string type, int count) => Require(
            nextIds.GetValueOrDefault(type, 1UL) > (ulong)count, $"the next {type} ID must be above {count}");

        bool Exists(EntityRef actor) => actor.Type switch
        {
            EntityTypes.Settlement => actor.Id <= (ulong)settlements.Length,
            EntityTypes.Household => actor.Id <= (ulong)households.Length,
            EntityTypes.Person => actor.Id <= (ulong)people.Length,
            _ => actor.Id < nextIds.GetValueOrDefault(actor.Type!, 1UL),
        };
    }

    private static SortedDictionary<string, ulong> ReadNextIds(ref CanonicalReader reader)
    {
        var nextIds = new SortedDictionary<string, ulong>(StringComparer.Ordinal);
        reader.Section("core.nextIds");
        reader.BeginObject();
        while (reader.NextKey(out string type))
        {
            CanonicalWriter.ValidateIdentifier(type);
            ulong next = reader.Unsigned();
            // A type that never issued an ID is left out.
            Require(next >= 2, "a recorded next ID starts at 2");
            Require(nextIds.TryAdd(type, next), "appears twice");
        }

        return nextIds;
    }

    /// <summary>Reads commands or scheduled work, which differ only in the name of their reference.</summary>
    /// <param name="processed">A sequence already used up, or zero. A lower one can still be waiting.</param>
    private static List<(ulong DueTick, ulong Sequence, string Kind, EntityRef Reference)> ReadQueue(
        ref CanonicalReader reader, ulong clock, string referenceKey, ulong processed, ulong maxSequence)
    {
        var entries = new List<(ulong DueTick, ulong Sequence, string Kind, EntityRef Reference)>();
        var sequences = new HashSet<ulong>();
        (ulong, ulong) last = default;
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("dueTick");
            ulong due = reader.Unsigned();
            Require(due > clock, $"must be after tick {clock}, not {due}");
            reader.Key("kind");
            string kind = reader.Text();
            CanonicalWriter.ValidateIdentifier(kind);
            reader.Key("sequence");
            ulong sequence = reader.Unsigned();
            Require(sequence > 0 && sequence <= maxSequence, $"{sequence} was never issued");
            Require(sequence != processed && sequences.Add(sequence), $"{sequence} is used twice");
            Require(last.CompareTo((due, sequence)) < 0, "entries must be in order of due tick, then sequence");
            last = (due, sequence);
            reader.Key(referenceKey);
            entries.Add((due, sequence, kind, reader.Reference()));
            reader.EndObject();
        }

        return entries;
    }

    private static List<HistoryEvent> ReadHistory(ref CanonicalReader reader, ulong clock, ulong nextEvent, int width, int height)
    {
        var events = new List<HistoryEvent>();
        var ids = new HashSet<ulong>();
        reader.BeginObject();
        reader.Key("events");
        reader.Section("history.events");
        reader.BeginArray();
        ulong lastId = 0;
        ulong lastTick = 0;
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("actors");
            List<EntityRef> actors = reader.ReferenceArray();
            Require(actors.Zip(actors.Skip(1)).All(pair => Order(pair.First, pair.Second) < 0),
                "must be unique and ordered by type, then ID");
            reader.Key("causes");
            List<ulong> causes = reader.UnsignedArray();
            // IDs already rise, so a cause is earlier exactly when an earlier event has its ID.
            Require(causes.Zip(causes.Skip(1)).All(pair => pair.First < pair.Second) && causes.All(ids.Contains),
                "must be rising IDs of earlier events");
            reader.Key("cell");
            (int Column, int Row)? cell = null;
            if (reader.BeginOptional(JsonTokenType.StartArray))
            {
                cell = (reader.Int32(), reader.Int32());
                reader.EndArray();
                Require(cell is var (column, row) && column >= 0 && row >= 0 && column < width && row < height, "is outside the map");
            }

            reader.Key("facts");
            EventFacts? facts = FactsCodec.Read(ref reader);
            reader.Key("id");
            ulong id = reader.Unsigned();
            Require(id > lastId && id < nextEvent, $"{id} must rise from {lastId} and stay below next ID {nextEvent}");
            reader.Key("kind");
            string kind = reader.Text();
            CanonicalWriter.ValidateIdentifier(kind);
            bool founding = FoundingEvents.IsReserved(kind);
            Require(!founding || (id == 1 && events.Count == 0), "a founding can only be the first event");
            reader.Key("reason");
            string? reason = reader.OptionalText();
            if (reason is not null)
            {
                CanonicalWriter.ValidateIdentifier(reason);
            }

            reader.Key("subject");
            EntityRef subject = reader.Reference();
            reader.Key("tick");
            ulong tick = reader.Unsigned();
            Require(!founding || tick == 0, "a founding is at tick 0");
            Require(facts?.GetType() == FactsOf(kind), $"'{kind}' has the wrong facts");
            Require((tick > 0 || founding) && tick >= lastTick && tick <= clock, $"{tick} must be from {Math.Max(1, lastTick)} to {clock}");
            events.Add(new HistoryEvent(id, tick, kind, subject)
            {
                Actors = [.. actors], Causes = [.. causes], Cell = cell, Facts = facts, Reason = reason,
            });
            ids.Add(id);
            (lastId, lastTick) = (id, tick);
            reader.EndObject();
        }

        reader.Section("history");
        reader.EndObject();
        return events;

        static Type? FactsOf(string kind) => kind switch
        {
            FoundingEvents.Founded or FoundingEvents.Failed => typeof(FoundingFacts),
            SubsistenceEvents.FirstHarvest => typeof(HarvestFacts),
            SubsistenceEvents.CropFailed => typeof(CropFailureFacts),
            SubsistenceEvents.ShortageStarted or SubsistenceEvents.ShortageEnded => typeof(ShortageFacts),
            _ => null,
        };

        static int Order(EntityRef first, EntityRef second) =>
            string.CompareOrdinal(first.Type, second.Type) is not 0 and var byType ? byType : first.Id.CompareTo(second.Id);
    }

    private static TerrainMap ReadTerrain(ref CanonicalReader reader, int width, int height, int payloadBytes)
    {
        const int SmallestCellBytes = 16;
        int expected = width * height;
        // Stated dimensions alone must not claim memory that the cells in the file could not fill.
        var cells = new List<CellView>(Math.Min(expected, payloadBytes / SmallestCellBytes));
        reader.BeginObject();
        reader.Key("cells");
        reader.Section("terrain.cells");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartArray))
        {
            Require(cells.Count < expected, $"expected {expected} cells but found more");
            int elevation = reader.Int32();
            int temperature = reader.Int32();
            int rain = reader.Int32();
            int fertility = reader.Int32();
            string biome = reader.Text(Biomes.All);
            cells.Add(new CellView(elevation, temperature, rain, fertility, biome, Biomes.IsOpenWater(biome)));
            reader.EndArray();
        }

        Require(cells.Count == expected, $"expected {expected} cells but found {cells.Count}");

        var deposits = new List<Deposit>();
        reader.Section("terrain");
        reader.Key("deposits");
        reader.Section("terrain.deposits");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartArray))
        {
            deposits.Add(new Deposit(reader.Int32(), reader.Int32(), reader.Text(DepositResources.All), reader.Signed()));
            reader.EndArray();
        }

        reader.Section("terrain");
        reader.Key("revision");
        ulong revision = reader.Unsigned();

        var rivers = new List<RiverSegment>();
        reader.Key("rivers");
        reader.Section("terrain.rivers");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartArray))
        {
            rivers.Add(new RiverSegment(
                reader.Signed(), reader.Signed(), reader.Signed(), reader.Signed(), reader.Int32(), reader.Int32()));
            reader.EndArray();
        }

        reader.Section("terrain");
        TerrainMap terrain = TerrainMap.Create(width, height, cells, rivers, deposits).AtRevision(revision);
        reader.EndObject();
        return terrain;
    }

    private static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }

    /// <summary>What the JSON reader and the constructors of world types throw for bad input.</summary>
    private static bool IsMalformed(Exception error) =>
        error is JsonException or InvalidOperationException or FormatException or ArgumentException or OverflowException;
}
