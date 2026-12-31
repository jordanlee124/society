namespace Society.Simulation;

/// <summary>
/// Shapes land the way rivers do. Uplift raises hills and mountains while flowing water wears channels into them,
/// first on a coarse grid that settles the main valleys, then on finer grids that add tributaries. Uses integer
/// arithmetic only. Changing any constant changes generated worlds and needs a rules version change.
/// </summary>
internal static class LandShaper
{
    /// <summary>
    /// Land shaped beyond each side of the map and then cut off, so valleys cross the edge instead of ending there.
    /// </summary>
    private const int Margin = 48;

    private const int One = NoiseField.One;

    /// <summary>Heights are held in 1/64 cm while eroding, because one step can move a plain by less than 1 cm.</summary>
    private const int Unit = 64;

    private const int MinLandCm = 100;
    private const int MinCoastDepthCm = 2_000;

    /// <summary>Rise of the whole region away from its coast, per cell and at most.</summary>
    private const int TiltCmPerCell = 22;
    private const int MaxTiltCm = 12_000;

    /// <summary>Height of the broad swells that decide where the first valleys run.</summary>
    private const int SwellCm = 9_000;

    /// <summary>Uplift in each step.</summary>
    private const int LowlandUpliftCm = 70;
    private const int MountainUpliftCm = 1_300;

    /// <summary>Wear by a stream draining one cell. It grows with the square root of the catchment.</summary>
    private const int Wear = One * 12 / 100;

    /// <summary>Ground slides until no cell stands more than this above the one it drains into, per 100 m.</summary>
    private const int SlideCm = 3_600;

    /// <summary>Erosion steps on grids of 8, 4, 2 and 1 cells.</summary>
    private static readonly int[] StepsByLevel = [5, 10, 25, 70];

    /// <summary>
    /// Elevation in centimetres by cell. Land is above 0 cm. The sea bed is not, and with a coastline it covers one
    /// whole side of the map.
    /// </summary>
    public static int[] Shape(ulong seed, int width, int height, TerrainSettings settings)
    {
        int fullWidth = width + 2 * Margin;
        int fullHeight = height + 2 * Margin;
        var plan = new Plan(seed, width, height, settings);
        var grounds = new Ground[fullWidth * fullHeight];
        for (int index = 0; index < grounds.Length; index++)
        {
            grounds[index] = plan.At(index % fullWidth, index / fullWidth);
        }

        bool[] sea = OpenSea(width, height, grounds);

        Grid grid = default;
        for (int level = StepsByLevel.Length - 1; level >= 0; level--)
        {
            var next = new Grid(((fullWidth - 1) >> level) + 1, ((fullHeight - 1) >> level) + 1);
            for (int row = 0, index = 0; row < next.Height; row++)
            {
                for (int column = 0; column < next.Width; column++, index++)
                {
                    int at = (row << level) * fullWidth + (column << level);
                    Ground ground = grounds[at];
                    next.Sea[index] = sea[at];
                    // Harder and softer rock, from 40% to 160% of the usual wear.
                    next.Wear[index] = (int)((4L * One + 12L * plan.Rough(column << level, row << level, level + 1))
                        * Wear / (10L * One));
                    next.Uplift[index] = ground.UpliftCm * Unit;
                    long start = grid.Heights is null ? ground.StartCm * (long)Unit : grid.Between(
                        column * (long)One / 2 + plan.Bend(0, column << level, row << level, level),
                        row * (long)One / 2 + plan.Bend(1, column << level, row << level, level));
                    // Unevenness on the scale of this grid, stronger in the hills, gives streams a reason to bend.
                    long rough = (ground.UpliftCm * 2L + 300) * Unit
                        * (2L * plan.Rough(column << level, row << level, level) - One) / One;
                    next.Heights[index] = next.Sea[index] ? 0 : (int)Math.Max(Unit, start + rough);
                }
            }

            grid = next;
            for (int step = 0; step < StepsByLevel[level]; step++)
            {
                Creep(grid);
                Erode(grid, SlideCm << level);
            }
        }

        int[] full = OpenHollows(grid);
        LakeBasins.Dig(seed, grid.Width, grid.Height, full, grid.Sea);

        var elevations = new int[width * height];
        for (int row = 0, index = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++, index++)
            {
                int from = (row + Margin) * fullWidth + column + Margin;
                elevations[index] = grid.Sea[from]
                    ? -grounds[from].SeaDepthCm
                    : Math.Clamp(full[from], 1, TerrainGenerator.MaxElevationCm);
            }
        }

