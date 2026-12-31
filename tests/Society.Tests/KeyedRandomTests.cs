using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class KeyedRandomTests
{
    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0, 11358414380243991775)]
    [InlineData(42, 24, 7, 1, 0, 0, 290808515911676903)]
    [InlineData(42, 24, 7, 1, 1, 0, 9792008657684742535)]
    public void DrawMatchesPublishedVector(
        ulong seed, ulong tick, ulong subject, uint domain, ulong slot, uint retry, ulong expected) =>
        Assert.Equal(expected, KeyedRandom.Draw(seed, tick, subject, domain, slot, retry));

    [Fact]
    public void UnrelatedDrawsLeaveExistingDrawsUnchanged()
    {
        ulong before = KeyedRandom.Draw(42, 24, 7, 1, 0);
        for (ulong subject = 100; subject < 200; subject++)
        {
            KeyedRandom.Draw(42, 24, subject, 1, 0);
        }

        Assert.Equal(before, KeyedRandom.Draw(42, 24, 7, 1, 0));
    }

    [Theory]
    [InlineData(1UL, ulong.MaxValue, true, 0UL)]
    [InlineData(3UL, ulong.MaxValue - 1, true, 2UL)]
    [InlineData(3UL, ulong.MaxValue, false, 0UL)]
    [InlineData(1UL << 63, ulong.MaxValue, true, (1UL << 63) - 1)]
    public void ReductionRejectsOnlyTheBiasedTail(ulong bound, ulong draw, bool accepted, ulong value)
    {
        Assert.Equal(accepted, KeyedRandom.TryReduce(draw, bound, out ulong actual));
        if (accepted)
        {
            Assert.Equal(value, actual);
        }
    }

    [Fact]
    public void BelowRetriesWithTheNextKeyWhenRejected()
    {
        // A bound just over half the range rejects almost half of all first draws.
        const ulong Bound = (1UL << 63) + 1;
        ulong subject = 0;
        while (KeyedRandom.Draw(1, 0, subject, RandomDomain.Test, 0) < Bound)
        {
            subject++;
        }

        uint retry = 1;
        while (KeyedRandom.Draw(1, 0, subject, RandomDomain.Test, 0, retry) >= Bound)
        {
            retry++;
        }

        Assert.Equal(
            KeyedRandom.Draw(1, 0, subject, RandomDomain.Test, 0, retry),
            KeyedRandom.Below(Bound, 1, 0, subject, RandomDomain.Test, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyedRandom.Below(0, 1, 0, 0, RandomDomain.Test, 0));
    }

    [Fact]
    public void TiesIgnoreCandidateOrderAndRotateAcrossWeeks()
    {
        var winners = new HashSet<ulong>();
        for (ulong week = 1; week <= 52; week++)
        {
            ulong tick = week * SimulationCalendar.HoursPerWeek;
            ulong[] ranked = KeyedRandom.RankTies([1, 2, 3], 42, tick, RandomDomain.JobTies, 9);

            Assert.Equal(ranked, KeyedRandom.RankTies([3, 1, 2], 42, tick, RandomDomain.JobTies, 9));
            Assert.Equal([1UL, 2UL, 3UL], ranked.Order());
            winners.Add(ranked[0]);
        }

        Assert.Equal(3, winners.Count);
    }
}
