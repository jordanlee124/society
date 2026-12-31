namespace Society.Simulation;

/// <summary>What a traveller on foot meets in a cell with a river.</summary>
public enum RiverCrossing
{
    /// <summary>No river, or only a dry bed.</summary>
    None,

    /// <summary>Flowing water that can be waded.</summary>
    Ford,

    /// <summary>Too wide or too steep to wade. Needs a bridge or boat.</summary>
    Hard,
}

/// <summary>
/// How well a cell suits a settlement, judged on geography alone. Each part runs from zero to one million.
/// Founders add their own priorities, occupied land and threats.
/// </summary>
/// <param name="WaterPpm">Falls from full at reliable fresh water to zero 2 km away. Seasonal water does not count.</param>
/// <param name="FoodPpm">Soil fertility.</param>
/// <param name="GroundPpm">Falls from full on slopes of 2% to zero at 15%.</param>
/// <param name="TradePpm">Falls from full at a navigable river or harbour to zero 5 km away.</param>
/// <param name="FloodRiskPpm">Full on a floodplain. Counts against the site.</param>
public readonly record struct SiteScore(int WaterPpm, int FoodPpm, int GroundPpm, int TradePpm, int FloodRiskPpm)
{
    /// <summary>Whether the cell has reliable water within 2 km and ground that can be built on.</summary>
    public bool IsSuitable => WaterPpm > 0 && GroundPpm > 0;

    /// <summary>Weighted total, or zero for an unsuitable cell.</summary>
    public int TotalPpm => IsSuitable
        ? (int)Math.Max(0, (30L * WaterPpm + 30L * FoodPpm + 20L * GroundPpm + 20L * TradePpm - 15L * FloodRiskPpm) / 100)
        : 0;
}

/// <summary>What one cell offers a settlement, route or workplace.</summary>
/// <param name="CatchmentCells">Land cells draining through this one.</param>
/// <param name="WaterDepthCm">Depth of open water, or zero on land.</param>
/// <param name="River">The channel starting in this cell, or null. Read from the saved river segments.</param>
/// <param name="MeanFlowLps">Mean flow of that channel in litres per second, or zero.</param>
/// <param name="DryFlowLps">Its flow in the dry season.</param>
/// <param name="FreshwaterDistanceCm">
/// Walking distance to the nearest cell with a permanent river or beside a lake. Null in open water, on ground too
/// steep to walk, or where no such cell can be reached on foot.
/// </param>
/// <param name="SeasonalWaterDistanceCm">
/// The same, counting seasonal streams too. Never treat it as a year-round supply.
/// </param>
/// <param name="WalkSeconds">
/// Time to walk 100 m across the cell without a path, or null in open water or on ground too steep to walk.
/// A river adds nothing here. Charge for crossing one only when a journey does.
/// </param>
/// <param name="IsFloodplain">Low land beside a lake or a river of at least 100 litres per second.</param>
/// <param name="IsNavigable">Open water at least 2 m deep, or a gentle river deep enough for boats all year.</param>
/// <param name="IsHarbour">Walkable land beside sheltered sea.</param>
public readonly record struct SiteView(
    long SlopePpm, int CatchmentCells, int WaterDepthCm, RiverRegime? River, int MeanFlowLps, int DryFlowLps,
    long? FreshwaterDistanceCm, long? SeasonalWaterDistanceCm, int? WalkSeconds, RiverCrossing Crossing,
    bool IsFloodplain, bool IsNavigable, bool IsHarbour, SiteScore Score);

/// <summary>
/// Site data for every cell. Everything here follows from the terrain map, so it is rebuilt instead of saved.
/// </summary>
public sealed class SiteMap
{
    /// <summary>Steeper ground, above 60%, cannot be walked.</summary>
    public const long MaxWalkableSlopePpm = 600_000;

    private const int LevelWalkSeconds = 72; // 5 km/h
    private const int NavigableDepthCm = 200;
    private const int NavigableRiverCells = 10_000;
    private const long HardCrossingSlopePpm = 150_000;
    private const int ShelterCells = 20;

    private static readonly (int X, int Y)[] Orthogonal = Drainage.Neighbours[..4];

    private readonly TerrainMap _terrain;
    private readonly SiteView[] _sites;

    private SiteMap(TerrainMap terrain, SiteView[] sites)
    {
        _terrain = terrain;
        _sites = sites;
    }

