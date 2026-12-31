using System.Globalization;
using System.Text;
using System.Text.Json;
using Society.Simulation;

const string Usage = """
    Usage:
      Society.Headless [--seed N] [--width N] [--height N] [--coast on|off]
                       [--ticks N] [--every N] [--dump DIR] [QUERY]
      Society.Headless --fixture tiny [--ticks N] [--every N] [--dump DIR] [QUERY]
      Society.Headless --compare LEFT RIGHT

      --coast      give one side of the generated map a coastline (default on)
      --every N    also report a checkpoint every N ticks (default 0, final tick only)
      --dump DIR   write canonical state for each checkpoint to DIR/tick-N.json
      --cell C,R   QUERY: print a cell and its site data by column and row at the final tick
      --at-cm X,Y  QUERY: print the cell containing a position in centimetres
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
catch (Exception error) when (error is ArgumentException or FormatException or OverflowException
    or IOException or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine($"error: {error.Message}");
    Console.Error.WriteLine(Usage);
    return 2;
}

static int Simulate(RunOptions options)
{
    WorldState world = options.UseFixture
        ? WorldFixtures.CreateTinyWorld()
        : WorldState.Generate(options.Seed, options.Width, options.Height, options.Settings);
    var simulation = new WorldSimulation(world);
    Console.WriteLine(
        $"rules={SimulationInfo.RulesVersion} seed={world.Seed} width={world.Terrain.WidthCells} height={world.Terrain.HeightCells} "
            + $"terrain={Encoding.UTF8.GetString(TerrainSummary.Encode(world.Terrain))}");

    while (world.Tick < options.Ticks)
    {
        ulong remaining = options.Ticks - world.Tick;
        simulation.Run(options.Every == 0 ? remaining : Math.Min(options.Every, remaining));
        if (world.Tick < options.Ticks)
        {
            Report(world, options.DumpDirectory);
        }
    }

    Report(world, options.DumpDirectory);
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

    return 0;
}

static void PrintCell(TerrainMap terrain, IWorldView view, int column, int row)
{
    Console.WriteLine(view.TryCell(column, row, out CellView cell)
        ? $"cell={column},{row} tick={view.Tick} elevationCm={cell.ElevationCm} temperatureDeciC={cell.TemperatureDeciC} "
            + $"annualRainMm={cell.AnnualRainMm} fertilityPpm={cell.FertilityPpm} biome={cell.BiomeKey} "
            + $"openWater={(cell.IsOpenWater ? "true" : "false")}"
        : $"cell={column},{row} outside");
    if (!SiteMap.Of(terrain).TryCell(column, row, out SiteView site))
    {
        return;
    }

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

internal sealed record RunOptions(ulong Seed, int Width, int Height, ulong Ticks, ulong Every, string? DumpDirectory)
{
    public TerrainSettings Settings { get; private init; } = new();

    public bool UseFixture { get; private init; }

    public (int Column, int Row)? Cell { get; private init; }

    public (long X, long Y)? AtCm { get; private init; }

    public static RunOptions Parse(string[] args)
    {
        var options = new RunOptions(0, 512, 512, 0, 0, null);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"{args[i]} needs a value.");
            }

            string value = args[i + 1];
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
                "--fixture" when value == "tiny" => options with { UseFixture = true },
                "--fixture" => throw new ArgumentException($"Unknown fixture {value}."),
                "--cell" => options with { Cell = CellIndex(Pair(value)) },
                "--at-cm" => options with { AtCm = Pair(value) },
                _ => throw new ArgumentException($"Unknown option {args[i]}."),
            };
        }

        if (options.UseFixture && args.Any(a => a is "--seed" or "--width" or "--height" or "--coast"))
        {
            throw new ArgumentException("A fixture has its own seed, dimensions and terrain.");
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
