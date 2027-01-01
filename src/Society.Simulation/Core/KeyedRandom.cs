using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Society.Simulation;

/// <summary>Registry of random decision domains. Add new domains here and never reuse a number.</summary>
public static class RandomDomain
{
    public const uint Test = 0;
    public const uint Terrain = 1;
    public const uint Weather = 2;
    public const uint Births = 3;
    public const uint Mortality = 4;
    public const uint FoodTies = 5;
    public const uint JobTies = 6;
    public const uint FoundingSiteTies = 7;
}

/// <summary>
/// Stateless draws keyed by what is being decided. An unrelated draw cannot change an existing one.
/// </summary>
public static class KeyedRandom
{
    private const int KeyLength = 50;

    public static ulong Draw(ulong seed, ulong tick, ulong subject, uint domain, ulong slot, uint retry = 0)
    {
        Span<byte> key = stackalloc byte[KeyLength];
        "SOC-RNG-1\0"u8.CopyTo(key);
        BinaryPrimitives.WriteUInt64LittleEndian(key[10..], seed);
        BinaryPrimitives.WriteUInt64LittleEndian(key[18..], tick);
        BinaryPrimitives.WriteUInt64LittleEndian(key[26..], subject);
        BinaryPrimitives.WriteUInt32LittleEndian(key[34..], domain);
        BinaryPrimitives.WriteUInt64LittleEndian(key[38..], slot);
        BinaryPrimitives.WriteUInt32LittleEndian(key[46..], retry);

        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(key, digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }

    /// <summary>Uniform integer in [0, bound), rejecting the biased tail and retrying.</summary>
    public static ulong Below(ulong bound, ulong seed, ulong tick, ulong subject, uint domain, ulong slot)
    {
        ArgumentOutOfRangeException.ThrowIfZero(bound);
        for (uint retry = 0; ; retry++)
        {
            if (TryReduce(Draw(seed, tick, subject, domain, slot, retry), bound, out ulong value))
            {
                return value;
            }
        }
    }

    internal static bool TryReduce(ulong draw, ulong bound, out ulong value)
    {
        UInt128 limit = (UInt128.One << 64) / bound * bound;
        value = draw % bound;
        return draw < limit;
    }

    /// <summary>
    /// Ranks exact ties for one contest. The result ignores the order in which candidates are supplied.
    /// </summary>
    public static ulong[] RankTies(
        IEnumerable<ulong> candidateIds, ulong seed, ulong tick, uint domain, ulong contestId) =>
        candidateIds
            .Select(id => (Draw: Draw(seed, tick, id, domain, contestId), Id: id))
            .Order()
            .Select(entry => entry.Id)
            .ToArray();
}
