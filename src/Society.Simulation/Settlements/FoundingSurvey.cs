using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>One evaluation of every cell by a founding group. See docs/founding.md, "One decision rule".</summary>
/// <param name="Rejected">A count for each of <see cref="SiteRejections.InOrder"/>, by ordinal key.</param>
public sealed record FoundingSurvey(
    int EligibleCount, ImmutableSortedDictionary<string, int> Rejected,
    FoundingCandidate? Winner, FoundingCandidate? RunnerUp)
{
    /// <param name="occupiedCells">Cell indices of reserved or existing camps.</param>
    public static FoundingSurvey Of(
        ulong seed, TerrainMap terrain, SiteRules rules, IReadOnlySet<int>? occupiedCells = null) =>
        throw new NotImplementedException();

    /// <summary>The first two candidates in rank order, whatever order they are supplied in.</summary>
    public static (FoundingCandidate? Winner, FoundingCandidate? RunnerUp) BestTwo(
        ulong seed, int widthCells, IEnumerable<FoundingCandidate> eligible) => throw new NotImplementedException();

    /// <summary>Negative if the first candidate ranks above the second.</summary>
    public static int CompareRank(ulong seed, int widthCells, FoundingCandidate first, FoundingCandidate second) =>
        throw new NotImplementedException();

    /// <summary>Full up to the full-credit distance, then falling evenly to zero at the reach.</summary>
    public static int WoodPpm(long distanceCm, SiteRules rules) => throw new NotImplementedException();

    public static int FoundingPpm(int geographyPpm, int woodPpm, SiteRules rules) => throw new NotImplementedException();
}
