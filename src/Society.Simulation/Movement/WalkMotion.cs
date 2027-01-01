namespace Society.Simulation;

/// <summary>Where a trip stands after a given time. Loading uses it to check what the hourly steps left.</summary>
internal static class WalkMotion
{
    /// <summary>The exact position, from the original ends of the current edge.</summary>
    public static PointCm PositionOf(Walker walker, int widthCells)
    {
        if (walker.EdgeIndex is not { } edge)
        {
            return Centre(walker.Stage == WalkStages.Survey ? walker.Cells[^1] : walker.Cells[0]);
        }

        bool back = walker.Stage == WalkStages.Return;
        PointCm from = Centre(walker.Cells[back ? edge + 1 : edge]);
        PointCm to = Centre(walker.Cells[back ? edge : edge + 1]);
        return new PointCm(Between(from.XCm, to.XCm), Between(from.YCm, to.YCm));

        // Integer division truncates the offset towards zero, as the contract asks.
        long Between(long start, long end) => start + (end - start) * walker.EdgeElapsedSeconds / walker.EdgeSeconds[edge];

        PointCm Centre(int cell) => PointCm.CentreOf(cell % widthCells, cell / widthCells);
    }

    /// <summary>The same trip after some seconds on duty, or still waiting at camp for null.</summary>
    public static Walker Progress(Walker trip, long? seconds, WalkingRules rules)
    {
        Walker rest = trip with { EdgeIndex = null, EdgeElapsedSeconds = 0, SurveyRemainingSeconds = rules.SurveySeconds, UsedSeconds = 0 };
        if (seconds is not { } left)
        {
            return rest with { Stage = WalkStages.Waiting };
        }

        rest = rest with { UsedSeconds = checked((int)left) };
        for (int edge = 0; edge < trip.EdgeSeconds.Length; edge++)
        {
            if (left < trip.EdgeSeconds[edge])
            {
                return rest with { Stage = WalkStages.Outbound, EdgeIndex = edge, EdgeElapsedSeconds = (int)left };
            }

            left -= trip.EdgeSeconds[edge];
        }

        if (left < rules.SurveySeconds)
        {
            return rest with { Stage = WalkStages.Survey, SurveyRemainingSeconds = rules.SurveySeconds - (int)left };
        }

        left -= rules.SurveySeconds;
        rest = rest with { SurveyRemainingSeconds = 0 };
        for (int edge = trip.EdgeSeconds.Length - 1; edge >= 0; edge--)
        {
            if (left < trip.EdgeSeconds[edge])
            {
                return rest with { Stage = WalkStages.Return, EdgeIndex = edge, EdgeElapsedSeconds = (int)left };
            }

            left -= trip.EdgeSeconds[edge];
        }

        return rest with { Stage = WalkStages.Done };
    }
}
