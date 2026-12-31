using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Immutable terrain in row order. The world assigns a higher revision when it adopts a change.</summary>
public sealed class TerrainMap
{
    private TerrainMap(
        int widthCells, int heightCells, ulong revision,
        ImmutableArray<CellView> cells, ImmutableArray<RiverSegment> rivers)
    {
        WidthCells = widthCells;
        HeightCells = heightCells;
        Revision = revision;
        Cells = cells;
        Rivers = rivers;
    }

    public int WidthCells { get; }

    public int HeightCells { get; }

    public ulong Revision { get; }

    public ImmutableArray<CellView> Cells { get; }

    public ImmutableArray<RiverSegment> Rivers { get; }

    public static TerrainMap Create(
        int widthCells, int heightCells, IEnumerable<CellView> cells, IEnumerable<RiverSegment>? rivers = null)
    {
        WorldScale.ValidateDimensions(widthCells, heightCells);
        ImmutableArray<CellView> all = [.. cells];
        if (all.Length != widthCells * heightCells)
        {
            throw new ArgumentException(
                $"Expected {widthCells * heightCells} cells but received {all.Length}.", nameof(cells));
        }

        foreach (CellView cell in all)
        {
            Validate(cell);
        }

        return new TerrainMap(widthCells, heightCells, 0, all, [.. rivers ?? []]);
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

        Validate(value);
        return new TerrainMap(
            WidthCells, HeightCells, Revision,
            Cells.SetItem(row * WidthCells + column, value), Rivers);
    }

    internal TerrainMap AtRevision(ulong revision) => new(WidthCells, HeightCells, revision, Cells, Rivers);

    private static void Validate(CellView cell)
    {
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
