namespace Society.Simulation;

/// <summary>Crop arithmetic. See "Fields" in docs/subsistence.md.</summary>
public static class CropYield
{
    /// <summary>Grams from a fully tended area in a normal spring.</summary>
    public static long Normal(int sownM2, int fertilityPpm, CropRules rules) => throw new NotImplementedException("P2.2");

    /// <summary>Grams that the crop ripens to on 1 July.</summary>
    /// <param name="isReliable">Whether the cell is on a floodplain that is wet in every year.</param>
    public static long Ripe(int sownM2, int tendedM2, int fertilityPpm, bool isReliable, int springRainPercent, CropRules rules) =>
        throw new NotImplementedException("P2.2");

    /// <summary>Grams credited in total once some of the sown area has been cut.</summary>
    public static long Cut(long ripeGrams, int cutM2, int sownM2) => throw new NotImplementedException("P2.2");

    /// <summary>Whether a cell can be claimed as a field, whoever owns it and whether or not it is the camp.</summary>
    public static bool IsEligible(TerrainMap terrain, int cell, CropRules rules) => throw new NotImplementedException("P2.2");

    /// <summary>Whether a cell is on a reliable floodplain. Worked out once for each map.</summary>
    public static bool IsReliable(TerrainMap terrain, int cell) => throw new NotImplementedException("P2.2");
}
