using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>One evaluation of every cell by a founding group. See docs/founding.md, "One decision rule".</summary>
/// <param name="Rejected">A count for each of <see cref="SiteRejections.InOrder"/>, by ordinal key.</param>
public sealed record FoundingSurvey(
    int EligibleCount, ImmutableSortedDictionary<string, int> Rejected,
    FoundingCandidate? Winner, FoundingCandidate? RunnerUp)
{
    /// <summary>Tells this group's tie draws apart from those of any later group.</summary>
    private const ulong FirstGroupSlot = 1;

    /// <param name="occupiedCells">Cell indices of reserved or existing camps.</param>
    public static FoundingSurvey Of(
        ulong seed, TerrainMap terrain, SiteRules rules, IReadOnlySet<int>? occupiedCells = null)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(rules);
        int width = terrain.WidthCells;
        SiteMap map = SiteMap.Of(terrain);
        var sites = new SiteView[terrain.Cells.Length];
        for (int index = 0; index < sites.Length; index++)
        {
            map.TryCell(index % width, index / width, out sites[index]);
        }

        long?[] woodDistances = WoodDistances(terrain, sites);
        Dictionary<string, int> rejected = SiteRejections.InOrder.ToDictionary(reason => reason, _ => 0);
        var eligible = new List<FoundingCandidate>();
        for (int index = 0; index < sites.Length; index++)
        {
            SiteScore score = sites[index].Score;
            long? woodDistance = woodDistances[index];
            string? reason = Rejection(
                terrain.Cells[index], sites[index], occupiedCells?.Contains(index) ?? false, woodDistance, rules);
            if (reason is not null)
            {
                rejected[reason]++;
                continue;
            }

            int woodPpm = WoodPpm(woodDistance!.Value, rules);
            eligible.Add(new FoundingCandidate(
                index % width, index / width, FoundingPpm(score.TotalPpm, woodPpm, rules), score.TotalPpm,
                score.WaterPpm, score.FoodPpm, score.GroundPpm, score.TradePpm, score.FloodRiskPpm,
                woodPpm, woodDistance.Value));
        }

        var (winner, runnerUp) = BestTwo(seed, width, eligible);
        return new FoundingSurvey(
            eligible.Count, rejected.ToImmutableSortedDictionary(StringComparer.Ordinal), winner, runnerUp);
    }

    /// <summary>The first two candidates in rank order, whatever order they are supplied in.</summary>
    public static (FoundingCandidate? Winner, FoundingCandidate? RunnerUp) BestTwo(
        ulong seed, int widthCells, IEnumerable<FoundingCandidate> eligible)
    {
        ArgumentNullException.ThrowIfNull(eligible);
        FoundingCandidate? winner = null;
        FoundingCandidate? runnerUp = null;
        foreach (FoundingCandidate candidate in eligible)
        {
            int order = winner is null ? -1 : CompareRank(seed, widthCells, candidate, winner);
            if (order < 0)
            {
                (winner, runnerUp) = (candidate, winner);
            }
            else if (order > 0 && (runnerUp is null || CompareRank(seed, widthCells, candidate, runnerUp) < 0))
            {
                runnerUp = candidate;
            }
        }

        return (winner, runnerUp);
    }

    /// <summary>Negative if the first candidate ranks above the second.</summary>
    public static int CompareRank(ulong seed, int widthCells, FoundingCandidate first, FoundingCandidate second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (first.FoundingPpm != second.FoundingPpm)
        {
            return second.FoundingPpm.CompareTo(first.FoundingPpm);
        }

        ulong firstCell = CellIndex(first);
        ulong secondCell = CellIndex(second);
        int byDraw = Draw(firstCell).CompareTo(Draw(secondCell));
        return byDraw != 0 ? byDraw : firstCell.CompareTo(secondCell);

        ulong CellIndex(FoundingCandidate candidate) => (ulong)((long)candidate.Row * widthCells + candidate.Column);

        ulong Draw(ulong cell) => KeyedRandom.Draw(seed, 0, cell, RandomDomain.FoundingSiteTies, FirstGroupSlot);
    }

    /// <summary>Full up to the full-credit distance, then falling evenly to zero at the reach.</summary>
    public static int WoodPpm(long distanceCm, SiteRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return (int)(PpmAccrual.Scale - Landscape.Between(distanceCm, rules.WoodFullCreditCm, rules.WoodReachCm));
    }

    public static int FoundingPpm(int geographyPpm, int woodPpm, SiteRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        long weight = rules.WoodWeightPercent;
        return (int)(((100 - weight) * geographyPpm + weight * woodPpm) / 100);
    }

    /// <summary>The first matching reason of <see cref="SiteRejections.InOrder"/>, or null for a viable cell.</summary>
    private static string? Rejection(
        CellView cell, in SiteView site, bool isOccupied, long? woodDistanceCm, SiteRules rules)
    {
        if (cell.IsOpenWater)
        {
            return SiteRejections.Water;
        }

        if (cell.BiomeKey is Biomes.SaltPan or Biomes.Rock or Biomes.Wetland
            || site.WalkSeconds is null || site.Score.GroundPpm == 0)
        {
            return SiteRejections.Ground;
        }

        if (isOccupied)
        {
            return SiteRejections.Occupied;
        }

        if (site.Score.WaterPpm == 0)
        {
            return SiteRejections.NoWater;
        }

        return woodDistanceCm is null || woodDistanceCm >= rules.WoodReachCm ? SiteRejections.NoWood : null;
    }

    /// <summary>Breadth-first walk from every walkable forest cell, or null where no forest can be reached on foot.</summary>
    private static long?[] WoodDistances(TerrainMap terrain, SiteView[] sites)
    {
        int width = terrain.WidthCells;
        var distances = new long?[sites.Length];
        var open = new Queue<int>();
        for (int index = 0; index < sites.Length; index++)
        {
            if (sites[index].WalkSeconds is not null && terrain.Cells[index].BiomeKey == Biomes.Forest)
            {
                distances[index] = 0;
                open.Enqueue(index);
            }
        }

        while (open.TryDequeue(out int index))
        {
            int column = index % width;
            int row = index / width;
            Visit(column, row - 1);
            Visit(column + 1, row);
            Visit(column, row + 1);
            Visit(column - 1, row);

            void Visit(int toColumn, int toRow)
            {
                int neighbour = toRow * width + toColumn;
                if (toColumn >= 0 && toRow >= 0 && toColumn < width && toRow < terrain.HeightCells
                    && sites[neighbour].WalkSeconds is not null && distances[neighbour] is null)
                {
                    distances[neighbour] = distances[index] + WorldScale.CmPerCell;
                    open.Enqueue(neighbour);
                }
            }
        }

        return distances;
    }
}
