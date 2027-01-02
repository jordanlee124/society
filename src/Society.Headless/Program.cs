using System.Globalization;
using System.Text;
using System.Text.Json;
using Society.Simulation;

const string Usage = """
    Usage:
      Society.Headless [--seed N] [--width N] [--height N] [--coast on|off]
                       [--scenario founders|terrain]
                       [--ticks N] [--every N] [--dump DIR] [--save FILE] [QUERY]
      Society.Headless --fixture tiny [--ticks N] [--every N] [--dump DIR] [--save FILE] [QUERY]
      Society.Headless --load FILE [--ticks N] [--every N] [--dump DIR] [--save FILE] [QUERY]
      Society.Headless --compare LEFT RIGHT

      --coast      give one side of the generated map a coastline (default on)
      --scenario founders
                   start with a group that surveys the map and makes camp, if any site is viable
      --scenario terrain
                   start with bare land (the default)
      --ticks N    advance to tick N (default 0, or the saved tick after --load)
      --every N    also report a checkpoint every N ticks from the start (default 0, final tick only)
      --dump DIR   write canonical state for each checkpoint to DIR/tick-N.json
      --save FILE  save the world at the final tick
      --load FILE  continue a saved world
      --cell C,R   QUERY: print a cell, its season, its wild stock and any field by column and row at the final tick
      --at-cm X,Y  QUERY: print the cell containing a position in centimetres
      --founding   QUERY: print the founding choice, its evidence and the current totals
      --person ID  QUERY: print a person's stage, trip, cargo and time budget
      --household ID
                   QUERY: print a household's stores, needs, field, open shortages and totals
      --compare    list differing fields between two dumped states (exit 1 if any)
    """;

try
{
    if (args is ["--compare", var left, var right])
    {
        return Compare(left, right);
    }

    return Simulate(RunOptions.Parse(args));
}
catch (SaveException error)
{
    Console.Error.WriteLine($"error: {error.Message}");
    Console.Error.WriteLine(SaveErrors.ActionFor(error.Code));
    return 2;
}
catch (InvalidOperationException error) when (args.Contains("--load"))
{
    // The save waits on work that only the program that wrote it can do.
    Console.Error.WriteLine($"error: {error.Message}");
    return 2;
}
catch (Exception error) when (error is ArgumentException or FormatException or OverflowException
    or IOException or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine($"error: {error.Message}");
    Console.Error.WriteLine(Usage);
    return 2;
}

static int Simulate(RunOptions options)
{
    WorldState world = options.LoadFile is { } file ? Load(file)
        : options.UseFixture ? WorldFixtures.CreateTinyWorld()
        : options.HasFounders ? WorldState.CreateFounders(
            options.Seed, TerrainGenerator.Generate(options.Seed, options.Width, options.Height, options.Settings), options.Settings)
        : WorldState.Generate(options.Seed, options.Width, options.Height, options.Settings);
    ulong target = options.Ticks ?? world.Tick;
    if (target < world.Tick)
    {
        throw new ArgumentException($"The save is already at tick {world.Tick}, after the target {target}.");
    }

    WorldSimulation simulation = WorldSimulation.CreateStandard(world);
    if (options.LoadFile is { } loaded && (target > world.Tick || options.SaveFile is not null) && simulation.UnsupportedKinds() is { Count: > 0 } kinds)
    {
        OfferBackup(new SaveSlot(loaded));
        throw new SaveException(SaveErrors.InvalidState,
            $"core: this runner cannot resolve the save's queued {string.Join(", ", kinds)}. It can inspect tick {world.Tick}, but not advance or save it.");
    }

    Console.WriteLine(
        $"rules={SimulationInfo.RulesVersion} seed={world.Seed} width={world.Terrain.WidthCells} height={world.Terrain.HeightCells} "
            + $"terrain={Encoding.UTF8.GetString(TerrainSummary.Encode(world.Terrain))}");

    while (world.Tick < target)
    {
        ulong remaining = target - world.Tick;
        simulation.Run(options.Every == 0 ? remaining : Math.Min(options.Every, remaining));
        if (world.Tick < target)
        {
            Report(world, options.DumpDirectory);
        }
    }

    Report(world, options.DumpDirectory);
    if (options.SaveFile is { } saveFile)
    {
        new SaveSlot(saveFile).Write(world);
        Console.WriteLine($"saved={saveFile} tick={world.Tick}");
    }

    IWorldView view = new WorldHost(simulation).Current;
    if (options.Cell is var (column, row))
    {
        PrintCell(world.Terrain, view, column, row);
    }

    if (options.AtCm is var (x, y))
    {
        if (view.TryCellAtCm(x, y, out int foundColumn, out int foundRow))
        {
            PrintCell(world.Terrain, view, foundColumn, foundRow);
        }
        else
        {
            Console.WriteLine($"position={x},{y} outside");
        }
    }

    if (options.Founding)
    {
        PrintFounding(view);
    }

    if (options.Person is { } person)
    {
        PrintPerson(view, person);
    }

    if (options.Household is { } household)
    {
        PrintHousehold(view, household);
    }

    return 0;
}

