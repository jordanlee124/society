namespace Society.Simulation;

/// <summary>What one cell offers a settlement, route or workplace.</summary>
/// <param name="CatchmentCells">Land cells draining through this one, a proxy for river flow. 100 make a river.</param>
/// <param name="WaterDepthCm">Depth of open water, or zero on land.</param>
/// <param name="FreshwaterDistanceCm">
/// Walking distance to the nearest cell with a river or beside a lake. Null in open water, on ground too steep to
/// walk, or where no such cell can be reached on foot.
/// </param>
/// <param name="WalkSeconds">
/// Time to walk 100 m across the cell without a path, or null in open water or on ground too steep to walk.
/// A river adds nothing here. Charge for crossing one only when a journey does.
/// </param>
/// <param name="IsFloodplain">Low land beside a lake or sizeable river.</param>
/// <param name="IsNavigable">Open water at least 2 m deep, or a river with a catchment of at least 100 km².</param>
/// <param name="IsHarbour">Walkable land beside sheltered sea.</param>
/// <param name="IsHardCrossing">A river that is navigable or runs through steep ground.</param>
public readonly record struct SiteView(
    long SlopePpm, int CatchmentCells, int WaterDepthCm, long? FreshwaterDistanceCm, int? WalkSeconds,
    bool IsFloodplain, bool IsNavigable, bool IsHarbour, bool IsHardCrossing);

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
            sites[index] = new SiteView(
                slope, drainage.Catchments[index], depth, freshwater[index], walk[index],
                floodplains[index] && !cell.IsOpenWater,
                depth >= NavigableDepthCm || bigRiver,
                walk[index] is not null && IsHarbour(terrain, index % width, index / width),
                bigRiver || (river[index] && slope >= HardCrossingSlopePpm));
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
