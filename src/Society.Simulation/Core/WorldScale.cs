namespace Society.Simulation;

/// <summary>Terrain scale. One cell is a 100 m square measured in centimetres.</summary>
public static class WorldScale
{
    public const long CmPerCell = 10_000;

    /// <summary>Side of the regional map that a new game and the runner generate.</summary>
    public const int RegionCellsPerSide = 512;

    /// <summary>Guard against accidental allocations. The regional map is 512 cells per side.</summary>
    public const int MaxCellsPerSide = 4_096;

    public static void ValidateDimensions(int widthCells, int heightCells)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(widthCells, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(widthCells, MaxCellsPerSide);
        ArgumentOutOfRangeException.ThrowIfLessThan(heightCells, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(heightCells, MaxCellsPerSide);
    }

    /// <summary>Resolves a position to a cell. Lower edges are included and upper edges excluded.</summary>
    public static bool TryCellAtCm(
        int widthCells, int heightCells, long xCm, long yCm, out int column, out int row)
    {
        column = 0;
        row = 0;
        // Reject before dividing: truncation would otherwise place -1 cm in cell 0.
        if (xCm < 0 || yCm < 0 || xCm >= widthCells * CmPerCell || yCm >= heightCells * CmPerCell)
        {
            return false;
        }

        column = (int)(xCm / CmPerCell);
        row = (int)(yCm / CmPerCell);
        return true;
    }
}
