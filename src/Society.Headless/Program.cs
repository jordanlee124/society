using System.Globalization;
using Society.Simulation;

const string Usage = """
    Usage:
      Society.Headless [--seed N] [--width N] [--height N] [--ticks N] [--every N] [--dump DIR]
      Society.Headless --compare LEFT RIGHT

      --every N    also report a checkpoint every N ticks (default 0, final tick only)
      --dump DIR   write canonical state for each checkpoint to DIR/tick-N.json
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
catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or IOException)
{
    Console.Error.WriteLine($"error: {error.Message}");
    Console.Error.WriteLine(Usage);
    return 2;
}

static int Simulate(RunOptions options)
{
    // Uniform placeholder terrain until P1.3 supplies the generator.
    var world = new WorldState(options.Seed, TerrainMap.CreateFlat(options.Width, options.Height));
    var simulation = new WorldSimulation(world);
    Console.WriteLine(
        $"rules={SimulationInfo.RulesVersion} seed={options.Seed} width={options.Width} height={options.Height}");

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
    return 0;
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
    IReadOnlyList<string> differences = CanonicalDiff.Compare(File.ReadAllBytes(left), File.ReadAllBytes(right));
    foreach (string line in differences)
    {
        Console.WriteLine(line);
    }

    Console.WriteLine(differences.Count == 0 ? "identical" : $"{differences.Count} difference(s) shown");
    return differences.Count == 0 ? 0 : 1;
}

internal sealed record RunOptions(ulong Seed, int Width, int Height, ulong Ticks, ulong Every, string? DumpDirectory)
{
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
                "--ticks" => options with { Ticks = Unsigned(value) },
                "--every" => options with { Every = Unsigned(value) },
                "--dump" => options with { DumpDirectory = value },
                _ => throw new ArgumentException($"Unknown option {args[i]}."),
            };
        }

        WorldScale.ValidateDimensions(options.Width, options.Height);
        return options;
    }

    private static ulong Unsigned(string value) =>
        ulong.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    private static int Dimension(string value) =>
        int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
