using System.Collections.Immutable;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Follows every good of a generated camp, whose households decide for themselves, through its first harvest.</summary>
public class ConservationTests(ITestOutputHelper output)
{
    private const int Width = 64;
    private const int Height = 48;
    private const int Days = 300;

    [Fact]
    public void EveryGramHasOnePlaceAtEveryMidnight()
    {
        TerrainMap map = TerrainGenerator.Generate(42, Width, Height, new TerrainSettings());
        WorldState world = WorldState.CreateFounders(42, map, new TerrainSettings());
        WorldSimulation simulation = WorldSimulation.CreateStandard(world);
        Assert.Equal(12, world.Households.Length);
        Stock opening = WorldState.TotalStock(world.Households);
        WildRules wild = world.Definitions.Catalogue.Wild;
        var jobs = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int day = 1; day <= Days; day++)
        {
            simulation.Run(7);
            CheckMorning(world);
            foreach (Walker walker in world.Transport.Walkers)
            {
                jobs[walker.Activity] = jobs.GetValueOrDefault(walker.Activity) + 1;
            }

            simulation.Run(10);
            Assert.All(world.Transport.Walkers, w => Assert.Equal((WalkStages.Done, Stock.Empty), (w.Stage, w.Cargo)));
            simulation.Run(7);
            Assert.Equal((ulong)day * 24, world.Tick);

            Totals sum = world.Households.Aggregate(Totals.Zero, (total, h) => total + h.Accounts.Lifetime);
            Renewal renewal = world.Environment.Renewals.Lifetime;
            Stock home = WorldState.TotalStock(world.Households);
            Assert.Equal(new Stock(
                opening.Firewood + sum.Extracted.Firewood - (sum.FuelDueGrams - sum.FuelMissingGrams),
                sum.Extracted.Fish - sum.Eaten.Fish - sum.Spoiled.Fish,
                sum.Extracted.ForagedFood - sum.Eaten.ForagedFood - sum.Spoiled.ForagedFood,
                opening.Grain + sum.CutGrams - sum.SeedGrams - sum.Eaten.Grain - sum.Spoiled.Grain - world.Environment.Fields.Sum(f => f.StoredGrams),
                opening.Tools), home);

            // What the listed sites lack is what was taken and has not grown back. A field keeps no forage.
            long Missing(Func<Site, long> amount, Func<Site, long> full) => world.Environment.Sites.Sum(s => full(s) - amount(s));
            Site Full(Site s) => WildStocks.Full(world.Terrain, s.Cell, world.Environment.FieldAt(s.Cell) is not null, wild);
            Assert.Equal(sum.Extracted.Firewood - renewal.TimberGrowthGrams, Missing(s => s.TimberGrams, s => Full(s).TimberGrams));
            Assert.Equal(sum.Extracted.Fish - renewal.FishRenewalGrams, Missing(s => s.FishGrams, s => Full(s).FishGrams));
            Assert.Equal(sum.Extracted.ForagedFood - renewal.ForageRenewalGrams + renewal.ForageRetiredGrams - 48_000L * world.Environment.Fields.Length,
                Missing(s => s.ForageGrams, s => Full(s).ForageGrams));
            CheckMidnight(world);
        }

        output.WriteLine(string.Join(", ", jobs.Select(j => $"{j.Key} {j.Value}")));
        // The sums would mean little if nobody had farmed.
        Assert.All(new[] { Activities.Wood, Activities.Sow, Activities.Tend, Activities.Cut }, job => Assert.True(jobs.GetValueOrDefault(job) > 0, job));
        Assert.True(world.Households.Sum(h => h.Accounts.Lifetime.CutGrams) > 0);
        Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(SaveFiles.RoundTrip(world)));
    }

    /// <summary>Every rule on what may be promised in one morning.</summary>
    private static void CheckMorning(WorldState world)
    {
        ImmutableArray<Walker> walkers = world.Transport.Walkers;
        Assert.Equal(walkers.Length, walkers.Select(w => w.Site).Distinct().Count());
        Assert.Equal(walkers.Length, walkers.Select(w => w.PersonId).Distinct().Count());
        int camp = world.Records.CellOf(world.Settlements[0]);
        foreach (Walker w in walkers)
        {
            Person person = world.People[(int)w.PersonId - 1];
            Assert.True(person.AgeYearsAt(world.Tick) >= 18);
            Assert.InRange(2 * w.EdgeSeconds.Sum(s => (long)s) + w.PlannedWorkSeconds, 1, 28_800);
            Assert.NotEqual(camp, w.Site);
            Field? field = world.Environment.FieldAt(w.Site);
            Assert.True(field is null ? !Activities.IsFieldWork(w.Activity) : field.HouseholdId == person.HouseholdId, $"{w}");
            Assert.InRange(Activities.IsFieldWork(w.Activity) && w.Activity != Activities.Haul ? 1 : w.PlannedUnits, 1, 20_000);
            Site site = WildStocks.At(world.Records, w.Site);
            long stock = w.Activity switch
            {
                Activities.Fish => site.FishGrams,
                Activities.Forage => site.ForageGrams,
                Activities.Wood => site.TimberGrams,
                Activities.Haul => field!.StoredGrams,
                _ => long.MaxValue,
            };
            Assert.InRange(w.PlannedUnits, 1, stock);
            Assert.Equal(w.Activity == Activities.Sow ? new Stock(0, 0, 0, 15 * w.PlannedUnits, 0) : Stock.Empty, w.Cargo);
        }

        foreach (Household home in world.Households)
        {
            int tools = walkers.Count(w => w.Tool && world.People[(int)w.PersonId - 1].HouseholdId == home.Id);
            Assert.InRange(tools, 0, home.Stock.Tools);
        }
    }

    private static void CheckMidnight(WorldState world)
    {
        ulong day = world.Tick / 24;
        Assert.Equal(world.Environment.Fields.Length, world.Environment.Fields.Select(f => f.HouseholdId).Distinct().Count());
        foreach (Household home in world.Households)
        {
            Assert.False(home.Stock.HasNegative);
            foreach (string good in new[] { Goods.Fish, Goods.ForagedFood })
            {
                Assert.Equal(home.Stock[good], home.Lots.Where(l => l.Good == good).Sum(l => l.Grams));
            }

            Assert.All(home.Lots, l => Assert.True(l.Grams > 0 && l.Day + 2 > day));
            Assert.Equal(home.Lots.OrderBy(l => l.Day).ThenBy(l => l.Good, StringComparer.Ordinal), home.Lots);
            Totals today = home.Accounts.Closed[^1].Totals;
            Assert.InRange(today.LabourSeconds, 0, 2 * 28_800);
            Assert.InRange(today.FoodMissingMilli, 0, today.FoodDueMilli);
            Assert.InRange(today.FuelMissingGrams, 0, today.FuelDueGrams);
        }

        WildRules wild = world.Definitions.Catalogue.Wild;
        Assert.All(world.Environment.Sites, s =>
        {
            Site full = WildStocks.Full(world.Terrain, s.Cell, world.Environment.FieldAt(s.Cell) is not null, wild);
            Assert.NotEqual(full, s);
            Assert.InRange(s.FishGrams, 0, full.FishGrams);
            Assert.InRange(s.ForageGrams, 0, full.ForageGrams);
            Assert.InRange(s.TimberGrams, 0, full.TimberGrams);
        });
    }
}
