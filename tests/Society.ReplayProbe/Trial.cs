using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Society.Simulation;

/// <summary>
/// The two-year acceptance runs of docs/subsistence.md, one generated region at a time. They take too long for the normal
/// tests. Run "trial SEED normal|unsown keyed|dry" for each pair, and "search SEED" for the cost of the morning search.
/// </summary>
internal static class Trial
{
    private const ulong Year = SimulationCalendar.HoursPerYear;
    private const int Cells = 512;

    public static void Run(ulong seed, bool sows, bool isDry, TextWriter output)
    {
        Definitions definitions = isDry
            ? Definitions.Standard with { Rain = (world, start, _) => SimulationCalendar.SeasonAt(start) == Season.Spring ? 50 : Definitions.Standard.WeatherAt(world, start).RainPercent }
            : Definitions.Standard;
        WorldState world = Region(seed, definitions);
        var simulation = new WorldSimulation(world, SubsistenceSystems.Create(new SubsistenceOptions(Sowing: sows)));
        var food = new Need("food", world.Households, t => t.FoodMissingMilli);
        var fuel = new Need("fuel", world.Households, t => t.FuelMissingGrams);
        var delivered = new SortedDictionary<ulong, long>();
        (long Seconds, ulong Day) commute = default;
        while (world.Tick < 2 * Year)
        {
            ImmutableArray<Household> before = world.Households;
            simulation.Step();
            if (world.Tick % SimulationCalendar.HoursPerDay == 0)
            {
                food.Close(world.Households);
                fuel.Close(world.Households);
            }
            else
            {
                // By day, grain at home only rises when somebody brings it back.
                long brought = before.Zip(world.Households, (a, b) => Math.Max(0, b.Stock.Grain - a.Stock.Grain)).Sum();
                if (brought > 0)
                {
                    ulong day = SimulationCalendar.DayAt(world.Tick);
                    delivered[day] = delivered.GetValueOrDefault(day) + brought;
                }
            }

            foreach (Walker walker in world.Transport.DispatchTick == world.Tick ? world.Transport.Walkers : [])
            {
                long seconds = walker.EdgeSeconds.Sum(s => (long)s);
                commute = seconds > commute.Seconds ? (seconds, SimulationCalendar.DayAt(world.Tick)) : commute;
            }

            if (world.Tick % Year == 0)
            {
                output.WriteLine($"trial seed={seed} sowing={(sows ? "normal" : "unsown")} weather={(isDry ? "dry" : "keyed")} tick={world.Tick}");
                Report(world, food, fuel, delivered, commute, output);
            }
        }
    }

    /// <summary>Times the one search that all households share at 07:00 on day 1, on a graph that is already built.</summary>
    public static void Search(ulong seed, TextWriter output)
    {
        const int Warm = 20;
        const int Samples = 200;
        WorldState world = Region(seed, Definitions.Standard);
        if (world.Settlements.IsEmpty)
        {
            output.WriteLine($"search seed={seed} camp=none");
            return;
        }

        WalkingRules rules = world.Definitions.Catalogue.Walking;
        int camp = world.Records.CellOf(world.Settlements[0]);
        long start = Stopwatch.GetTimestamp();
        int cells = CampSearch.Build(world.Terrain, camp, [], rules).Cells.Length;
        double first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var times = new List<double>();
        for (int i = 0; i < Warm + Samples; i++)
        {
            start = Stopwatch.GetTimestamp();
            CampSearch.Build(world.Terrain, camp, [], rules);
            if (i >= Warm)
            {
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        // The camp itself is visited too, but it is not a destination.
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"search seed={seed} visited={cells + 1} searches-per-day=1 samples={Samples} first-ms={first:F2} "
            + $"median-ms={(times[Samples / 2 - 1] + times[Samples / 2]) / 2:F2} p95-ms={times[Samples * 95 / 100 - 1]:F2}"));
        bool optimised = typeof(Catalogue).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .Cast<DebuggableAttribute>().All(a => !a.IsJITOptimizerDisabled);
        output.WriteLine($"machine processors={Environment.ProcessorCount} architecture={RuntimeInformation.ProcessArchitecture} "
            + $"runtime={RuntimeInformation.FrameworkDescription.Replace(' ', '-')} build={(optimised ? "release" : "debug")}");
    }

