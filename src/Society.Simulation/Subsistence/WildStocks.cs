using System.Runtime.CompilerServices;

namespace Society.Simulation;

/// <summary>What unfarmed land can hold. See "Wild resources" in docs/subsistence.md.</summary>
public static class WildStocks
{
    /// <summary>Mean flow of each permanent channel by the cell it starts in.</summary>
    private static readonly ConditionalWeakTable<TerrainMap, Dictionary<int, int>> PermanentFlows = [];

    /// <summary>The full stock of a cell, with zero for what it cannot have. A claimed field has no forage.</summary>
    public static Site Full(TerrainMap terrain, int cell, bool isClaimed, WildRules rules)
    {
        string biome = terrain.Cells[cell].BiomeKey;
        bool forage = !isClaimed && biome is (Biomes.Grass or Biomes.Forest or Biomes.Wetland);
        return new Site(
            cell, HasFish(terrain, cell, rules) ? rules.FishGramsPerSeason : 0,
            forage ? rules.ForageGramsPerSeason : 0, biome == Biomes.Forest ? rules.WoodCapacityGrams : 0);
    }

    /// <summary>The present stock of a cell, whether or not the environment lists it.</summary>
    public static Site At(WorldRecords records, int cell) => records.Environment.SiteAt(cell)
        ?? Full(records.Terrain, cell, records.Environment.FieldAt(cell) is not null, records.Catalogue.Wild);

    /// <summary>One pool for each cell, however many waters it touches.</summary>
    private static bool HasFish(TerrainMap terrain, int cell, WildRules rules)
    {
        if (terrain.Cells[cell].IsOpenWater)
        {
            return false;
        }

        if (PermanentFlows.GetValue(terrain, FlowsOf).GetValueOrDefault(cell) >= rules.RiverMeanLps)
        {
            return true;
        }

        int column = cell % terrain.WidthCells;
        int row = cell / terrain.WidthCells;
        foreach (var (x, y) in Drainage.Neighbours.AsSpan(0, 4))
        {
            if (terrain.TryCell(column + x, row + y, out CellView beside) && beside.IsOpenWater)
            {
                return terrain.SlopePpm(column, row) <= SiteMap.MaxWalkableSlopePpm;
            }
        }

        return false;
    }

    private static Dictionary<int, int> FlowsOf(TerrainMap terrain)
    {
        var flows = new Dictionary<int, int>();
        foreach (RiverSegment river in terrain.Rivers)
        {
            if (river.Regime == RiverRegime.Permanent)
            {
                int cell = (int)(river.Y1Cm / WorldScale.CmPerCell) * terrain.WidthCells + (int)(river.X1Cm / WorldScale.CmPerCell);
                flows.Add(cell, river.MeanFlowLps);
            }
        }

        return flows;
    }
}