static WorldState Load(string file)
{
    var slot = new SaveSlot(file);
    try
    {
        return slot.Read();
    }
    catch (SaveException)
    {
        OfferBackup(slot);
        throw;
    }
}

static void OfferBackup(SaveSlot slot)
{
    if (slot.BackupTick() is { } tick)
    {
        Console.Error.WriteLine($"A backup of tick {tick} can be loaded from {slot.BackupPath}");
    }
}

static void PrintCell(TerrainMap terrain, IWorldView view, int column, int row)
{
    Console.WriteLine(view.TryCell(column, row, out CellView cell)
        ? $"cell={column},{row} tick={view.Tick} elevationCm={cell.ElevationCm} temperatureDeciC={cell.TemperatureDeciC} "
            + $"annualRainMm={cell.AnnualRainMm} fertilityPpm={cell.FertilityPpm} biome={cell.BiomeKey} "
            + $"openWater={(cell.IsOpenWater ? "true" : "false")}"
        : $"cell={column},{row} outside");
    if (!SiteMap.Of(terrain).TryCell(column, row, out SiteView site) || !view.TrySite(column, row, out SiteStockView? wild))
    {
        return;
    }

    WeatherView weather = view.Weather;
    Console.WriteLine($"season={weather.Season.ToString().ToLowerInvariant()} startTick={weather.StartTick} rainPercent={weather.RainPercent} "
        + $"temperatureDeciC={weather.TemperatureDeciC(cell)} rainMm={weather.RainMm(cell)}");
    Console.WriteLine($"wild fish={wild.Now.FishGrams}/{wild.Full.FishGrams} forage={wild.Now.ForageGrams}/{wild.Full.ForageGrams} "
        + $"timber={wild.Now.TimberGrams}/{wild.Full.TimberGrams}");
    Console.WriteLine(Field(wild.Field));

    string deposits = string.Join(',', terrain.Deposits
        .Where(d => d.Column == column && d.Row == row)
        .Select(d => $"{d.ResourceKey}:{d.RemainingGrams}"));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"site={column},{row} slopePpm={site.SlopePpm} catchmentCells={site.CatchmentCells} "
        + $"waterDepthCm={site.WaterDepthCm} river={site.River?.ToString() ?? "none"} "
        + $"meanFlowLps={site.MeanFlowLps} dryFlowLps={site.DryFlowLps} "
        + $"freshwaterCm={Optional(site.FreshwaterDistanceCm)} seasonalWaterCm={Optional(site.SeasonalWaterDistanceCm)} "
        + $"walkSeconds={Optional(site.WalkSeconds)} crossing={site.Crossing} floodplain={Flag(site.IsFloodplain)} "
        + $"navigable={Flag(site.IsNavigable)} harbour={Flag(site.IsHarbour)} "
        + $"suitable={Flag(site.Score.IsSuitable)} scorePpm={site.Score.TotalPpm} waterPpm={site.Score.WaterPpm} "
        + $"foodPpm={site.Score.FoodPpm} groundPpm={site.Score.GroundPpm} tradePpm={site.Score.TradePpm} "
        + $"floodRiskPpm={site.Score.FloodRiskPpm} deposit={(deposits.Length > 0 ? deposits : "none")}"));

    static string Optional(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "none";
    static string Flag(bool value) => value ? "true" : "false";
}

