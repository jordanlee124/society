using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Immutable terrain in row order. The world assigns a higher revision when it adopts a change.</summary>
public sealed class TerrainMap
{
    // Wide enough for any real place, from ocean trench to mountain top, and narrow enough to catch a wrong unit.
    public const int MinElevationCm = -1_200_000;
    public const int MaxElevationCm = 1_000_000;
    public const int MinTemperatureDeciC = -1_000;
    public const int MaxTemperatureDeciC = 1_000;
    public const int MaxAnnualRainMm = 30_000;
    public const int MaxFertilityPpm = 1_000_000;

    private TerrainMap(
        int widthCells, int heightCells, ulong revision,
        ImmutableArray<CellView> cells, ImmutableArray<RiverSegment> rivers, ImmutableArray<Deposit> deposits)
    {
        WidthCells = widthCells;
        HeightCells = heightCells;
        Revision = revision;
        Cells = cells;
        Rivers = rivers;
        Deposits = deposits;
    }

    public int WidthCells { get; }

    public int HeightCells { get; }

    public ulong Revision { get; }

    public ImmutableArray<CellView> Cells { get; }

    public ImmutableArray<RiverSegment> Rivers { get; }

    /// <summary>Mineral deposits by row, then column.</summary>
    public ImmutableArray<Deposit> Deposits { get; }

    public static TerrainMap Create(
        int widthCells, int heightCells, IEnumerable<CellView> cells,
        IEnumerable<RiverSegment>? rivers = null, IEnumerable<Deposit>? deposits = null)
    {
        WorldScale.ValidateDimensions(widthCells, heightCells);
        ImmutableArray<CellView> all = [.. cells];
        if (all.Length != widthCells * heightCells)
        {
            throw new ArgumentException(
                $"Expected {widthCells * heightCells} cells but received {all.Length}.", nameof(cells));
        }

        for (int index = 0; index < all.Length; index++)
        {
            Validate(all[index], index % widthCells, index / widthCells);
        }

        ImmutableArray<Deposit> seams = [.. (deposits ?? []).OrderBy(d => d.Row).ThenBy(d => d.Column)];
        for (int i = 0; i < seams.Length; i++)
        {
            Deposit seam = seams[i];
            if (seam.Column < 0 || seam.Row < 0 || seam.Column >= widthCells || seam.Row >= heightCells
                || all[seam.Row * widthCells + seam.Column].IsOpenWater
                || !DepositResources.IsKnown(seam.ResourceKey) || seam.RemainingGrams < 0
                || (i > 0 && (seams[i - 1].Column, seams[i - 1].Row) == (seam.Column, seam.Row)))
            {
                throw new ArgumentException(
                    $"{seam} needs its own land cell, a known resource and a non-negative reserve.", nameof(deposits));
            }
        }

        ImmutableArray<RiverSegment> channels = [.. rivers ?? []];
        var sources = new HashSet<(long, long)>();
        foreach (RiverSegment river in channels)
        {
            if (river.DryFlowLps < 0 || river.DryFlowLps > river.MeanFlowLps)
            {
                throw new ArgumentException(
                    $"The river from ({river.X1Cm}, {river.Y1Cm}) needs a dry flow from zero to its mean flow.", nameof(rivers));
            }

            if (!sources.Add((river.X1Cm, river.Y1Cm)))
            {
                throw new ArgumentException(
                    $"Two rivers start at ({river.X1Cm}, {river.Y1Cm}). A cell drains one way.", nameof(rivers));
            }

            if (!IsReach(widthCells, heightCells, river))
            {
                throw new ArgumentException(
                    $"The river from ({river.X1Cm}, {river.Y1Cm}) to ({river.X2Cm}, {river.Y2Cm}) must run from a cell "
                    + "centre to a neighbouring centre, or straight off the map edge.", nameof(rivers));
            }
        }

        if (HasLoop(channels))
        {
            throw new ArgumentException("A river cannot flow back into itself.", nameof(rivers));
        }

        return new TerrainMap(widthCells, heightCells, 0, all, channels, seams);
    }

    /// <summary>Uniform dry grass, for tests that need no geography.</summary>
    public static TerrainMap CreateFlat(int widthCells, int heightCells)
    {
        WorldScale.ValidateDimensions(widthCells, heightCells);
        var cell = new CellView(100, 150, 800, 500_000, Biomes.Grass, false);
        return Create(widthCells, heightCells, Enumerable.Repeat(cell, widthCells * heightCells));
    }

    public bool TryCell(int column, int row, out CellView value)
    {
        if (column < 0 || row < 0 || column >= WidthCells || row >= HeightCells)
        {
            value = default;
            return false;
        }

        value = Cells[row * WidthCells + column];
        return true;
    }

    /// <summary>
    /// Steepest rise or fall from a cell centre to an orthogonal neighbour, in centimetres per million centimetres.
    /// Derived from elevation, so it is never stored. Neighbours outside the map are ignored.
    /// </summary>
    public long SlopePpm(int column, int row)
    {
        if (!TryCell(column, row, out CellView centre))
        {
            throw new ArgumentOutOfRangeException(nameof(column), $"Cell ({column}, {row}) is outside the map.");
        }

        long steepest = 0;
        foreach (var (x, y) in (ReadOnlySpan<(int, int)>)[(0, -1), (1, 0), (0, 1), (-1, 0)])
        {
            if (TryCell(column + x, row + y, out CellView neighbour))
            {
                steepest = Math.Max(steepest, Math.Abs((long)neighbour.ElevationCm - centre.ElevationCm));
            }
        }

        return steepest * (PpmAccrual.Scale / WorldScale.CmPerCell);
    }

