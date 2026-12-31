namespace Society.Simulation;

/// <summary>Water moving through one map in an average year. See docs/systems/world.md, "River flow".</summary>
public sealed class Hydrology
{
    /// <summary>Flow leaving each cell, averaged over the year, in cubic metres per year. For sea, what it receives.</summary>
    public ReadOnlySpan<long> MeanFlows => throw new NotImplementedException();

    /// <summary>Flow leaving each cell in the dry season, as a yearly rate in cubic metres.</summary>
    public ReadOnlySpan<long> DryFlows => throw new NotImplementedException();

    /// <summary>Water each cell takes from the mean flow, by lake evaporation or seepage from a channel.</summary>
    public ReadOnlySpan<long> Losses => throw new NotImplementedException();

    /// <summary>Uses elevation, temperature, rain, sea and the drainage of the map. Ignores its other fields.</summary>
    public static Hydrology Of(TerrainMap terrain, Drainage drainage) => throw new NotImplementedException();

    /// <summary>Yearly evaporation that heat could drive from open water, in millimetres.</summary>
    public static int PotentialEvaporationMm(int temperatureDeciC) => throw new NotImplementedException();

    /// <summary>Rain that land neither evaporates nor transpires, in millimetres per year.</summary>
    public static int RunoffMm(int annualRainMm, int temperatureDeciC) => throw new NotImplementedException();
}
