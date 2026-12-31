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
            [.. terrain.Cells.Select(c => c.ElevationCm)], [.. terrain.Cells.Select(c => c.BiomeKey == Biomes.Sea)]);
    }

    internal static Drainage Resolve(int width, int height, int[] elevationsCm, bool[] sea)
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

    /// <summary>One downstream segment per river cell in row-major order. Open water emits none.</summary>
    internal List<RiverSegment> Rivers(ReadOnlySpan<int> elevationsCm)
    {
        const long Half = WorldScale.CmPerCell / 2;
        var rivers = new List<RiverSegment>();
        for (int index = 0; index < _parents.Length; index++)
        {
            if (_catchments[index] < RiverCells || _sea[index] || elevationsCm[index] < _surfaces[index])
            {
                continue;
            }

            int column = index % _width;
            int row = index / _width;
            long x = column * WorldScale.CmPerCell + Half;
            long y = row * WorldScale.CmPerCell + Half;
            (long endX, long endY) = _parents[index] is var parent && parent != NoParent
                ? (parent % _width * WorldScale.CmPerCell + Half, parent / _width * WorldScale.CmPerCell + Half)
                : row == 0 ? (x, 0)
                : column == _width - 1 ? (_width * WorldScale.CmPerCell, y)
                : row == _height - 1 ? (x, _height * WorldScale.CmPerCell)
                : (0, y);
            rivers.Add(new RiverSegment(x, y, endX, endY, _catchments[index] / 8, _catchments[index] / 24)); // Placeholder until Hydrology.
        }

        return rivers;
    }

    /// <summary>
    /// Finds floodplains: dry land at most 2 m above, and at most eight cells upstream of, the lake or
    /// sizeable river it drains into.
    /// </summary>
    internal bool[] Floodplains(ReadOnlySpan<int> elevationsCm)
    {
        const int SizeableRiverCells = 1_000;
        const int MaxSteps = 8;
        const int MaxRiseCm = 200;
        var result = new bool[_parents.Length];
        // The water each cell reaches, and the steps to it. A downstream cell is always resolved first.
        var water = new int[_parents.Length];
        var steps = new int[_parents.Length];
        foreach (int index in _order)
        {
            bool lake = elevationsCm[index] < _surfaces[index];
            bool fresh = !_sea[index] && (lake || _catchments[index] >= SizeableRiverCells);
            int parent = _parents[index];
            water[index] = fresh ? index : parent == NoParent ? NoParent : water[parent];
            steps[index] = fresh || parent == NoParent ? 0 : steps[parent] + 1;
            result[index] = !_sea[index] && !lake && water[index] != NoParent && steps[index] <= MaxSteps
                && elevationsCm[index] - (long)_surfaces[water[index]] <= MaxRiseCm;
        }

        return result;
    }
}
