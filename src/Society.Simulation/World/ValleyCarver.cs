namespace Society.Simulation;

/// <summary>
/// Cuts valleys through the rims of closed basins. Noise alone leaves about a fifth of the land under lakes, with
/// rivers that stop at the first hollow. Basins deeper than the largest cut keep a lake.
/// </summary>
internal static class ValleyCarver
{
    private const int MaxCutCm = 4_000;

    /// <summary>How much shallower the cut gets per 100 m away from the channel.</summary>
    private const int BankCmPerCell = 400;

    /// <summary>Sloping the banks can leave small new hollows, which the later passes open.</summary>
    private const int Passes = 3;

    /// <summary>Lowers land in place. The sea is unchanged and land stays above 0 cm.</summary>
    public static void Carve(int width, int height, int[] elevationsCm, bool[] sea)
    {
        int[] original = [.. elevationsCm];
        for (int pass = 0; pass < Passes; pass++)
        {
            Drainage flow = Drainage.Resolve(width, height, elevationsCm, sea, alongGround: true);
            int[] cuts = ChannelCuts(flow, original, elevationsCm, sea);
            SlopeBanks(width, height, elevationsCm, cuts);
            for (int index = 0; index < cuts.Length; index++)
            {
                if (!sea[index])
                {
                    elevationsCm[index] = Math.Max(Floor(original[index]), elevationsCm[index] - cuts[index]);
                }
            }
        }
    }

    /// <summary>
    /// The lowest a cell can be cut over all passes. A hollow already at or below 0 cm, cut off from the sea, stays.
    /// </summary>
    private static int Floor(int originalCm) => Math.Min(originalCm, Math.Max(1, originalCm - MaxCutCm));

    /// <summary>Follows the flow from each basin floor and finds how far each cell must drop to let water out.</summary>
    private static int[] ChannelCuts(Drainage drainage, int[] original, int[] elevations, bool[] sea)
    {
        int[] beds = [.. elevations];
        for (int i = beds.Length - 1; i >= 0; i--)
        {
            int index = drainage.Order[i];
            int parent = drainage.Parents[index];
            if (parent != Drainage.NoParent && !sea[parent])
            {
                beds[parent] = Math.Min(beds[parent], Math.Max(Floor(original[parent]), beds[index] - 1));
            }
        }

        return [.. elevations.Zip(beds, (ground, bed) => ground - bed)];
    }

    /// <summary>
    /// Spreads each cut outwards, so a channel lies in a valley instead of a one-cell trench. A bank never drops
    /// below the ground it slopes towards.
    /// </summary>
    private static void SlopeBanks(int width, int height, int[] elevations, int[] cuts)
    {
        // Two sweeps carry each cut over straight and diagonal steps.
        for (int index = 0; index < cuts.Length; index++)
        {
            Reach(index, -1, 0, BankCmPerCell);
            Reach(index, -1, -1, BankCmPerCell * 7 / 5);
            Reach(index, 0, -1, BankCmPerCell);
            Reach(index, 1, -1, BankCmPerCell * 7 / 5);
        }

        for (int index = cuts.Length - 1; index >= 0; index--)
        {
            Reach(index, 1, 0, BankCmPerCell);
            Reach(index, 1, 1, BankCmPerCell * 7 / 5);
            Reach(index, 0, 1, BankCmPerCell);
            Reach(index, -1, 1, BankCmPerCell * 7 / 5);
        }

        void Reach(int index, int x, int y, int decay)
        {
            int column = index % width + x;
            int row = index / width + y;
            if (column >= 0 && row >= 0 && column < width && row < height)
            {
                int towards = row * width + column;
                int drop = elevations[index] - (elevations[towards] - cuts[towards]);
                cuts[index] = Math.Max(cuts[index], Math.Min(cuts[towards] - decay, drop));
            }
        }
    }
}
