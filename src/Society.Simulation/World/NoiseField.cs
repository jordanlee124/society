namespace Society.Simulation;

/// <summary>
/// Smooth integer noise. Every octave interpolates keyed draws placed on a square lattice, so a value depends
/// only on the seed, field and cell, never on the map dimensions or the order of evaluation.
/// </summary>
internal sealed class NoiseField
{
    /// <summary>Fixed-point one. Samples lie in [0, One).</summary>
    public const int One = 1 << 16;

    private const int SlotsPerField = 16;

    private readonly Octave[] _octaves;
    private readonly long _totalWeight;

    /// <param name="periodCells">Lattice spacing of the first octave. Each further octave halves it.</param>
    public NoiseField(ulong seed, ulong field, int periodCells, int octaves, int widthCells, int heightCells)
    {
        if (octaves is < 1 or > SlotsPerField || periodCells >> (octaves - 1) < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(octaves), octaves, "The last octave needs a period of at least one cell.");
        }

        _octaves = new Octave[octaves];
        for (int i = 0; i < octaves; i++)
        {
            _octaves[i] = new Octave(
                seed, field * SlotsPerField + (ulong)i, periodCells >> i, 1L << (octaves - 1 - i), widthCells, heightCells);
        }

        _totalWeight = (1L << octaves) - 1;
    }

    public int Sample(int column, int row)
    {
        long sum = 0;
        foreach (Octave octave in _octaves)
        {
            sum += octave.Weight * octave.Sample(column, row);
        }

        return (int)(sum / _totalWeight);
    }

    private sealed class Octave
    {
        private readonly int _period;
        private readonly int _columns;
        private readonly int[] _nodes;
        private readonly int[] _ease;

        public Octave(ulong seed, ulong slot, int period, long weight, int widthCells, int heightCells)
        {
            Weight = weight;
            _period = period;
            _columns = (widthCells - 1) / period + 2;
            int rows = (heightCells - 1) / period + 2;
            _nodes = new int[_columns * rows];
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < _columns; column++)
                {
                    // The subject packs lattice coordinates, which stay the same when the map grows.
                    ulong node = ((ulong)row << 32) | (uint)column;
                    _nodes[row * _columns + column] =
                        (int)(KeyedRandom.Draw(seed, 0, node, RandomDomain.Terrain, slot) >> 48);
                }
            }

            // Smoothstep, 3t² − 2t³, for each offset within a lattice square.
            long cube = (long)period * period * period;
            _ease = new int[period];
            for (long t = 0; t < period; t++)
            {
                _ease[t] = (int)(t * t * (3 * period - 2 * t) * One / cube);
            }
        }

        public long Weight { get; }

        public long Sample(int column, int row)
        {
            int left = column / _period;
            int top = row / _period;
            long across = _ease[column - left * _period];
            long down = _ease[row - top * _period];
            int node = top * _columns + left;
            long upper = _nodes[node] * (One - across) + _nodes[node + 1] * across;
            long lower = _nodes[node + _columns] * (One - across) + _nodes[node + _columns + 1] * across;
            return (upper * (One - down) + lower * down) >> 32;
        }
    }
}
