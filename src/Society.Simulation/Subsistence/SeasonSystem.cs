using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Fixes the crop when summer starts, closes it when autumn does, and then brings the new season's weather.</summary>
internal sealed class SeasonSystem : ISimulationSystem
{
    public StepPhase Phase => StepPhase.SeasonStart;

    public int Order => 0;

    public string Key => "season";

    public void Run(StepContext context)
    {
        ulong tick = context.Boundary.Tick;
        switch (SimulationCalendar.SeasonAt(tick))
        {
            case Season.Summer:
                Ripen(context);
                break;
            case Season.Autumn:
                Close(context);
                break;
        }

        context.ReplaceEnvironment(context.Environment with { Weather = context.Definitions.WeatherAt(context.Seed, tick) });
    }

    /// <summary>The weather is still that of spring here.</summary>
    private static void Ripen(StepContext context)
    {
        var edit = new StepEdit(context);
        int rain = context.Environment.Weather.RainPercent;
        foreach (Field field in context.Environment.Fields.Where(f => f.SownM2 > 0))
        {
            edit.Set(field with
            {
                SpringRainPercent = rain,
                RipeGrams = CropYield.Ripe(
                    field.SownM2, field.TendedM2, context.Terrain.Cells[field.Cell].FertilityPpm,
                    CropYield.IsReliable(context.Terrain, field.Cell), rain, edit.Catalogue.Crop),
            });
        }

        edit.Commit();
    }

    /// <summary>What still stands is lost. Cut grain and the claim stay.</summary>
    private static void Close(StepContext context)
    {
        var edit = new StepEdit(context);
        foreach (Field field in context.Environment.Fields.Where(f => f.SownM2 > 0).OrderBy(f => f.HouseholdId))
        {
            long lost = field.RipeGrams - CropYield.Cut(field.RipeGrams, field.CutM2, field.SownM2);
            if (field.RipeGrams == 0 || field.CutM2 < field.SownM2)
            {
                CropRules rules = edit.Catalogue.Crop;
                int fertility = context.Terrain.Cells[field.Cell].FertilityPpm;
                context.Record(new HistoryEvent(
                    0, context.Boundary.Tick, SubsistenceEvents.CropFailed, new EntityRef(EntityTypes.Household, field.HouseholdId))
                {
                    Cell = (field.Cell % context.Terrain.WidthCells, field.Cell / context.Terrain.WidthCells),
                    Facts = new CropFailureFacts(
                        field.SownM2, field.TendedM2, field.CutM2, fertility, field.SpringRainPercent!.Value,
                        CropYield.IsReliable(context.Terrain, field.Cell), CropYield.Normal(field.SownM2, fertility, rules),
                        field.RipeGrams, lost),
                    Reason = field.RipeGrams == 0 ? SubsistenceEvents.ZeroYield : SubsistenceEvents.MissedCut,
                });
            }

            edit.Count(field.HouseholdId, Totals.Zero with { UncutLossGrams = lost });
            edit.Set(Field.Claimed(field.Cell, field.HouseholdId) with
            {
                StoredGrams = field.StoredGrams, LossRemainder = field.LossRemainder,
            });
        }

        edit.Commit();
    }
}
