using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>The season in progress, for the whole region.</summary>
/// <param name="RainPercent">Share of the season's normal rain.</param>
/// <param name="TemperatureOffsetDeciC">Added to a cell's annual mean.</param>
/// <param name="NormalRainPercent">The season's normal share of a cell's annual rain.</param>
public sealed record WeatherView(
    Season Season, ulong StartTick, int RainPercent, int TemperatureOffsetDeciC, int NormalRainPercent)
{
    public int TemperatureDeciC(CellView cell) => cell.TemperatureDeciC + TemperatureOffsetDeciC;

    /// <summary>Rain of the whole season in one cell.</summary>
    public int RainMm(CellView cell) => (int)((long)cell.AnnualRainMm * NormalRainPercent * RainPercent / 10_000);
}

/// <summary>A claimed field.</summary>
/// <param name="TargetM2">Area that one household sows in a year at most.</param>
public sealed record FieldView(int Column, int Row, Field Field, int TargetM2);

/// <summary>Wild stock of one cell and what it can hold.</summary>
/// <param name="Field">The field that claims this cell, or null.</param>
public sealed record SiteStockView(Site Now, Site Full, FieldView? Field);

/// <summary>One household at the committed tick.</summary>
/// <param name="Members">Living members by ID.</param>
/// <param name="Need">What it needs today.</param>
/// <param name="ProtectedSeedGrams">Grain at home that is kept for sowing and not counted as food.</param>
/// <param name="FoodMilli">Milli-rations in the food at home, without protected seed.</param>
/// <param name="Carried">Goods its members are carrying, which cannot be used until they are home.</param>
/// <param name="Field">Its field, or null before the first claim.</param>
public sealed record HouseholdView(
    Household Household, ImmutableArray<ulong> Members, DailyNeed Need, long ProtectedSeedGrams, long FoodMilli,
    Stock Carried, FieldView? Field)
{
    /// <summary>Tenths of a day that the food at home lasts, rounded down. Zero if nobody needs any.</summary>
    public long FoodTenthDays => Need.FoodMilli == 0 ? 0 : 10 * FoodMilli / Need.FoodMilli;

    public long FuelTenthDays => Need.FuelGrams == 0 ? 0 : 10 * Household.Stock.Firewood / Need.FuelGrams;
}
