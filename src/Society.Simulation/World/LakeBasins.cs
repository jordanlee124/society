namespace Society.Simulation;

/// <summary>
/// Digs a few basins into finished valleys, as ice or sinking ground would. The drainage rules then fill each to
/// its rim, so its shore follows the valley sides.
/// </summary>
internal static class LakeBasins
{
    private const int One = NoiseField.One;

    /// <summary>One basin may lie in each square block of this many cells.</summary>
    private const int BlockCells = 64;
    private const ulong ChancePercent = 40;
    private const int MinRadiusCells = 4;
    private const int MaxRadiusCells = 18;
    private const int CmPerRadiusCell = 220;

    /// <summary>Lowers land in place, never to 0 cm or below.</summary>
    public static void Dig(ulong seed, int width, int height, int[] elevationsCm, bool[] sea)
    {
        Drainage drainage = Drainage.Resolve(width, height, elevationsCm, sea);
        var shore = TerrainGenerator.Noise(seed, TerrainGenerator.Field.LakeShore, 12, 3, width, height);
        int[] original = [.. elevationsCm];
        for (int top = 0; top < height; top += BlockCells)
        {
            for (int left = 0; left < width; left += BlockCells)
            {
                ulong subject = ((ulong)(top / BlockCells) << 32) | (uint)(left / BlockCells);
                if (Draw(0, 100) >= ChancePercent)
                {
                    continue;
                }

                // Small lakes are the most common.
                int spread = (int)Draw(1, 1_000);
                int radius = MinRadiusCells + (MaxRadiusCells - MinRadiusCells) * spread / 1_000 * spread / 1_000;
                // A random point, moved downstream until it reaches a stream.
                int at = Math.Min(height - 1, top + (int)Draw(2, BlockCells)) * width
                    + Math.Min(width - 1, left + (int)Draw(3, BlockCells));
                while (drainage.Catchments[at] < Drainage.RiverCells && drainage.Parents[at] != Drainage.NoParent)
                {
                    at = drainage.Parents[at];
                }

                // The valley's direction, measured a lake's length downstream.
                int along = at;
                for (int step = 0; step < 2 * radius && drainage.Parents[along] != Drainage.NoParent; step++)
                {
                    along = drainage.Parents[along];
                }

                if (!sea[at])
                {
                    Dig(at % width, at / width, radius, along % width - at % width, along / width - at / width);
                }

                ulong Draw(ulong slot, ulong bound) => KeyedRandom.Below(
                    bound, seed, 0, subject, RandomDomain.Terrain, (ulong)TerrainGenerator.Field.Lakes * 16 + slot);
            }
        }

        void Dig(int centreColumn, int centreRow, int radius, long alongX, long alongY)
        {
            long alongSquared = Math.Max(1, alongX * alongX + alongY * alongY);
            for (int row = Math.Max(0, centreRow - 3 * radius); row <= Math.Min(height - 1, centreRow + 3 * radius); row++)
            {
                for (int column = Math.Max(0, centreColumn - 3 * radius); column <= Math.Min(width - 1, centreColumn + 3 * radius); column++)
                {
                    long x = column - centreColumn;
                    long y = row - centreRow;
                    // A bowl twice as long as it is wide, whose outline is pushed in and out by noise.
                    long reach = radius * (18L * shore.Sample(column, row) + One) / 10;
                    long lengthwise = x * alongX + y * alongY;
                    long squared = (x * x + y * y) * One - lengthwise * lengthwise * One / alongSquared * 3 / 4;
                    long bowl = One - squared * One / Math.Max(1, reach * reach / One);
                    int index = row * width + column;
                    if (bowl > 0 && !sea[index])
                    {
                        long depth = CmPerRadiusCell * radius * bowl / One;
                        elevationsCm[index] = (int)Math.Min(elevationsCm[index], Math.Max(1, original[index] - depth));
                    }
                }
            }
        }
    }
}
