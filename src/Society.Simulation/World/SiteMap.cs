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
/// <param name="GroundPpm">Falls from full on slopes of 2% to zero at 15%. None on a salt pan.</param>
/// <param name="TradePpm">Falls from full at a navigable river, navigable lake or sheltered harbour to zero 5 km away. Open coast alone gives none.</param>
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
    private const int NavigableDryFlowLps = 2_000;
    private const long NavigableFallPpm = 10_000;
    private const int HardCrossingWidthCm = 1_000;
    private const long HardCrossingSlopePpm = 150_000;
    private const int ShelterCells = 20;
    private const long WaterReachCm = 200_000;
    private const long TradeReachCm = 500_000;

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
        RiverSegment?[] rivers = drainage.BySource(terrain.Rivers);
        Floodplain[] floodplains = drainage.Floodplains(
            elevations, rivers, [.. terrain.Cells.Select(c => c.BiomeKey == Biomes.Lake)]);

        var slopes = new long[elevations.Length];
        var depths = new int[elevations.Length];
        var walk = new int?[elevations.Length];
        var navigable = new bool[elevations.Length];
        var harbours = new bool[elevations.Length];
        for (int index = 0; index < walk.Length; index++)
        {
            CellView cell = terrain.Cells[index];
            slopes[index] = terrain.SlopePpm(index % width, index / width);
            depths[index] = cell.IsOpenWater ? Math.Max(0, drainage.SurfacesCm[index] - elevations[index]) : 0;
            walk[index] = WalkSeconds(cell, slopes[index]);
            navigable[index] = depths[index] >= NavigableDepthCm
                || (rivers[index]?.DryFlowLps >= NavigableDryFlowLps && FallPpm(terrain, drainage, rivers[index]!.Value) <= NavigableFallPpm);
            harbours[index] = walk[index] is not null && IsHarbour(terrain, index % width, index / width);
        }

        bool[] lakeside = [.. walk.Select((_, i) => HasNeighbour(terrain, i, n => terrain.Cells[n].BiomeKey == Biomes.Lake))];
        long?[] freshwater = Distances(terrain, walk, i => lakeside[i] || rivers[i]?.Regime == RiverRegime.Permanent);
        long?[] seasonalWater = Distances(
            terrain, walk, i => lakeside[i] || rivers[i]?.Regime is RiverRegime.Permanent or RiverRegime.Seasonal);
        // Boats can land anywhere on a lake. On the sea they need a harbour, however deep the water off the shore.
        long?[] trade = Distances(terrain, walk, i => navigable[i] || harbours[i]
            || HasNeighbour(terrain, i, n => navigable[n] && terrain.Cells[n].BiomeKey == Biomes.Lake));

        var sites = new SiteView[elevations.Length];
        for (int index = 0; index < sites.Length; index++)
        {
            CellView cell = terrain.Cells[index];
            RiverSegment? river = rivers[index];
            bool floodplain = floodplains[index] != Floodplain.None && !cell.IsOpenWater;
            var score = new SiteScore(
                Nearness(freshwater[index], WaterReachCm),
                cell.FertilityPpm,
                cell.IsOpenWater || cell.BiomeKey == Biomes.SaltPan ? 0 : (int)(PpmAccrual.Scale - Landscape.Between(slopes[index], 20_000, 150_000)),
                Nearness(trade[index], TradeReachCm),
                floodplain ? (int)PpmAccrual.Scale : 0);
            sites[index] = new SiteView(
                slopes[index], drainage.Catchments[index], depths[index],
                river?.Regime, river?.MeanFlowLps ?? 0, river?.DryFlowLps ?? 0,
                freshwater[index], seasonalWater[index], walk[index], cell.IsOpenWater ? RiverCrossing.None : Crossing(river, slopes[index]),
                floodplain, navigable[index], harbours[index], score);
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
    internal static int? WalkSeconds(CellView cell, long slopePpm)
    {
        if (cell.IsOpenWater || slopePpm > MaxWalkableSlopePpm)
        {
            return null;
        }

        long coverPercent = cell.BiomeKey switch
        {
            Biomes.Grass => 100,
            Biomes.Tundra or Biomes.SaltPan => 120,
            Biomes.Forest => 130,
            Biomes.Desert => 140,
            Biomes.Rock => 150,
            Biomes.Wetland => 250,
            _ => throw new ArgumentException($"No walking pace for biome '{cell.BiomeKey}'."),
        };
        return (int)(LevelWalkSeconds * coverPercent * (PpmAccrual.Scale + 4 * slopePpm) / (100 * PpmAccrual.Scale));
    }

    internal static RiverCrossing Crossing(RiverSegment? river, long slopePpm) => river switch
    {
        null or { Regime: RiverRegime.DryBed } => RiverCrossing.None,
        { WidthCm: >= HardCrossingWidthCm } => RiverCrossing.Hard,
        _ => slopePpm >= HardCrossingSlopePpm ? RiverCrossing.Hard : RiverCrossing.Ford,
    };

    /// <summary>Drop of the ground or water surface along a segment. A segment that leaves the map has none.</summary>
    private static long FallPpm(TerrainMap terrain, Drainage drainage, RiverSegment river)
    {
        int column = (int)(river.X2Cm / WorldScale.CmPerCell);
        int row = (int)(river.Y2Cm / WorldScale.CmPerCell);
        terrain.TryCell((int)(river.X1Cm / WorldScale.CmPerCell), (int)(river.Y1Cm / WorldScale.CmPerCell), out CellView from);
        if (!terrain.TryCell(column, row, out CellView to))
        {
            return 0;
        }

        bool diagonal = river.X1Cm != river.X2Cm && river.Y1Cm != river.Y2Cm;
        return (Level(river.X1Cm, river.Y1Cm, from) - Level(river.X2Cm, river.Y2Cm, to)) * (diagonal ? 71 : 100);

        // Boats ride on the surface of a lake or the sea, whatever the depth of its bed.
        long Level(long xCm, long yCm, CellView cell) => cell.IsOpenWater
            ? drainage.SurfacesCm[(int)(yCm / WorldScale.CmPerCell) * terrain.WidthCells + (int)(xCm / WorldScale.CmPerCell)]
            : cell.ElevationCm;
    }

    /// <summary>Falls evenly from one million on the spot to zero at the reach, or where there is no way.</summary>
    private static int Nearness(long? distanceCm, long reachCm) =>
        (int)(PpmAccrual.Scale - Landscape.Between(distanceCm ?? reachCm, 0, reachCm));

    /// <summary>Breadth-first walk from every walkable source cell over walkable land.</summary>
    private static long?[] Distances(TerrainMap terrain, int?[] walk, Func<int, bool> isSource)
    {
        int width = terrain.WidthCells;
        var distances = new long?[walk.Length];
        var open = new Queue<int>();
        for (int index = 0; index < walk.Length; index++)
        {
            if (walk[index] is not null && isSource(index))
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

    private static bool HasNeighbour(TerrainMap terrain, int index, Func<int, bool> matches)
    {
        foreach (var (x, y) in Orthogonal)
        {
            if (terrain.TryCell(index % terrain.WidthCells + x, index / terrain.WidthCells + y, out _)
                && matches(index + y * terrain.WidthCells + x))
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
