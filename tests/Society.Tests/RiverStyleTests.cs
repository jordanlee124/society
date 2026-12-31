using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class RiverStyleTests
{
    private static readonly int[] Flows = [0, 1, 2, 5, 20, 100, 499, 500, 2_000, 10_000, 100_000, 1_000_000];
    private static readonly double[] Zooms = [0.25, 0.5, 1, 1.5, 3, 6, 11.9, 12, 16, 40, 100, 400];

    [Fact]
    public void RiversAreNeverNarrowerThanLifeAndWidenWithFlowAndZoom()
    {
        foreach (RiverRegime regime in Enum.GetValues<RiverRegime>())
        {
            RiverSegment[] rivers = Rivers(regime);
            foreach (double zoom in Zooms)
            {
                double[] widths = [.. rivers.Select(r => RiverStyle.WidthPixels(r, zoom))];
                Assert.All(widths, w => Assert.True(w > 0));
                Assert.Equal(widths.Order(), widths);
                Assert.All(rivers.Zip(widths), p => Assert.True(p.Second >= TrueWidth(p.First, zoom) - 1e-9));
            }

            Assert.All(rivers, r =>
            {
                double[] widths = [.. Zooms.Select(z => RiverStyle.WidthPixels(r, z))];
                Assert.Equal(widths.Order(), widths);
            });
        }
    }

    [Fact]
    public void CloseUpRiversStayWithinHalfACellUnlessTheyAreWider()
    {
        foreach (RiverSegment river in Enum.GetValues<RiverRegime>().SelectMany(Rivers))
        {
            foreach (double zoom in Zooms.Where(z => z >= 16))
            {
                double limit = Math.Max(zoom / 2, TrueWidth(river, zoom));
                Assert.True(RiverStyle.WidthPixels(river, zoom) <= limit + 1e-9, $"{river} at {zoom}");
            }
        }
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(12)]
    [InlineData(100)]
    public void MajorRiverIsAtLeastTwiceAsWideAsAMinorOne(double zoom) => Assert.True(
        RiverStyle.WidthPixels(Permanent(10_000), zoom) >= 2 * RiverStyle.WidthPixels(Permanent(100), zoom));

    [Fact]
    public void ZoomingOutHidesTheSmallestChannelsFirst()
    {
        foreach (RiverRegime regime in Enum.GetValues<RiverRegime>())
        {
            RiverSegment[] rivers = Rivers(regime);
            // False sorts before true.
            Assert.All(Zooms, z => AssertRises(rivers.Select(r => RiverStyle.IsVisible(r, z))));
            Assert.All(rivers, r =>
            {
                AssertRises(Zooms.Select(z => RiverStyle.IsVisible(r, z)));
                Assert.True(RiverStyle.IsVisible(r, 12));
            });
        }

        static void AssertRises(IEnumerable<bool> shown)
        {
            bool[] all = [.. shown];
            Assert.Equal(all.Order(), all);
        }
    }

    [Fact]
    public void LargeRiversAlwaysShowAndTricklesHideOnTheWholeMap()
    {
        Assert.All(Zooms, z => Assert.True(RiverStyle.IsVisible(Permanent(500), z)));
        Assert.False(RiverStyle.IsVisible(new RiverSegment(0, 0, 0, 0, 1, 0), 1.5));
    }

    [Fact]
    public void EachRegimeHasItsOwnNameAndColour()
    {
        RiverRegime[] regimes = [RiverRegime.Permanent, RiverRegime.Seasonal, RiverRegime.DryBed];

        Assert.Equal(["River", "Seasonal stream", "Dry riverbed"], regimes.Select(RiverStyle.Name));
        Assert.Equal(3, regimes.Select(RiverStyle.Rgb).Distinct().Count());
        Assert.All(regimes, r => Assert.InRange(RiverStyle.Rgb(r), 0, 0xFFFFFF));
    }

    private static double TrueWidth(RiverSegment river, double zoom) => river.WidthCm / 10_000.0 * zoom;

    private static RiverSegment Permanent(int mean) => new(0, 0, 0, 0, mean, mean / 2);

    /// <summary>Every sample flow that the regime allows, from small to large.</summary>
    private static RiverSegment[] Rivers(RiverRegime regime) =>
        [.. Flows.Select(f => new RiverSegment(0, 0, 0, 0, f, regime == RiverRegime.Permanent ? f : 0))
            .Where(r => r.Regime == regime)];
}
