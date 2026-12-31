namespace Society.Simulation;

/// <summary>
/// Where water goes on one map, by the P1.4 priority flood. Derived from elevation and sea alone, so it can be
/// rebuilt at any time and is never saved.
/// </summary>
public sealed class Drainage
{
    /// <summary>Catchment that makes a river: 100 cells, or 1 km², including the cell itself.</summary>
    public const int RiverCells = 100;

    /// <summary>Marks a sea cell, or a land cell on the map edge that drains off the map.</summary>
    public const int NoParent = -1;

    /// <summary>
    /// Neighbour offsets in the contract's order: north, east, south, west, then north-east, south-east, south-west
    /// and north-west.
    /// </summary>
    internal static readonly (int X, int Y)[] Neighbours =
        [(0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1)];

    private readonly int _width;
    private readonly int _height;
    private readonly bool[] _sea;
    private readonly int[] _surfaces;
    private readonly int[] _parents;
    private readonly int[] _catchments;
    private readonly int[] _order;

    private Drainage(int width, int height, bool[] sea, int[] surfaces, int[] parents, int[] catchments, int[] order)
    {
        _width = width;
        _height = height;
        _sea = sea;
        _surfaces = surfaces;
        _parents = parents;
        _catchments = catchments;
        _order = order;
    }

    /// <summary>Water surface, or the ground where a cell is dry, in centimetres by cell index.</summary>
    public ReadOnlySpan<int> SurfacesCm => _surfaces;

    /// <summary>Cell index each cell drains into, or <see cref="NoParent"/>.</summary>
    public ReadOnlySpan<int> Parents => _parents;

    /// <summary>Non-sea cells draining through each cell, including itself. For a sea cell, what it receives.</summary>
    public ReadOnlySpan<int> Catchments => _catchments;

    /// <summary>Every cell index, each after the cell it drains into.</summary>
    internal ReadOnlySpan<int> Order => _order;

    public static Drainage Of(TerrainMap terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        return Resolve(
            terrain.WidthCells, terrain.HeightCells,
            [.. terrain.Cells.Select(c => c.ElevationCm)], [.. terrain.Cells.Select(c => c.BiomeKey == Biomes.Sea)],
            joinLakes: true);
    }

    /// <param name="joinLakes">
    /// Whether each connected lake gets one outlet. Shaping land skips it, since only the water balance needs it.
    /// </param>
    internal static Drainage Resolve(int width, int height, int[] elevationsCm, bool[] sea, bool joinLakes = false)
    {
        WorldScale.ValidateDimensions(width, height);
        int count = width * height;
        if (elevationsCm.Length != count || sea.Length != count)
        {
            throw new ArgumentException("Elevations and sea must cover the map.", nameof(elevationsCm));
        }

        var surfaces = new int[count];
        var parents = new int[count];
        var visited = new bool[count];
        // Equal surfaces leave in row-major order. Each index enters once, so priorities are unique.
        var open = new PriorityQueue<int, (int Surface, int Index)>();
        for (int index = 0; index < count; index++)
        {
            int column = index % width;
            int row = index / width;
            if (sea[index] || column == 0 || row == 0 || column == width - 1 || row == height - 1)
            {
                Insert(index, NoParent, sea[index] ? 0 : elevationsCm[index]);
            }
        }

        var order = new int[count];
        for (int popped = 0; popped < count; popped++)
        {
            int index = order[popped] = open.Dequeue();
            foreach (var (x, y) in Neighbours)
            {
                int column = index % width + x;
                int row = index / width + y;
                if (column < 0 || row < 0 || column >= width || row >= height)
                {
                    continue;
                }

                int neighbour = row * width + column;
                if (!visited[neighbour])
                {
                    Insert(neighbour, index, Math.Max(elevationsCm[neighbour], surfaces[index]));
                }
            }
        }

        // Where the water surface falls, flow takes the steepest way down. Lower surfaces always popped earlier, so
        // the pop order still visits each cell after the cell it drains into.
        for (int index = 0; index < count; index++)
        {
            if (parents[index] == NoParent)
            {
                continue;
            }

            long steepest = 0;
            for (int i = 0; i < Neighbours.Length; i++)
            {
                int column = index % width + Neighbours[i].X;
                int row = index / width + Neighbours[i].Y;
                if (column < 0 || row < 0 || column >= width || row >= height)
                {
                    continue;
                }

                int neighbour = row * width + column;
                long fall = ((long)surfaces[index] - surfaces[neighbour]) * (i < 4 ? 1_414 : 1_000);
                if (fall > steepest)
                {
                    steepest = fall;
                    parents[index] = neighbour;
                }
            }
        }

        if (joinLakes)
        {
            JoinLakes(width, elevationsCm, sea, surfaces, parents, order);
        }

        var catchments = new int[count];
        for (int i = count - 1; i >= 0; i--)
        {
            int index = order[i];
            catchments[index] += sea[index] ? 0 : 1;
            if (parents[index] != NoParent)
            {
                catchments[parents[index]] += catchments[index];
            }
        }

        return new Drainage(width, height, sea, surfaces, parents, catchments, order);

        void Insert(int index, int parent, int surface)
        {
            visited[index] = true;
            parents[index] = parent;
            surfaces[index] = surface;
            open.Enqueue(index, (surface, index));
        }
    }