    public static SiteMap Of(TerrainMap terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        int width = terrain.WidthCells;
        int[] elevations = [.. terrain.Cells.Select(c => c.ElevationCm)];
        Drainage drainage = Drainage.Of(terrain);
        bool[] floodplains = drainage.Floodplains(elevations);
        var river = new bool[elevations.Length];
        foreach (RiverSegment segment in terrain.Rivers)
        {
            river[(int)(segment.Y1Cm / WorldScale.CmPerCell) * width + (int)(segment.X1Cm / WorldScale.CmPerCell)] = true;
        }

        var walk = new int?[elevations.Length];
        for (int index = 0; index < walk.Length; index++)
        {
            walk[index] = WalkSeconds(terrain.Cells[index], terrain.SlopePpm(index % width, index / width));
        }

        long?[] freshwater = FreshwaterDistances(terrain, river, walk);
        var sites = new SiteView[elevations.Length];
        for (int index = 0; index < sites.Length; index++)
        {
            CellView cell = terrain.Cells[index];
            long slope = terrain.SlopePpm(index % width, index / width);
            int depth = cell.IsOpenWater ? Math.Max(0, drainage.SurfacesCm[index] - elevations[index]) : 0;
            bool bigRiver = river[index] && drainage.Catchments[index] >= NavigableRiverCells;
            sites[index] = default; // Placeholder until Hydrology.
        }

        return new SiteMap(terrain, sites);
    }

    public bool TryCell(int column, int row, out SiteView value)
    {
        if (!_terrain.TryCell(column, row, out _))
        {
            value = default;
            return false;
        }

        value = _sites[row * _terrain.WidthCells + column];
        return true;
    }

    /// <summary>Cover sets the pace on level ground. A slope of 25% doubles the time.</summary>
    private static int? WalkSeconds(CellView cell, long slopePpm)
    {
        if (cell.IsOpenWater || slopePpm > MaxWalkableSlopePpm)
        {
            return null;
        }

        long coverPercent = cell.BiomeKey switch
        {
            Biomes.Grass => 100,
            Biomes.Tundra => 120,
            Biomes.Forest => 130,
            Biomes.Desert => 140,
            Biomes.Rock => 150,
            Biomes.Wetland => 250,
            _ => throw new ArgumentException($"No walking pace for biome '{cell.BiomeKey}'."),
        };
        return (int)(LevelWalkSeconds * coverPercent * (PpmAccrual.Scale + 4 * slopePpm) / (100 * PpmAccrual.Scale));
    }

    /// <summary>Breadth-first walk from every freshwater cell over walkable land.</summary>
    private static long?[] FreshwaterDistances(TerrainMap terrain, bool[] river, int?[] walk)
    {
        int width = terrain.WidthCells;
        var distances = new long?[walk.Length];
        var open = new Queue<int>();
        for (int index = 0; index < walk.Length; index++)
        {
            if (walk[index] is not null && (river[index] || HasNeighbour(terrain, index, Biomes.Lake)))
            {
                distances[index] = 0;
                open.Enqueue(index);
            }
        }

        while (open.TryDequeue(out int index))
        {
            foreach (var (x, y) in Orthogonal)
            {
                int column = index % width + x;
                int row = index / width + y;
                int neighbour = row * width + column;
                if (terrain.TryCell(column, row, out _) && walk[neighbour] is not null && distances[neighbour] is null)
                {
                    distances[neighbour] = distances[index] + WorldScale.CmPerCell;
                    open.Enqueue(neighbour);
                }
            }
        }

        return distances;
    }

    private static bool HasNeighbour(TerrainMap terrain, int index, string biomeKey)
    {
        foreach (var (x, y) in Orthogonal)
        {
            if (terrain.TryCell(index % terrain.WidthCells + x, index / terrain.WidthCells + y, out CellView cell)
                && cell.BiomeKey == biomeKey)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A neighbouring sea cell is sheltered when at least three of the four directions from it meet land within
    /// 2 km. The map edge counts as open sea.
    /// </summary>
    private static bool IsHarbour(TerrainMap terrain, int column, int row)
    {
        foreach (var (x, y) in Orthogonal)
        {
            if (terrain.TryCell(column + x, row + y, out CellView cell) && cell.BiomeKey == Biomes.Sea
                && Orthogonal.Count(d => MeetsLand(column + x, row + y, d.X, d.Y)) >= 3)
            {
                return true;
            }
        }

        return false;

        bool MeetsLand(int fromColumn, int fromRow, int x, int y)
        {
            for (int step = 1; step <= ShelterCells; step++)
            {
                if (!terrain.TryCell(fromColumn + x * step, fromRow + y * step, out CellView cell))
                {
                    return false;
                }

                if (cell.BiomeKey != Biomes.Sea)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
