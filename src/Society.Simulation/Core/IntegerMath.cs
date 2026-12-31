namespace Society.Simulation;

/// <summary>Exact integer helpers for authoritative results.</summary>
public static class IntegerMath
{
    /// <summary>The largest integer whose square is at most the value.</summary>
    public static long SquareRoot(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ulong rest = (ulong)value;
        ulong root = 0;
        for (ulong bit = 1UL << 62; bit > 0; bit >>= 2)
        {
            if (rest >= root + bit)
            {
                rest -= root + bit;
                root = (root >> 1) + bit;
            }
            else
            {
                root >>= 1;
            }
        }

        return (long)root;
    }
}