    public TerrainMap WithCell(int column, int row, CellView value)
    {
        if (!TryCell(column, row, out _))
        {
            throw new ArgumentOutOfRangeException(nameof(column), $"Cell ({column}, {row}) is outside the map.");
        }

        Validate(value, column, row);
        if (value.IsOpenWater && Deposits.Any(d => d.Column == column && d.Row == row))
        {
            throw new ArgumentException($"Cell ({column}, {row}) holds a deposit and cannot become open water.", nameof(value));
        }

        return new TerrainMap(
            WidthCells, HeightCells, Revision,
            Cells.SetItem(row * WidthCells + column, value), Rivers, Deposits);
    }

    /// <summary>Gives several cells another land biome at once, and leaves everything else as it is.</summary>
    public TerrainMap WithLand(IReadOnlyCollection<int> cells, string biomeKey)
    {
        if (!Biomes.IsKnown(biomeKey) || Biomes.IsOpenWater(biomeKey) || cells.Any(cell => Cells[cell].IsOpenWater))
        {
            throw new ArgumentException($"Only land can turn into other land, not into '{biomeKey}'.", nameof(biomeKey));
        }

        ImmutableArray<CellView>.Builder changed = Cells.ToBuilder();
        foreach (int cell in cells)
        {
            changed[cell] = changed[cell] with { BiomeKey = biomeKey };
        }

        return new TerrainMap(WidthCells, HeightCells, Revision, changed.MoveToImmutable(), Rivers, Deposits);
    }

    internal TerrainMap AtRevision(ulong revision) =>
        new(WidthCells, HeightCells, revision, Cells, Rivers, Deposits);

    /// <summary>
    /// Whether a segment joins the centre of one cell to the centre of one of its eight neighbours, or leaves an
    /// edge cell by the middle of its outer side.
    /// </summary>
    private static bool IsReach(int widthCells, int heightCells, RiverSegment river)
    {
        const long Cell = WorldScale.CmPerCell;
        const long Half = Cell / 2;
        long right = widthCells * Cell;
        long bottom = heightCells * Cell;
        if (river.X1Cm < 0 || river.X1Cm >= right || river.X1Cm % Cell != Half
            || river.Y1Cm < 0 || river.Y1Cm >= bottom || river.Y1Cm % Cell != Half
            || river.X2Cm < 0 || river.X2Cm > right || river.Y2Cm < 0 || river.Y2Cm > bottom)
        {
            return false;
        }

        // An end half a cell away on one axis and level on
        // the other lies on a cell side, which is an outlet only on the map edge.
        long x = river.X2Cm - river.X1Cm;
        long y = river.Y2Cm - river.Y1Cm;
        bool toNeighbour = x is -Cell or 0 or Cell && y is -Cell or 0 or Cell && (x, y) != (0, 0);
        bool offTheSide = x is -Half or Half && y == 0 && (river.X2Cm == 0 || river.X2Cm == right);
        bool offTheEnd = y is -Half or Half && x == 0 && (river.Y2Cm == 0 || river.Y2Cm == bottom);
        return toNeighbour || offTheSide || offTheEnd;
    }

    private static bool HasLoop(ImmutableArray<RiverSegment> rivers)
    {
        // Each cell starts at most one segment, so following a river from any of them is a single path.
        Dictionary<(long, long), int> bySource = new(rivers.Length);
        for (int i = 0; i < rivers.Length; i++)
        {
            bySource.Add((rivers[i].X1Cm, rivers[i].Y1Cm), i);
        }

        var walk = new int[rivers.Length];
        for (int start = 0; start < rivers.Length; start++)
        {
            int at = start;
            while (walk[at] == 0)
            {
                walk[at] = start + 1;
                if (!bySource.TryGetValue((rivers[at].X2Cm, rivers[at].Y2Cm), out int next))
                {
                    break;
                }

                if (walk[next] == start + 1)
                {
                    return true;
                }

                at = next;
            }
        }

        return false;
    }

    private static void Validate(CellView cell, int column, int row)
    {
        RequireRange("elevation in cm", cell.ElevationCm, MinElevationCm, MaxElevationCm);
        RequireRange("temperature in tenths of a degree", cell.TemperatureDeciC, MinTemperatureDeciC, MaxTemperatureDeciC);
        RequireRange("annual rain in mm", cell.AnnualRainMm, 0, MaxAnnualRainMm);
        RequireRange("fertility in ppm", cell.FertilityPpm, 0, MaxFertilityPpm);

        if (cell.BiomeKey == Biomes.Sea && cell.ElevationCm > 0)
        {
            throw new ArgumentException($"Cell ({column}, {row}) is sea above sea level, at {cell.ElevationCm} cm.");
        }

        void RequireRange(string name, int value, int least, int most)
        {
            if (value < least || value > most)
            {
                throw new ArgumentException($"Cell ({column}, {row}) needs {name} from {least} to {most}, not {value}.");
            }
        }

        if (!Biomes.IsKnown(cell.BiomeKey))
        {
            throw new ArgumentException($"Unknown biome key '{cell.BiomeKey}'.");
        }

        if (cell.IsOpenWater != Biomes.IsOpenWater(cell.BiomeKey))
        {
            throw new ArgumentException($"Open water flag does not match biome '{cell.BiomeKey}'.");
        }
    }
}
