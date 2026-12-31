namespace Society.Simulation;

/// <summary>Applies integer parts-per-million rates without losing fractions.</summary>
public static class PpmAccrual
{
    public const long Scale = 1_000_000;

    /// <summary>
    /// Returns the whole units accrued, divided towards zero, and carries the signed remainder.
    /// Throws <see cref="OverflowException"/> without changing the remainder if the result does not fit.
    /// </summary>
    public static long Accrue(long amount, long ratePpm, ref long remainder)
    {
        Int128 total = checked((Int128)amount * ratePpm + remainder);
        long whole = checked((long)(total / Scale));
        remainder = (long)(total % Scale);
        return whole;
    }
}