static void PrintFounding(IWorldView view)
{
    if (view.Founding is not { } founding)
    {
        Console.WriteLine("founding=no-attempt");
        return;
    }

    HistoryEvent start = founding.Event;
    var facts = (FoundingFacts)start.Facts!;
    string camp = start.Cell is var (column, row) ? $"{column},{row}" : "none";
    Console.WriteLine($"founding={start.Kind} reason={start.Reason} tick={start.Tick} "
        + $"settlement={(start.Subject.IsAbsent ? "none" : start.Subject.Id)} cell={camp} eligible={facts.EligibleCount}");
    Console.WriteLine($"rejected {string.Join(' ', SiteRejections.InOrder.Select(reason => $"{reason}={facts.Rejected[reason]}"))}");
    Console.WriteLine($"opening {facts.OpeningStock}");
    Console.WriteLine($"winner={Candidate(facts.Winner)}");
    Console.WriteLine($"runnerUp={Candidate(facts.RunnerUp)}");
    Console.WriteLine($"current tick={view.Tick} settlements={founding.Settlements.Count} households={founding.Households.Count} "
        + $"people={founding.People.Count} {WorldState.TotalStock(founding.Households)}");

    static string Candidate(FoundingCandidate? site) => site is null ? "none"
        : $"{site.Column},{site.Row} foundingPpm={site.FoundingPpm} geographyPpm={site.GeographyPpm} waterPpm={site.WaterPpm} "
            + $"foodPpm={site.FoodPpm} groundPpm={site.GroundPpm} tradePpm={site.TradePpm} floodRiskPpm={site.FloodRiskPpm} "
            + $"woodPpm={site.WoodPpm} woodDistanceCm={site.WoodDistanceCm}";
}

static void PrintPerson(IWorldView view, ulong id)
{
    DispatchView dispatch = view.Dispatch;
    Console.WriteLine($"dispatch={dispatch.Outcome} tick={view.Tick} dispatchTick={dispatch.Tick?.ToString(CultureInfo.InvariantCulture) ?? "none"} "
        + $"walkers={(dispatch.WalkerIds.IsEmpty ? "none" : string.Join(',', dispatch.WalkerIds))}");
    if (!view.TryPerson(id, out PersonView? person))
    {
        Console.WriteLine($"person={id} absent");
        return;
    }

    Console.WriteLine($"person={id} stage={person.Stage} position={person.Person.XCm},{person.Person.YCm} "
        + $"household={person.Person.HouseholdId} camp={person.Camp.Column},{person.Camp.Row}");
    if (person.Walk is not { } walk)
    {
        Console.WriteLine("walk=none");
        return;
    }

    Console.WriteLine($"walk={walk.DestinationColumn},{walk.DestinationRow} activity={walk.Activity} departTick={walk.DepartTick} "
        + $"planned={walk.PlannedUnits} done={walk.DoneUnits} tool={(walk.Tool ? "true" : "false")} "
        + $"route={Points(walk.Route)} remaining={Points(walk.Remaining)}");
    Console.WriteLine($"carried {walk.Cargo}");
    Console.WriteLine($"seconds outward={walk.OutwardSeconds} work={walk.WorkSeconds} trip={walk.TripSeconds} "
        + $"travelled={walk.TravelledSeconds} worked={walk.WorkedSeconds} used={walk.UsedSeconds} left={walk.LeftSeconds} daily={walk.DailySeconds}");

    static string Points(IReadOnlyCollection<PointCm> points) =>
        points.Count == 0 ? "none" : string.Join(';', points.Select(p => $"{p.XCm},{p.YCm}"));
}

