namespace Society.Simulation;

/// <summary>Digests of one committed tick. Subsystems are in ordinal name order.</summary>
public sealed record StateDigests(
    ulong Tick, string Root, IReadOnlyList<KeyValuePair<string, string>> Subsystems);

/// <summary>Encodes a world as canonical state v1 for comparison and save verification.</summary>
public static class CanonicalState
{
    /// <summary>Digest of the definitions that the game and the runner play by.</summary>
    public static string ContentDigest => Catalogue.Current.Digest;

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
            ("environment", EncodeEnvironment(world.Environment)),
            ("history", EncodeHistory(world)),
            ("settlements", EncodeSettlements(world)),
            ("terrain", EncodeTerrain(world.Terrain)),
            ("transport", EncodeTransport(world.Transport)),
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
            .Key("contentDigest").Text(world.Definitions.Catalogue.Digest)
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
            writer.BeginObject().Key("actors").BeginArray();
            foreach (EntityRef actor in entry.Actors)
            {
                writer.Reference(actor);
            }

            writer.EndArray().Key("causes").BeginArray();
            foreach (ulong cause in entry.Causes)
            {
                writer.Number(cause);
            }

            writer.EndArray().Key("cell");
            if (entry.Cell is var (column, row))
            {
                writer.BeginArray().Number(column).Number(row).EndArray();
            }
            else
            {
                writer.Null();
            }

