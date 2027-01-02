namespace Society.Simulation;

/// <summary>What unfarmed land can hold. See "Wild resources" in docs/subsistence.md.</summary>
public static class WildStocks
{
    /// <summary>The full stock of a cell, with zero for what it cannot have. A claimed field has no forage.</summary>
    public static Site Full(TerrainMap terrain, int cell, bool isClaimed, WildRules rules) => throw new NotImplementedException("P2.2");

    /// <summary>The present stock of a cell, whether or not the environment lists it.</summary>
    public static Site At(WorldRecords records, int cell) => throw new NotImplementedException("P2.2");
}