static void PrintHousehold(IWorldView view, ulong id)
{
    if (!view.TryHousehold(id, out HouseholdView? home))
    {
        Console.WriteLine($"household={id} absent");
        return;
    }

    Household household = home.Household;
    Totals all = household.Accounts.Lifetime;
    Console.WriteLine($"household={id} tick={view.Tick} members={string.Join(',', home.Members)} {household.Stock}");
    Console.WriteLine($"protectedSeed={home.ProtectedSeedGrams} foodMilli={home.FoodMilli} foodNeedMilli={home.Need.FoodMilli} "
        + $"fuelNeed={home.Need.FuelGrams} foodDays={Days(home.FoodTenthDays)} fuelDays={Days(home.FuelTenthDays)}");
    Console.WriteLine($"carried {home.Carried}");
    Console.WriteLine(Field(home.Field));
    Console.WriteLine($"foodGap={Shortage(household.FoodGap)} fuelGap={Shortage(household.FuelGap)}");
    Console.WriteLine($"lifetime foodDueMilli={all.FoodDueMilli} foodMissingMilli={all.FoodMissingMilli} fuelDue={all.FuelDueGrams} "
        + $"fuelMissing={all.FuelMissingGrams} labourSeconds={all.LabourSeconds} travelSeconds={all.TravelSeconds} "
        + $"seed={all.SeedGrams} cut={all.CutGrams} uncut={all.UncutLossGrams}");
    Console.WriteLine($"extracted {all.Extracted}");
    Console.WriteLine($"eaten {all.Eaten}");
    Console.WriteLine($"spoiled {all.Spoiled}");

    static string Days(long tenths) => $"{tenths / 10}.{tenths % 10}";

    static string Shortage(Gap? gap) => gap is null ? "none"
        : $"firstDay:{gap.FirstDay},shortDays:{gap.ShortDays},missing:{gap.Missing},event:{gap.StartEventId}";
}

static string Field(FieldView? view) => view is not { Field: var field } ? "field=none"
    : $"field={view.Column},{view.Row} owner={field.HouseholdId} sownM2={field.SownM2} tendedM2={field.TendedM2} cutM2={field.CutM2} targetM2={view.TargetM2} "
        + $"springRainPercent={field.SpringRainPercent?.ToString(CultureInfo.InvariantCulture) ?? "none"} ripe={field.RipeGrams} stored={field.StoredGrams}";

static void Report(WorldState world, string? dumpDirectory)
{
    StateDigests digests = CanonicalState.Digest(world);
    string subsystems = string.Join(' ', digests.Subsystems.Select(s => $"{s.Key}={s.Value}"));
    Console.WriteLine($"tick={digests.Tick} root={digests.Root} {subsystems}");
    if (dumpDirectory is not null)
    {
        Directory.CreateDirectory(dumpDirectory);
        File.WriteAllBytes(Path.Combine(dumpDirectory, $"tick-{digests.Tick}.json"), CanonicalState.Encode(world));
    }
}

static int Compare(string left, string right)
{
    byte[] leftBytes = File.ReadAllBytes(left);
    byte[] rightBytes = File.ReadAllBytes(right);
    if (leftBytes.AsSpan().SequenceEqual(rightBytes))
    {
        // Equal bytes may still be truncated. Validate once without building two large DOMs.
        var reader = new Utf8JsonReader(leftBytes);
        while (reader.Read())
        {
            reader.Skip();
        }

        Console.WriteLine("identical");
        return 0;
    }

    IReadOnlyList<string> differences = CanonicalDiff.Compare(leftBytes, rightBytes);
    foreach (string line in differences)
    {
        Console.WriteLine(line);
    }

    Console.WriteLine(differences.Count == 0
        ? "fields match but bytes differ, so at least one file is not canonical"
        : $"{differences.Count} difference(s) shown");
    return 1;
}