        return elevations;
    }

    /// <summary>
    /// Marks sea that reaches an edge of the map or, beyond the map, an edge of the margin. Enclosed water becomes
    /// low land, because it would otherwise fill to its rim and drown the country around it.
    /// </summary>
    private static bool[] OpenSea(int width, int height, Ground[] grounds)
    {
        int fullWidth = width + 2 * Margin;
        int[] beds = [.. grounds.Select(g => g.SeaDepthCm > 0 ? -g.SeaDepthCm : 1)];
        bool[] sea = SeaFlood.Mark(fullWidth, height + 2 * Margin, beds);
        int[] inside = [.. Enumerable.Range(0, width * height).Select(i => beds[InMargin(i)])];
        bool[] seaInside = SeaFlood.Mark(width, height, inside);
        for (int index = 0; index < inside.Length; index++)
        {
            sea[InMargin(index)] = seaInside[index];
        }

        return sea;

        int InMargin(int index) => (index / width + Margin) * fullWidth + index % width + Margin;
    }

    /// <summary>One implicit step of stream wear: each cell moves towards the cell it drains into.</summary>
    private static void Erode(Grid grid, int slideCm)
    {
        int[] heights = grid.Heights;
        Drainage flow = Drainage.Resolve(grid.Width, grid.Height, heights, grid.Sea);
        foreach (int index in flow.Order)
        {
            int parent = flow.Parents[index];
            if (parent == Drainage.NoParent)
            {
                continue;
            }

            long wear = grid.Wear[index] * (long)SquareRoot(256L * flow.Catchments[index]) / 16;
            // Hard rock holds steeper faces.
            long slide = slideCm * 2L * Wear / (Wear + grid.Wear[index]);
            if (index % grid.Width != parent % grid.Width && index / grid.Width != parent / grid.Width)
            {
                slide = slide * 1_414 / 1_000;
                wear = wear * 1_000 / 1_414;
            }

            long raised = heights[index] + (long)grid.Uplift[index];
            long worn = (raised * One + wear * heights[parent]) / (One + wear);
            heights[index] = (int)Math.Clamp(worn, Unit, heights[parent] + slide * Unit);
        }
    }

    /// <summary>
    /// Soil creeps downhill, which rounds ridges and hillsides. Each cell moves a quarter of the way to the mean
    /// around it.
    /// </summary>
    private static void Creep(Grid grid)
    {
        int[] before = [.. grid.Heights];
        for (int row = 1; row < grid.Height - 1; row++)
        {
            for (int column = 1; column < grid.Width - 1; column++)
            {
                int index = row * grid.Width + column;
                if (grid.Sea[index])
                {
                    continue;
                }

                // Sides count twice as much as corners.
                long sum = 0;
                for (int i = 0; i < Drainage.Neighbours.Length; i++)
                {
                    var (x, y) = Drainage.Neighbours[i];
                    sum += before[index + y * grid.Width + x] * (i < 4 ? 2L : 1L);
                }

                grid.Heights[index] = (int)Math.Max(Unit, (3L * 12 * before[index] + sum) / 48);
            }
        }
    }

    /// <summary>Converts to centimetres and tops up hollows so that all land drains, falling at least 1 cm per cell.</summary>
    private static int[] OpenHollows(Grid grid)
    {
        int[] heights = [.. grid.Heights.Select(h => h / Unit)];
        Drainage flow = Drainage.Resolve(grid.Width, grid.Height, heights, grid.Sea);
        foreach (int index in flow.Order)
        {
            int parent = flow.Parents[index];
            if (parent != Drainage.NoParent)
            {
                heights[index] = Math.Max(heights[index], heights[parent] + 1);
            }
        }

        return heights;
    }

    private static int SquareRoot(long value)
    {
        long root = 0;
        for (long bit = 1L << 20; bit > 0; bit >>= 1)
        {
            if ((root + bit) * (root + bit) <= value)
            {
                root += bit;
            }
        }

        return (int)root;
    }

    /// <param name="SeaDepthCm">Zero on land.</param>
    /// <param name="StartCm">Height of land before any uplift or wear.</param>
    private readonly record struct Ground(int SeaDepthCm, int UpliftCm, int StartCm);

    private readonly struct Grid(int width, int height)
    {
        public int Width { get; } = width;

        public int Height { get; } = height;

        public int[] Heights { get; } = new int[width * height];

        public int[] Uplift { get; } = new int[width * height];

        public int[] Wear { get; } = new int[width * height];

        public bool[] Sea { get; } = new bool[width * height];

        /// <summary>Height blended between cells, at a position in cells times <see cref="One"/>.</summary>
        public long Between(long x, long y)
        {
            x = Math.Clamp(x, 0, (Width - 1) * (long)One);
            y = Math.Clamp(y, 0, (Height - 1) * (long)One);
            int left = (int)(x / One);
            int right = Math.Min(left + 1, Width - 1);
            int top = (int)(y / One) * Width;
            int bottom = Math.Min((int)(y / One) + 1, Height - 1) * Width;
            long across = x % One;
            long down = y % One;
            long upper = (Heights[top + left] * (One - across) + Heights[top + right] * across) / One;
            long lower = (Heights[bottom + left] * (One - across) + Heights[bottom + right] * across) / One;
            return (upper * (One - down) + lower * down) / One;
        }
    }

    /// <summary>Where the sea lies and how fast land rises, before any water flows.</summary>
    private sealed class Plan
    {
        private readonly int _width;
        private readonly int _height;
        private readonly bool _hasCoastline;
        private readonly ulong _side;
        private readonly NoiseField _hills;
        private readonly NoiseField _uplands;
        private readonly NoiseField _ridges;
        private readonly NoiseField _shore;
        private readonly NoiseField[] _rough;
        private readonly NoiseField[] _bends;

        public Plan(ulong seed, int width, int height, TerrainSettings settings)
        {
            _width = width;
            _height = height;
            _hasCoastline = settings.HasCoastline;
            _side = TerrainGenerator.Regional(seed, TerrainGenerator.Field.CoastSide, 4);
            _hills = Noise(TerrainGenerator.Field.Lowland, 96, 4);
            _uplands = Noise(TerrainGenerator.Field.Uplands, 192, 4);
            _ridges = Noise(TerrainGenerator.Field.Ridges, 128, 5);
            _shore = Noise(TerrainGenerator.Field.Shore, 96, 6);
            _rough =
            [
                Noise(TerrainGenerator.Field.Rough0, 2, 1), Noise(TerrainGenerator.Field.Rough1, 4, 1),
                Noise(TerrainGenerator.Field.Rough2, 8, 1), Noise(TerrainGenerator.Field.Rough3, 16, 1),
                Noise(TerrainGenerator.Field.Rough4, 32, 1),
            ];

            _bends =
            [
                Noise(TerrainGenerator.Field.BendX0, 8, 2), Noise(TerrainGenerator.Field.BendY0, 8, 2),
                Noise(TerrainGenerator.Field.BendX1, 16, 2), Noise(TerrainGenerator.Field.BendY1, 16, 2),
                Noise(TerrainGenerator.Field.BendX2, 32, 2), Noise(TerrainGenerator.Field.BendY2, 32, 2),
            ];

            NoiseField Noise(TerrainGenerator.Field field, int period, int octaves) => TerrainGenerator.Noise(
                seed, field, period, octaves, width + 2 * Margin, height + 2 * Margin);
        }

        public int Rough(int x, int y, int level) => _rough[level].Sample(x, y);

        /// <summary>
        /// How far to shift a sample of the coarser grid, up to one and a half of its cells either way. Without this,
        /// valleys that ran straight on the coarse grid stay straight.
        /// </summary>
        public long Bend(int axis, int x, int y, int level) =>
            (2L * _bends[2 * level + axis].Sample(x, y) - One) * 3 / 2;

        /// <summary>Coordinates count from the corner of the margin.</summary>
        public Ground At(int x, int y)
        {
            int column = x - Margin;
            int row = y - Margin;
            var (distance, extent) = _side switch
            {
                0 => (row, _height),
                1 => (_width - 1 - column, _width),
                2 => (_height - 1 - row, _height),
                _ => (column, _width),
            };

            // Mountains rise only in upland areas, highest along the middle contour of the ridge noise.
            long upland = Ease((_uplands.Sample(x, y) - One * 46L / 100) * 5);
            long crest = One - Math.Abs(2L * _ridges.Sample(x, y) - One);
            long mountains = upland * (crest * crest / One) / One;
            long hills = Ease((_hills.Sample(x, y) - One * 25L / 100) * 2);

            long shelter = One;
            if (_hasCoastline)
            {
                // The coast sits about a third of the way across a coastal belt. Shore noise bends it into bays
                // and lifts islands offshore. The noise fades out at the map edge, which is always sea.
                long reach = Math.Max(1, extent * 2 / 5);
                long offset = Math.Max(0, distance) * (long)One / reach;
                long inland = offset - One / 3
                    + (2L * _shore.Sample(x, y) - One) * Math.Min(One, offset * 4) / One;
                if (inland <= 0)
                {
                    long depth = MinCoastDepthCm
                        + (-TerrainGenerator.MinElevationCm - MinCoastDepthCm) * (long)_hills.Sample(x, y) / One;
                    return new Ground((int)Math.Max(1, depth * Math.Min(One, -inland * 3) / One), LowlandUpliftCm / 4, MinLandCm);
                }

                shelter = Math.Min(One, inland * 3 / 2);
            }

            long uplift = LowlandUpliftCm * (One / 4 + hills) / One + MountainUpliftCm * mountains / One * shelter / One;
            long tilt = Math.Clamp((distance + Margin) * (long)TiltCmPerCell, 0, MaxTiltCm);
            long swell = SwellCm * (long)_hills.Sample(x, y) / One;
            return new Ground(0, (int)uplift, (int)(MinLandCm + (tilt + swell) * shelter / One));
        }

        private static long Ease(long value)
        {
            long t = Math.Clamp(value, 0, One);
            return t * t / One * (3L * One - 2 * t) / One;
        }
    }
}
