using System.Collections.Immutable;
using System.Text;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Small hand-built maps for founding, and a second calculation of the rule in docs/founding.md.</summary>
internal static class FoundingMaps
{
    public static readonly CellView Grass = new(100, 120, 800, 600_000, Biomes.Grass, false);
    public static readonly CellView Forest = Grass with { BiomeKey = Biomes.Forest };
    public static readonly CellView Rock = Grass with { BiomeKey = Biomes.Rock };
    public static readonly CellView Lake = Grass with { BiomeKey = Biomes.Lake, IsOpenWater = true };
    public static readonly CellView Sea = new(0, 120, 800, 0, Biomes.Sea, true);

    /// <summary>A 20% slope to a level neighbour, which can be walked but not built on.</summary>
    public static readonly CellView SteepForest = Forest with { ElevationCm = 2_100 };

    /// <summary>The starter values of docs/phase-2-balance.md.</summary>
    public static readonly SiteRules Rules = new(50_000, 200_000, 20);

    /// <summary>One row of cells. The first one drains west, off the map, if it has a flow.</summary>
    public static TerrainMap Row(int meanFlowLps, int dryFlowLps, params CellView[] cells) => TerrainMap.Create(
        cells.Length, 1, cells,
        meanFlowLps == 0 ? null : [new RiverSegment(5_000, 5_000, 0, 5_000, meanFlowLps, dryFlowLps)]);

    /// <summary>The documented small river fixture, where all three cells can hold the camp.</summary>
    public static TerrainMap SmallRiver { get; } = Row(50, 5, Grass, Grass, Forest);

    public static TerrainMap AllSea { get; } = TerrainMap.Create(3, 2, Enumerable.Repeat(Sea, 6));

    /// <summary>Only the first cell is viable. Rock fills the second and the forest is too steep.</summary>
    public static TerrainMap OneSurvivor { get; } = Row(50, 5, Grass, Rock, SteepForest);

    /// <summary>Five lakeside forests with equal scores, in the even columns.</summary>
    public static TerrainMap Tied { get; } = Row(0, 0, Forest, Lake, Forest, Lake, Forest, Lake, Forest, Lake, Forest);

    /// <summary>Column order of the tied forests, from the documented draw.</summary>
    public static int[] TiedOrder(ulong seed) =>
        [.. new[] { 0, 2, 4, 6, 8 }.OrderBy(c => KeyedRandom.Draw(seed, 0, (ulong)c, 7, 1, 0)).ThenBy(c => c)];

    public static WorldState Founded(TerrainMap map, ulong ticks = 0, ulong seed = 42)
    {
        WorldState world = WorldState.CreateFounders(seed, map, null);
        WorldSimulation.CreateStandard(world).Run(ticks);
        return world;
    }

    public static string Text(WorldState world) => Encoding.UTF8.GetString(CanonicalState.Encode(world));

    /// <summary>Walking distance to the nearest walkable forest, settled by repeated relaxation.</summary>
    public static long?[] ForestDistances(TerrainMap map, SiteMap sites)
    {
        int width = map.WidthCells;
        bool[] walkable = [.. Enumerable.Range(0, map.Cells.Length).Select(i => Site(sites, width, i).WalkSeconds is not null)];
        var distances = new long?[map.Cells.Length];
        List<int> frontier = [.. Enumerable.Range(0, distances.Length).Where(i => walkable[i] && map.Cells[i].BiomeKey == Biomes.Forest)];
        for (long distance = 0; frontier.Count > 0; distance += 10_000)
        {
            var next = new List<int>();
            foreach (int i in frontier.Where(i => distances[i] is null))
            {
                distances[i] = distance;
                int column = i % width;
                if (column > 0) { next.Add(i - 1); }
                if (column < width - 1) { next.Add(i + 1); }
                if (i >= width) { next.Add(i - width); }
                if (i + width < distances.Length) { next.Add(i + width); }
            }

            frontier = next.FindAll(i => walkable[i] && distances[i] is null);
        }

        return distances;
    }

    /// <summary>The documented decision, calculated separately from production code except for its Phase 1 inputs.</summary>
    public static FoundingSurvey Expected(ulong seed, TerrainMap map)
    {
        SiteMap sites = SiteMap.Of(map);
        long?[] forests = ForestDistances(map, sites);
        var rejected = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            ["ground"] = 0, ["no-water"] = 0, ["no-wood"] = 0, ["occupied"] = 0, ["water"] = 0,
        };
        var eligible = new List<FoundingCandidate>();
        for (int i = 0; i < forests.Length; i++)
        {
            SiteView site = Site(sites, map.WidthCells, i);
            string biome = map.Cells[i].BiomeKey;
            string? reason = biome is "sea" or "lake" ? "water"
                : biome is "salt-pan" or "rock" or "wetland" || site.WalkSeconds is null || site.Score.GroundPpm == 0 ? "ground"
                : site.Score.WaterPpm == 0 ? "no-water"
                : forests[i] is null or >= 200_000 ? "no-wood"
                : null;
            if (reason is not null)
            {
                rejected[reason]++;
                continue;
            }

            long wood = 1_000_000 - 1_000_000 * Math.Max(0, forests[i]!.Value - 50_000) / 150_000;
            eligible.Add(new FoundingCandidate(
                i % map.WidthCells, i / map.WidthCells, (int)((80L * site.Score.TotalPpm + 20 * wood) / 100),
                site.Score.TotalPpm, site.Score.WaterPpm, site.Score.FoodPpm, site.Score.GroundPpm,
                site.Score.TradePpm, site.Score.FloodRiskPpm, (int)wood, forests[i]!.Value));
        }

        FoundingCandidate[] best = [.. eligible.OrderByDescending(c => c.FoundingPpm)
            .ThenBy(c => KeyedRandom.Draw(seed, 0, (ulong)(c.Row * map.WidthCells + c.Column), 7, 1, 0))
            .ThenBy(c => c.Row * map.WidthCells + c.Column).Take(2)];
        return new FoundingSurvey(
            eligible.Count, rejected.ToImmutableSortedDictionary(StringComparer.Ordinal),
            best.ElementAtOrDefault(0), best.ElementAtOrDefault(1));
    }

    public static void AssertSame(FoundingSurvey expected, FoundingSurvey actual)
    {
        Assert.Equal(expected.Winner, actual.Winner);
        Assert.Equal(expected.RunnerUp, actual.RunnerUp);
        Assert.Equal(expected.EligibleCount, actual.EligibleCount);
        Assert.Equal(expected.Rejected.ToArray(), actual.Rejected.ToArray());
    }

    public static (int Water, int Ground, int Occupied, int NoWater, int NoWood) Counts(FoundingSurvey survey)
    {
        Assert.Equal(["ground", "no-water", "no-wood", "occupied", "water"], survey.Rejected.Keys);
        return (survey.Rejected["water"], survey.Rejected["ground"], survey.Rejected["occupied"],
            survey.Rejected["no-water"], survey.Rejected["no-wood"]);
    }

    public static SiteView Site(SiteMap sites, int width, int index)
    {
        Assert.True(sites.TryCell(index % width, index / width, out SiteView site));
        return site;
    }
}
