namespace Society.Simulation;

/// <summary>Digests of one committed tick. Subsystems are in ordinal name order.</summary>
public sealed record StateDigests(
    ulong Tick, string Root, IReadOnlyList<KeyValuePair<string, string>> Subsystems);

/// <summary>Encodes a world as canonical state v1 for comparison and save verification.</summary>
public static class CanonicalState
{
    /// <summary>Digest of the empty object, used until versioned definitions exist.</summary>
    private static readonly string EmptyContentDigest = CanonicalWriter.Digest("{}"u8);

    public static byte[] Encode(WorldState world) => EncodeRoot(EncodeSubsystems(world));

    public static StateDigests Digest(WorldState world)
    {
        var subsystems = EncodeSubsystems(world);
        return new StateDigests(
            world.Tick,
            CanonicalWriter.Digest(EncodeRoot(subsystems)),
            subsystems.Select(s => KeyValuePair.Create(s.Name, CanonicalWriter.Digest(s.Bytes))).ToArray());
    }

    private static (string Name, byte[] Bytes)[] EncodeSubsystems(WorldState world)
    {
        world.ThrowIfFaulted();
        return
        [
            ("core", EncodeCore(world)),
            ("history", EncodeHistory(world)),
            ("terrain", EncodeTerrain(world.Terrain)),
        ];
    }

    private static byte[] EncodeRoot((string Name, byte[] Bytes)[] subsystems)
    {
        var writer = new CanonicalWriter().BeginObject();
        foreach (var (name, bytes) in subsystems)
        {
            writer.Key(name).Embed(bytes);
        }

        return writer.EndObject().ToArray();
    }

    private static byte[] EncodeCore(WorldState world)
    {
        var writer = new CanonicalWriter().BeginObject()
            .Key("clock").Number(world.Tick)
            .Key("commandCursor").Number(world.CommandCursor)
            .Key("contentDigest").Text(EmptyContentDigest)
            .Key("heightCells").Number(world.Terrain.HeightCells)
            .Key("nextIds").BeginObject();
        foreach (var (type, next) in world.NextIds)
        {
            writer.Key(type).Number(next);
        }

        writer.EndObject().Key("pendingCommands").BeginArray();
        foreach (PendingCommand command in world.PendingCommands)
        {
            writer.BeginObject()
                .Key("dueTick").Number(command.DueTick)
                .Key("kind").Text(command.Kind)
                .Key("sequence").Number(command.Sequence)
                .Key("target").Reference(command.Target)
                .EndObject();
        }

        writer.EndArray()
            .Key("rulesVersion").Number(SimulationInfo.RulesVersion)
            .Key("scheduledWork").BeginArray();
        foreach (ScheduledWork work in world.ScheduledWork)
        {
            writer.BeginObject()
                .Key("dueTick").Number(work.DueTick)
                .Key("kind").Text(work.Kind)
                .Key("sequence").Number(work.Sequence)
                .Key("subject").Reference(work.Subject)
                .EndObject();
        }

        writer.EndArray()
            .Key("schemaVersion").Number(WorldState.SchemaVersion)
            .Key("seed").Number(world.Seed)
            .Key("settings").BeginObject();
        // A hand-built map has no generation settings. Dimensions are separate fields.
        if (world.Settings is { } settings)
        {
            writer.Key("coastline").Bool(settings.HasCoastline);
        }

        return writer.EndObject()
            .Key("widthCells").Number(world.Terrain.WidthCells)
            .EndObject().ToArray();
    }

    private static byte[] EncodeHistory(WorldState world)
    {
        var writer = new CanonicalWriter().BeginObject().Key("events").BeginArray();
        foreach (HistoryEvent entry in world.Events)
        {
            writer.BeginObject()
                .Key("id").Number(entry.Id)
                .Key("kind").Text(entry.Kind)
                .Key("subject").Reference(entry.Subject)
                .Key("tick").Number(entry.Tick)
                .EndObject();
        }

        return writer.EndArray().EndObject().ToArray();
    }

    /// <summary>
    /// A cell is [elevationCm, temperatureDeciC, annualRainMm, fertilityPpm, biomeKey] in row order.
    /// A deposit is [column, row, resourceKey, remainingGrams] by row, then column.
    /// A river is [x1Cm, y1Cm, x2Cm, y2Cm, meanFlowLps, dryFlowLps] in emission order. Open water is derived from the biome.
    /// </summary>
    private static byte[] EncodeTerrain(TerrainMap terrain)
    {
        var writer = new CanonicalWriter().BeginObject().Key("cells").BeginArray();
        foreach (CellView cell in terrain.Cells)
        {
            writer.BeginArray()
                .Number(cell.ElevationCm).Number(cell.TemperatureDeciC).Number(cell.AnnualRainMm)
                .Number(cell.FertilityPpm).Text(cell.BiomeKey)
                .EndArray();
        }

        writer.EndArray().Key("deposits").BeginArray();
        foreach (Deposit deposit in terrain.Deposits)
        {
            writer.BeginArray()
                .Number(deposit.Column).Number(deposit.Row).Text(deposit.ResourceKey).Number(deposit.RemainingGrams)
                .EndArray();
        }

        writer.EndArray().Key("revision").Number(terrain.Revision).Key("rivers").BeginArray();
        foreach (RiverSegment river in terrain.Rivers)
        {
            writer.BeginArray()
                .Number(river.X1Cm).Number(river.Y1Cm).Number(river.X2Cm).Number(river.Y2Cm)
                .Number(river.MeanFlowLps).Number(river.DryFlowLps)
                .EndArray();
        }

        return writer.EndArray().EndObject().ToArray();
    }
}
