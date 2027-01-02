namespace Society.Simulation;

/// <summary>How much gets done in a time. See "Travel and work" and "Fields" in docs/subsistence.md.</summary>
public static class WorkRates
{
    /// <summary>Whole grams or square metres finished after some seconds of work, without a limit.</summary>
    /// <param name="tool">Whether the worker has a tool. Ignored for work that never uses one.</param>
    public static long UnitsDone(string activity, long workedSeconds, bool tool, Season season, Catalogue catalogue) =>
        throw new NotImplementedException("P2.2");

    /// <summary>The least whole seconds that finish some units.</summary>
    public static long SecondsFor(string activity, long units, bool tool, Season season, Catalogue catalogue) =>
        throw new NotImplementedException("P2.2");
}