    /// <summary>
    /// Sends each connected lake through the cell of it that popped first, breadth-first through the lake, then
    /// sorts the order again. That cell drains to something popped earlier still, so no cycle can form.
    /// </summary>
    private static void JoinLakes(int width, int[] elevationsCm, bool[] sea, int[] surfaces, int[] parents, int[] order)
    {
        var joined = new bool[parents.Length];
        var open = new Queue<int>();
        foreach (int outlet in order)
        {
            if (joined[outlet] || sea[outlet] || elevationsCm[outlet] >= surfaces[outlet])
            {
                continue;
            }

            joined[outlet] = true;
            open.Enqueue(outlet);
            while (open.TryDequeue(out int index))
            {
                foreach (var (x, y) in Neighbours)
                {
                    int column = index % width + x;
                    int neighbour = index + y * width + x;
                    if (column >= 0 && column < width && neighbour >= 0 && neighbour < parents.Length
                        && !joined[neighbour] && !sea[neighbour] && elevationsCm[neighbour] < surfaces[neighbour]
                        && surfaces[neighbour] == surfaces[outlet])
                    {
                        joined[neighbour] = true;
                        parents[neighbour] = index;
                        open.Enqueue(neighbour);
                    }
                }
            }
        }

        // Place every cell after the ones downstream of it, otherwise keeping the pop order.
        int[] popped = [.. order];
        var placed = new bool[parents.Length];
        var path = new Stack<int>();
        int next = 0;
        foreach (int start in popped)
        {
            for (int at = start; at != NoParent && !placed[at]; at = parents[at])
            {
                placed[at] = true;
                path.Push(at);
            }

            while (path.TryPop(out int at))
            {
                order[next++] = at;
            }
        }
    }

    /// <summary>
    /// One downstream segment per river cell in row-major order. Small dry beds emit none. Open water emits one only
    /// where a lake spills onto land.
    /// </summary>
    internal List<RiverSegment> Rivers(ReadOnlySpan<int> elevationsCm, Hydrology hydrology)
    {
        const int DryBedCells = 1_000;
        const long Half = WorldScale.CmPerCell / 2;
        var rivers = new List<RiverSegment>();
        for (int index = 0; index < _parents.Length; index++)
        {
            int parent = _parents[index];
            bool spills = parent != NoParent && !_sea[parent] && elevationsCm[parent] >= _surfaces[parent];
            if (_catchments[index] < RiverCells || _sea[index] || (elevationsCm[index] < _surfaces[index] && !spills))
            {
                continue;
            }

            int column = index % _width;
            int row = index / _width;
            long x = column * WorldScale.CmPerCell + Half;
            long y = row * WorldScale.CmPerCell + Half;
            (long endX, long endY) = parent != NoParent
                ? (parent % _width * WorldScale.CmPerCell + Half, parent / _width * WorldScale.CmPerCell + Half)
                : row == 0 ? (x, 0)
                : column == _width - 1 ? (_width * WorldScale.CmPerCell, y)
                : row == _height - 1 ? (x, _height * WorldScale.CmPerCell)
                : (0, y);
            var river = new RiverSegment(
                x, y, endX, endY,
                (int)(hydrology.MeanFlows[index] / Hydrology.CubicMetresPerYearPerLps),
                (int)(hydrology.DryFlows[index] / Hydrology.CubicMetresPerYearPerLps));
            if (river.Regime != RiverRegime.DryBed || _catchments[index] >= DryBedCells)
            {
                rivers.Add(river);
            }
        }

        return rivers;
    }

    /// <summary>The river segment starting in each cell, or null.</summary>
    internal RiverSegment?[] BySource(IEnumerable<RiverSegment> rivers)
    {
        var result = new RiverSegment?[_parents.Length];
        foreach (RiverSegment river in rivers)
        {
            result[(int)(river.Y1Cm / WorldScale.CmPerCell) * _width + (int)(river.X1Cm / WorldScale.CmPerCell)] = river;
        }

        return result;
    }

    /// <summary>
    /// Finds floodplains: dry land at most 2 m above, and at most eight cells upstream of, the lake or
    /// sizeable river it drains into. That water decides whether they are reliable.
    /// </summary>
    /// <param name="rivers">Segments by source cell, from <see cref="BySource"/>.</param>
    /// <param name="lakes">Cells that hold a lake. A salt pan is not one.</param>
    internal Floodplain[] Floodplains(ReadOnlySpan<int> elevationsCm, ReadOnlySpan<RiverSegment?> rivers, ReadOnlySpan<bool> lakes)
    {
        const int SizeableFlowLps = 100;
        const int MaxSteps = 8;
        const int MaxRiseCm = 200;
        var result = new Floodplain[_parents.Length];
        // The water each cell reaches, and the steps to it. A downstream cell is always resolved first.
        var water = new int[_parents.Length];
        var steps = new int[_parents.Length];
        foreach (int index in _order)
        {
            bool lake = lakes[index];
            bool fresh = !_sea[index] && (lake || rivers[index]?.MeanFlowLps >= SizeableFlowLps);
            int parent = _parents[index];
            water[index] = fresh ? index : parent == NoParent ? NoParent : water[parent];
            steps[index] = fresh || parent == NoParent ? 0 : steps[parent] + 1;
            if (!_sea[index] && !lake && water[index] != NoParent && steps[index] <= MaxSteps
                && elevationsCm[index] - (long)_surfaces[water[index]] <= MaxRiseCm)
            {
                int source = water[index];
                result[index] = lakes[source] || rivers[source]?.Regime == RiverRegime.Permanent
                    ? Floodplain.Reliable
                    : Floodplain.Seasonal;
            }
        }

        return result;
    }
}
