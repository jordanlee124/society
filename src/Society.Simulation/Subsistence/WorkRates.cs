namespace Society.Simulation;

/// <summary>How much gets done in a time. See "Travel and work" and "Fields" in docs/subsistence.md.</summary>
public static class WorkRates
{
    private const int SecondsPerHour = 3_600;

    /// <summary>Whole grams or square metres finished after some seconds of work, without a limit.</summary>
    /// <param name="tool">Whether the worker has a tool. Ignored for work that never uses one.</param>
    public static long UnitsDone(string activity, long workedSeconds, bool tool, Season season, Catalogue catalogue)
    {
        var (units, seconds) = Pace(activity, tool, season, catalogue);
        return checked((long)(workedSeconds * units / seconds));
    }

    /// <summary>The least whole seconds that finish some units.</summary>
    public static long SecondsFor(string activity, long units, bool tool, Season season, Catalogue catalogue)
    {
        var (done, seconds) = Pace(activity, tool, season, catalogue);
        return checked((long)((units * seconds + done - 1) / done));
    }

    /// <summary>The pace as an exact fraction, so that no hour is rounded on its own.</summary>
    private static (Int128 Units, Int128 Seconds) Pace(string activity, bool tool, Season season, Catalogue catalogue)
    {
        WildRules wild = catalogue.Wild;
        CropRules crop = catalogue.Crop;
        long speed = Activities.UsesTool(activity) && !tool ? catalogue.Work.WithoutToolPpm : PpmAccrual.Scale;
        return activity switch
        {
            Activities.Fish => Hourly(wild.FishGramsPerHour),
            Activities.Forage => Hourly(wild.ForageGramsPerHour[(int)season]),
            Activities.Wood => Hourly(wild.WoodGramsPerHour),
            Activities.Haul => Hourly(catalogue.Work.HaulGramsPerHour),
            Activities.Sow => Area(crop.SowSecondsPerM2),
            Activities.Tend => Area(crop.TendSecondsPerM2),
            Activities.Cut => Area(crop.CutSecondsPerM2),
            _ => throw new ArgumentOutOfRangeException(nameof(activity), activity, "Unknown activity."),
        };

        (Int128, Int128) Hourly(long grams) => ((Int128)grams * speed, SecondsPerHour * PpmAccrual.Scale);

        (Int128, Int128) Area(int secondsPerM2) => (speed, secondsPerM2 * PpmAccrual.Scale);
    }
}