internal sealed record RunOptions(ulong Seed, int Width, int Height, ulong? Ticks, ulong Every, string? DumpDirectory)
{
    public TerrainSettings Settings { get; private init; } = new();

    public bool UseFixture { get; private init; }

    public bool HasFounders { get; private init; }

    public bool Founding { get; private init; }

    public ulong? Person { get; private init; }

    public ulong? Household { get; private init; }

    public string? LoadFile { get; private init; }

    public string? SaveFile { get; private init; }

    public (int Column, int Row)? Cell { get; private init; }

    public (long X, long Y)? AtCm { get; private init; }

    public static RunOptions Parse(string[] args)
    {
        var options = new RunOptions(0, WorldScale.RegionCellsPerSide, WorldScale.RegionCellsPerSide, null, 0, null);
        bool describesWorld = false;
        for (int i = 0; i < args.Length; i += 2)
        {
            if (args[i] == "--founding")
            {
                // The only option without a value.
                options = options with { Founding = true };
                i--;
                continue;
            }

            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"{args[i]} needs a value.");
            }

            string value = args[i + 1];
            describesWorld |= args[i] is "--seed" or "--width" or "--height" or "--coast" or "--scenario";
            options = args[i] switch
            {
                "--seed" => options with { Seed = Unsigned(value) },
                "--width" => options with { Width = Dimension(value) },
                "--height" => options with { Height = Dimension(value) },
                "--coast" => options with
                {
                    Settings = new TerrainSettings(value switch
                    {
                        "on" => true,
                        "off" => false,
                        _ => throw new ArgumentException($"--coast takes on or off, not '{value}'."),
                    }),
                },
                "--ticks" => options with { Ticks = Unsigned(value) },
                "--every" => options with { Every = Unsigned(value) },
                "--dump" => options with { DumpDirectory = value },
                "--save" => options with { SaveFile = value },
                "--load" => options with { LoadFile = value },
                "--fixture" when value == "tiny" => options with { UseFixture = true },
                "--fixture" => throw new ArgumentException($"Unknown fixture {value}."),
                "--scenario" when value is "founders" or "terrain" => options with { HasFounders = value == "founders" },
                "--scenario" => throw new ArgumentException($"Unknown scenario {value}."),
                "--cell" => options with { Cell = CellIndex(Pair(value)) },
                "--person" => options with { Person = Unsigned(value) },
                "--household" => options with { Household = Unsigned(value) },
                "--at-cm" => options with { AtCm = Pair(value) },
                _ => throw new ArgumentException($"Unknown option {args[i]}."),
            };
        }

        if (options.LoadFile is not null && (options.UseFixture || describesWorld))
        {
            throw new ArgumentException("A save has its own seed, dimensions, terrain and settlers. Use --load without them.");
        }

        if (options.UseFixture && describesWorld)
        {
            throw new ArgumentException("A fixture has its own seed, dimensions and terrain, and no settlers.");
        }

        WorldScale.ValidateDimensions(options.Width, options.Height);
        return options;
    }

    private static (long First, long Second) Pair(string value) =>
        value.Split(',') is [var first, var second]
            ? (Signed(first), Signed(second))
            : throw new ArgumentException($"Expected two comma-separated integers, not '{value}'.");

    private static (int Column, int Row) CellIndex((long First, long Second) pair) =>
        checked(((int)pair.First, (int)pair.Second));

    private static long Signed(string value) =>
        long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static ulong Unsigned(string value) =>
        ulong.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    private static int Dimension(string value) =>
        int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
