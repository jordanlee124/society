using System.Runtime.CompilerServices;

namespace Society.Simulation;

/// <summary>Crop arithmetic. See "Fields" in docs/subsistence.md.</summary>
public static class CropYield
{
    private static readonly ConditionalWeakTable<TerrainMap, bool[]> ReliableCells = [];

    /// <summary>Grams from a fully tended area in a normal spring.</summary>
    public static long Normal(int sownM2, int fertilityPpm, CropRules rules) =>
        checked((long)((Int128)sownM2 * rules.NormalGramsPerM2 * fertilityPpm / PpmAccrual.Scale));

    /// <summary>Grams that the crop ripens to on 1 July.</summary>
    /// <param name="isReliable">Whether the cell is on a floodplain that is wet in every year.</param>
    public static long Ripe(int sownM2, int tendedM2, int fertilityPpm, bool isReliable, int springRainPercent, CropRules rules)
    {
        int moisture = isReliable ? 100 : Math.Min(rules.MaxRainCreditPercent, springRainPercent);
        long tended = tendedM2 * PpmAccrual.Scale + (sownM2 - tendedM2) * (long)rules.UntendedPpm;
        // Percent times two rates in millionths, in one division.
        Int128 scale = (Int128)100 * PpmAccrual.Scale * PpmAccrual.Scale;
        return checked((long)((Int128)rules.NormalGramsPerM2 * fertilityPpm * moisture * tended / scale));
    }

    /// <summary>Grams credited in total once some of the sown area has been cut.</summary>
    public static long Cut(long ripeGrams, int cutM2, int sownM2) =>
        sownM2 == 0 ? 0 : (long)((Int128)ripeGrams * cutM2 / sownM2);

    /// <summary>Whether a cell can be claimed as a field, whoever owns it and whether or not it is the camp.</summary>
    public static bool IsEligible(TerrainMap terrain, int cell, CropRules rules)
    {
        CellView land = terrain.Cells[cell];
        return land.BiomeKey == Biomes.Grass && land.FertilityPpm >= rules.MinFertilityPpm
            && terrain.SlopePpm(cell % terrain.WidthCells, cell / terrain.WidthCells) < rules.MaxSlopeExclusivePpm;
    }

    /// <summary>Whether a cell is on a reliable floodplain. Worked out once for each map.</summary>
    public static bool IsReliable(TerrainMap terrain, int cell) => ReliableCells.GetValue(terrain, static map =>
    {
        Drainage drainage = Drainage.Of(map);
        return [.. drainage.Floodplains(
            [.. map.Cells.Select(c => c.ElevationCm)], drainage.BySource(map.Rivers),
            [.. map.Cells.Select(c => c.BiomeKey == Biomes.Lake)]).Select(f => f == Floodplain.Reliable)];
    })[cell];
}