            FactsCodec.Write(writer.Key("facts"), entry.Facts);
            writer.Key("id").Number(entry.Id)
                .Key("kind").Text(entry.Kind)
                .Key("reason");
            (entry.Reason is null ? writer.Null() : writer.Text(entry.Reason))
                .Key("subject").Reference(entry.Subject)
                .Key("tick").Number(entry.Tick)
                .EndObject();
        }

        return writer.EndArray().EndObject().ToArray();
    }

    private static byte[] EncodeSettlements(WorldState world)
    {
        var writer = new CanonicalWriter().BeginObject().Key("households").BeginArray();
        foreach (Household household in world.Households)
        {
            writer.BeginObject();
            RecordCodec.WriteDays(writer, household.Accounts, RecordCodec.WriteTotals);
            WriteGap(writer.Key("foodGap"), household.FoodGap);
            WriteGap(writer.Key("fuelGap"), household.FuelGap);
            writer.Key("id").Number(household.Id)
                .Key("lossRemainder").Number(household.LossRemainder)
                .Key("lots").BeginArray();
            foreach (Lot lot in household.Lots)
            {
                writer.BeginObject()
                    .Key("day").Number(lot.Day).Key("good").Text(lot.Good).Key("grams").Number(lot.Grams)
                    .EndObject();
            }

            writer.EndArray();
            RecordCodec.WriteMonthsAndOlder(writer, household.Accounts, RecordCodec.WriteTotals);
            RecordCodec.WriteStock(writer.Key("settlementId").Number(household.SettlementId).Key("stock"), household.Stock)
                .EndObject();
        }

        writer.EndArray().Key("people").BeginArray();
        foreach (Person person in world.People)
        {
            writer.BeginObject()
                .Key("ageAtEntryHours").Number(person.AgeAtEntryHours)
                .Key("birthplaceId").Optional(person.BirthplaceId)
                .Key("enteredTick").Number(person.EnteredTick)
                .Key("fatherId").Optional(person.FatherId)
                .Key("healthPpm").Number(person.HealthPpm)
                .Key("householdId").Number(person.HouseholdId)
                .Key("id").Number(person.Id)
                .Key("life").Text(person.Life)
                .Key("motherId").Optional(person.MotherId)
                .Key("partnerId").Optional(person.PartnerId)
                .Key("sex").Text(person.Sex)
                .Key("xCm").Number(person.XCm)
                .Key("yCm").Number(person.YCm)
                .EndObject();
        }

        writer.EndArray().Key("settlements").BeginArray();
        foreach (Settlement settlement in world.Settlements)
        {
            writer.BeginObject()
                .Key("column").Number(settlement.Column)
                .Key("foundedTick").Number(settlement.FoundedTick)
                .Key("id").Number(settlement.Id)
                .Key("row").Number(settlement.Row)
                .EndObject();
        }

        return writer.EndArray().EndObject().ToArray();
    }

    private static void WriteGap(CanonicalWriter writer, Gap? gap)
    {
        if (gap is null)
        {
            writer.Null();
            return;
        }

        writer.BeginObject()
            .Key("firstDay").Number(gap.FirstDay)
            .Key("missing").Number(gap.Missing)
            .Key("shortDays").Number(gap.ShortDays)
            .Key("startEventId").Number(gap.StartEventId)
            .EndObject();
    }

    private static byte[] EncodeEnvironment(WorldEnvironment environment)
    {
        var writer = new CanonicalWriter().BeginObject();
        RecordCodec.WriteDays(writer, environment.Renewals, RecordCodec.WriteRenewal);
        writer.Key("fields").BeginArray();
        foreach (Field field in environment.Fields)
        {
            writer.BeginObject()
                .Key("cell").Number(field.Cell)
                .Key("cutM2").Number(field.CutM2)
                .Key("householdId").Number(field.HouseholdId)
                .Key("lossRemainder").Number(field.LossRemainder)
                .Key("ripeGrams").Number(field.RipeGrams)
                .Key("sownM2").Number(field.SownM2)
                .Key("springRainPercent");
            (field.SpringRainPercent is { } rain ? writer.Number(rain) : writer.Null())
                .Key("storedGrams").Number(field.StoredGrams)
                .Key("tendedM2").Number(field.TendedM2)
                .EndObject();
        }

        writer.EndArray();
        RecordCodec.WriteMonthsAndOlder(writer, environment.Renewals, RecordCodec.WriteRenewal);
        writer.Key("sites").BeginArray();
        foreach (Site site in environment.Sites)
        {
            writer.BeginObject()
                .Key("cell").Number(site.Cell)
                .Key("fishGrams").Number(site.FishGrams)
                .Key("forageGrams").Number(site.ForageGrams)
                .Key("timberGrams").Number(site.TimberGrams)
                .EndObject();
        }

        return writer.EndArray()
            .Key("weather").BeginObject()
            .Key("rainPercent").Number(environment.Weather.RainPercent)
            .Key("startTick").Number(environment.Weather.StartTick)
            .EndObject()
            .EndObject().ToArray();
    }

    private static byte[] EncodeTransport(Transport transport)
    {
        var writer = new CanonicalWriter().BeginObject()
            .Key("dispatchTick").Optional(transport.DispatchTick)
            .Key("outcome").Text(transport.Outcome)
            .Key("walkers").BeginArray();
        foreach (Walker walker in transport.Walkers)
        {
            writer.BeginObject().Key("activity").Text(walker.Activity);
            RecordCodec.WriteStock(writer.Key("cargo"), walker.Cargo).Key("cells").BeginArray();
            foreach (int cell in walker.Cells)
            {
                writer.Number(cell);
            }

            writer.EndArray()
                .Key("departTick").Number(walker.DepartTick)
                .Key("edgeElapsedSeconds").Number(walker.EdgeElapsedSeconds)
                .Key("edgeIndex");
            (walker.EdgeIndex is { } edge ? writer.Number(edge) : writer.Null()).Key("edgeSeconds").BeginArray();
            foreach (int seconds in walker.EdgeSeconds)
            {
                writer.Number(seconds);
            }

            writer.EndArray()
                .Key("personId").Number(walker.PersonId)
                .Key("plannedUnits").Number(walker.PlannedUnits)
                .Key("plannedWorkSeconds").Number(walker.PlannedWorkSeconds)
                .Key("stage").Text(walker.Stage)
                .Key("tool").Bool(walker.Tool)
                .Key("usedSeconds").Number(walker.UsedSeconds)
                .Key("workRemainingSeconds").Number(walker.WorkRemainingSeconds)
                .EndObject();
        }

        writer.EndArray().Key("wear").BeginArray();
        foreach (Wear wear in transport.Wear)
        {
            writer.BeginObject()
                .Key("active").Bool(wear.Active)
                .Key("dawnActive").Bool(wear.DawnActive)
                .Key("dawnPasses").Number(wear.DawnPasses)
                .Key("highCell").Number(wear.HighCell)
                .Key("lowCell").Number(wear.LowCell)
                .Key("passes").Number(wear.Passes)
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
