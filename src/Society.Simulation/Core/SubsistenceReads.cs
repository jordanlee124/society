using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Society.Simulation;

/// <summary>Answers a view's reads about households, fields and wild stocks for one committed tick, on demand.</summary>
internal sealed class SubsistenceReads(WorldRecords records, ulong tick)
{
    public WeatherView Weather
    {
        get
        {
            Weather now = records.Environment.Weather;
            WeatherRules rules = records.Catalogue.Weather;
            return new WeatherView(now.Season, now.StartTick, now.RainPercent,
                rules.TemperatureOffsetsDeciC[(int)now.Season], rules.NormalRainPercent[(int)now.Season]);
        }
    }

    public bool TryHousehold(ulong id, [NotNullWhen(true)] out HouseholdView? household)
    {
        household = records.Households.FirstOrDefault(h => h.Id == id) is { } found ? Describe(found) : null;
        return household is not null;
    }

    public QueryPage<HouseholdView> HouseholdsOf(ulong settlementId, ulong afterId, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IWorldView.MaxPageSize);
        Household[] found = [.. records.Households.Where(h => h.SettlementId == settlementId && h.Id > afterId).Take(limit + 1)];
        HouseholdView[] rows = [.. found.Take(limit).Select(Describe)];
        return new QueryPage<HouseholdView>(rows, found.Length > limit ? rows[^1].Household.Id : null, 0, found.Length);
    }

    public bool TrySite(int column, int row, [NotNullWhen(true)] out SiteStockView? site)
    {
        site = null;
        if (!records.Terrain.TryCell(column, row, out _))
        {
            return false;
        }

        int cell = row * records.Terrain.WidthCells + column;
        Field? field = records.Environment.FieldAt(cell);
        site = new SiteStockView(
            WildStocks.At(records, cell), WildStocks.Full(records.Terrain, cell, field is not null, records.Catalogue.Wild),
            field is null ? null : Describe(field));
        return true;
    }

    public IReadOnlyList<FieldView> FieldsIn(BoundsCm bounds) =>
        [.. records.Environment.Fields.Select(Describe).Where(f =>
        {
            PointCm at = PointCm.CentreOf(f.Column, f.Row);
            return at.XCm >= bounds.Left && at.XCm < bounds.Right && at.YCm >= bounds.Top && at.YCm < bounds.Bottom;
        })];

    private FieldView Describe(Field field) => new(
        field.Cell % records.Terrain.WidthCells, field.Cell / records.Terrain.WidthCells, field, records.Catalogue.Crop.MaxAreaM2);

    private HouseholdView Describe(Household household)
    {
        ImmutableArray<ulong> members =
            [.. records.People.Where(p => p.HouseholdId == household.Id && p.Life == LifeStatus.Alive).Select(p => p.Id)];
        ulong today = SimulationCalendar.DayAt(tick);
        long seed = HouseholdNeeds.ProtectedSeedGrams(today, household, records);
        NutritionRules rules = records.Catalogue.Nutrition;
        Stock home = household.Stock;
        // Twelve thousand parts to a ration, which every kind of food divides exactly.
        long parts = (home.Grain - seed) * (12_000 / rules.GrainGramsPerRation)
            + home.Fish * (12_000 / rules.FishGramsPerRation) + home.ForagedFood * (12_000 / rules.ForageGramsPerRation);
        Stock carried = members.Aggregate(Stock.Empty, (sum, id) => sum + (records.Transport.WalkerOf(id)?.Cargo ?? default));
        Field? field = records.Environment.FieldOf(household.Id);
        return new HouseholdView(
            household, members, HouseholdNeeds.On(today, household.Id, records), seed, parts / 12, carried,
            field is null ? null : Describe(field));
    }
}
