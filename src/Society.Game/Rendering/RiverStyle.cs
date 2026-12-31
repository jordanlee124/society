using Society.Simulation;

namespace Society.Game;

/// <summary>Width, zoom visibility, colour and name of river lines. Has no Godot types so that tests can compile it.</summary>
public static class RiverStyle
{
    /// <summary>About the fit zoom of a 512-cell map. Widths and dashes are designed here and grow slowly from it.</summary>
    private const double BasePixelsPerCell = 1.5;

    private const double EverythingPixelsPerCell = 12;
    private const double DryBedPixelsPerCell = 3;
    private const double SmallestFlowAtBaseLps = 60;
    private const double AlwaysShownPermanentLps = 500;

    /// <summary>
    /// Line width in logical pixels: a readable width that ranks rivers by mean flow, or the true width once that
    /// is larger. The readable part stays within half a cell when cells are at least 16 pixels wide.
    /// </summary>
    public static double WidthPixels(RiverSegment river, double pixelsPerCell)
    {
        double readable = (0.6 + 0.2 * Math.Pow(Math.Max(river.MeanFlowLps, 0), 0.3)) * Growth(pixelsPerCell);
        double cap = Math.Max(16, pixelsPerCell) / 2;
        return Math.Max(Math.Min(readable, cap), (double)river.WidthCm / WorldScale.CmPerCell * pixelsPerCell);
    }

    /// <summary>
    /// Whether to draw the river at this zoom. Leaves out the smallest flows first, and dry beds until they no
    /// longer clutter the map.
    /// </summary>
    public static bool IsVisible(RiverSegment river, double pixelsPerCell)
    {
        if (pixelsPerCell >= EverythingPixelsPerCell)
        {
            return true;
        }

        double ratio = BasePixelsPerCell / pixelsPerCell;
        double smallest = SmallestFlowAtBaseLps * ratio * ratio;
        return river.Regime switch
        {
            RiverRegime.Permanent => river.MeanFlowLps >= Math.Min(smallest, AlwaysShownPermanentLps),
            RiverRegime.Seasonal => river.MeanFlowLps >= smallest,
            _ => pixelsPerCell >= DryBedPixelsPerCell,
        };
    }

    /// <summary>The colour as 0xRRGGBB.</summary>
    public static int Rgb(RiverRegime regime) => regime switch
    {
        RiverRegime.Permanent => 0x1D4F80,
        RiverRegime.Seasonal => 0x1E7FDC,
        _ => 0x8F5A26,
    };

    public static string Name(RiverRegime regime) => regime switch
    {
        RiverRegime.Permanent => "River",
        RiverRegime.Seasonal => "Seasonal stream",
        _ => "Dry riverbed",
    };

    /// <summary>
    /// Dash and gap in logical pixels, with no gap for a solid line. Depends on zoom but not on flow, so that a
    /// pattern can run on along a river as it widens.
    /// </summary>
    public static (double Dash, double Gap) Pattern(RiverRegime regime, double pixelsPerCell)
    {
        double growth = Growth(pixelsPerCell);
        return regime switch
        {
            RiverRegime.Permanent => (1, 0),
            RiverRegime.Seasonal => (6 * growth, 3 * growth),
            _ => (2.5 * growth, 2.5 * growth),
        };
    }

    private static double Growth(double pixelsPerCell) => Math.Pow(pixelsPerCell / BasePixelsPerCell, 0.25);
}

/// <summary>How the segments of one terrain revision join up. Has no Godot types.</summary>
public sealed class RiverNetwork
{
    public const int None = -1;

    private readonly ILookup<RiverRegime, int> _byRegime;
    private readonly Dictionary<(long Column, long Row), int> _byCell;

    public RiverNetwork(IReadOnlyList<RiverSegment> rivers)
    {
        int count = rivers.Count;
        var byStart = new Dictionary<(long X, long Y), int>(count);
        _byCell = new Dictionary<(long Column, long Row), int>(count);
        for (int i = 0; i < count; i++)
        {
            RiverSegment river = rivers[i];
            byStart.TryAdd((river.X1Cm, river.Y1Cm), i);
            _byCell.TryAdd((river.X1Cm / WorldScale.CmPerCell, river.Y1Cm / WorldScale.CmPerCell), i);
        }

        var downstream = new int[count];
        var main = new int[count];
        Array.Fill(main, None);
        for (int i = 0; i < count; i++)
        {
            downstream[i] = byStart.GetValueOrDefault((rivers[i].X2Cm, rivers[i].Y2Cm), None);
            if (downstream[i] is var next and not None && (main[next] == None || Flow(i).CompareTo(Flow(main[next])) > 0))
            {
                main[next] = i;
            }
        }

        double[] toMouth = DistancesToMouth(rivers, downstream);
        Reaches = [.. rivers.Select((river, i) => new Reach(river, downstream[i], main[i], toMouth[i]))];
        _byRegime = Enumerable.Range(0, count).ToLookup(i => rivers[i].Regime);
        Regimes = _byRegime.Select(group => group.Key).ToHashSet();

        (int, int) Flow(int index) => (rivers[index].MeanFlowLps, rivers[index].DryFlowLps);
    }

    /// <summary>One segment with its neighbours, as indices or <see cref="None"/>.</summary>
    /// <param name="Main">The upstream segment with the largest flow.</param>
    /// <param name="ToMouthCells">
    /// Distance from the end of the segment to the end of the river. Every branch counts down to the same mouth, so
    /// dashes placed by it run on through confluences.
    /// </param>
    public readonly record struct Reach(RiverSegment River, int Downstream, int Main, double ToMouthCells);

    public IReadOnlyList<Reach> Reaches { get; }

    public IReadOnlySet<RiverRegime> Regimes { get; }

    /// <summary>Indices of the segments of one kind.</summary>
    public IEnumerable<int> OfRegime(RiverRegime regime) => _byRegime[regime];

    /// <summary>The river that starts in a cell.</summary>
    public RiverSegment? RiverFrom(int column, int row) =>
        _byCell.TryGetValue((column, row), out int index) ? Reaches[index].River : null;

    public static double LengthCells(RiverSegment river) =>
        Math.Sqrt(Math.Pow(river.X2Cm - river.X1Cm, 2) + Math.Pow(river.Y2Cm - river.Y1Cm, 2)) / WorldScale.CmPerCell;

    private static double[] DistancesToMouth(IReadOnlyList<RiverSegment> rivers, int[] downstream)
    {
        var distances = new double[downstream.Length];
        var known = new bool[downstream.Length];
        var path = new Stack<int>();
        for (int i = 0; i < downstream.Length; i++)
        {
            // Marked on the way down, so that a loop in a hand-built view still ends.
            for (int at = i; at != None && !known[at]; at = downstream[at])
            {
                known[at] = true;
                path.Push(at);
            }

            while (path.TryPop(out int at))
            {
                distances[at] = downstream[at] is var next and not None
                    ? distances[next] + LengthCells(rivers[next])
                    : 0;
            }
        }

        return distances;
    }
}