    private static WorldState Region(ulong seed, Definitions definitions)
    {
        var settings = new TerrainSettings();
        return WorldState.CreateFounders(seed, TerrainGenerator.Generate(seed, Cells, Cells, settings), settings, definitions);
    }

    private static void Report(
        WorldState world, Need food, Need fuel, SortedDictionary<ulong, long> delivered, (long Seconds, ulong Day) commute, TextWriter output)
    {
        Totals sum = world.Households.Aggregate(Totals.Zero, (total, h) => total + h.Accounts.Lifetime);
        food.Report(world, output);
        fuel.Report(world, output);
        Catalogue rules = world.Definitions.Catalogue;
        long sown = sum.SeedGrams / rules.Crop.SeedGramsPerM2;
        long home = world.Households.Sum(h => h.Stock.Grain);
        long atField = world.Environment.Fields.Sum(f => f.StoredGrams);
        int harvests = world.Events.Count(e => e.Kind == SubsistenceEvents.FirstHarvest);
        int failures = world.Events.Count(e => e.Kind == SubsistenceEvents.CropFailed);
        output.WriteLine($"  crop seed-g={sum.SeedGrams} sown-m2={sown} cut-g={sum.CutGrams} uncut-loss-g={sum.UncutLossGrams} "
            + $"fields={world.Environment.Fields.Length} first-harvests={harvests} crop-failures={failures}");
        output.WriteLine($"  grain home-g={home} field-g={atField} spoiled-g={sum.Spoiled.Grain} eaten-g={sum.Eaten.Grain} "
            + $"carried-g={world.Transport.Walkers.Sum(w => w.Cargo.Grain)}");
        long timber = world.Settlements.IsEmpty ? 0 : CampSearch.Build(
                world.Terrain, world.Records.CellOf(world.Settlements[0]), world.Transport.Wear, rules.Walking)
            .Cells.Sum(cell => WildStocks.At(world.Records, cell).TimberGrams);
        output.WriteLine($"  land timber-in-reach-g={timber} longest-commute-s={commute.Seconds} longest-commute-day={commute.Day}");
        for (ulong year = 1; (year - 1) * Year < world.Tick; year++)
        {
            (ulong Day, long Grams)[] days = [.. delivered.Where(d => (d.Key - 1) / 365 + 1 == year).Select(d => (d.Key, d.Value))];
            output.WriteLine($"  delivered year={year} days={days.Length} grams={days.Sum(d => d.Grams)} "
                + $"list={(days.Length == 0 ? "none" : string.Join(',', days.Select(d => $"{d.Day}:{d.Grams}")))}");
        }
    }

    /// <summary>Follows one need through every day, because a household only keeps its latest ones apart.</summary>
    private sealed class Need(string name, ImmutableArray<Household> households, Func<Totals, long> missing)
    {
        private readonly int[] _run = new int[households.Length];
        private readonly int[] _longest = new int[households.Length];
        private readonly int[] _days = new int[households.Length];
        private readonly long[] _missing = new long[households.Length];
        private ulong? _first;

        public void Close(ImmutableArray<Household> now)
        {
            for (int i = 0; i < now.Length; i++)
            {
                DayEntry<Totals> day = now[i].Accounts.Closed[^1];
                long amount = missing(day.Totals);
                _run[i] = amount > 0 ? _run[i] + 1 : 0;
                _longest[i] = Math.Max(_longest[i], _run[i]);
                _days[i] += amount > 0 ? 1 : 0;
                _missing[i] += amount;
                _first ??= amount > 0 ? day.Day : null;
            }
        }

        public void Report(WorldState world, TextWriter output)
        {
            int Count(string kind) => world.Events.Count(e => e.Kind == kind && e.Reason == name);
            output.WriteLine($"  {name} first-short-day={_first?.ToString(CultureInfo.InvariantCulture) ?? "none"} "
                + $"households-affected={_days.Count(d => d > 0)} household-days-short={_days.Sum()} missing={_missing.Sum()} "
                + $"longest-run-days={_longest.DefaultIfEmpty().Max()} "
                + $"starts={Count(SubsistenceEvents.ShortageStarted)} ends={Count(SubsistenceEvents.ShortageEnded)}");
        }
    }
}
