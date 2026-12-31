namespace Society.Simulation;

/// <summary>Finds the sea: cells at or below 0 cm that connect orthogonally to such a cell on the map edge.</summary>
internal static class SeaFlood
{
    public static bool[] Mark(int widthCells, int heightCells, ReadOnlySpan<int> elevationsCm)
    {
        WorldScale.ValidateDimensions(widthCells, heightCells);
        if (elevationsCm.Length != widthCells * heightCells)
        {
            throw new ArgumentException("Elevations must cover the map.", nameof(elevationsCm));
        }

        var sea = new bool[elevationsCm.Length];
        var open = new Stack<int>();
        for (int column = 0; column < widthCells; column++)
        {
            Visit(column, 0, elevationsCm);
            Visit(column, heightCells - 1, elevationsCm);
        }

        for (int row = 0; row < heightCells; row++)
        {
            Visit(0, row, elevationsCm);
            Visit(widthCells - 1, row, elevationsCm);
        }

        while (open.TryPop(out int index))
        {
            int column = index % widthCells;
            int row = index / widthCells;
            Visit(column, row - 1, elevationsCm);
            Visit(column + 1, row, elevationsCm);
            Visit(column, row + 1, elevationsCm);
            Visit(column - 1, row, elevationsCm);
        }

        return sea;

        void Visit(int column, int row, ReadOnlySpan<int> elevations)
        {
            if (column < 0 || row < 0 || column >= widthCells || row >= heightCells)
            {
                return;
            }

            int index = row * widthCells + column;
            if (!sea[index] && elevations[index] <= 0)
            {
                sea[index] = true;
                open.Push(index);
            }
        }
    }
}
