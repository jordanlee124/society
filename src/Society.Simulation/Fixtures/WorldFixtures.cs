namespace Society.Simulation;

/// <summary>Hand-built worlds shared by Godot, the runner and tests.</summary>
public static class WorldFixtures
{
    /// <summary>
    /// An independent 2 × 2 world with four distinct cells and one synthetic river
    /// along the top row, from the grass cell to the lake.
    /// </summary>
    public static IWorldHost CreateTiny() => new WorldHost(new WorldSimulation(CreateTinyWorld()));

    /// <summary>The state behind <see cref="CreateTiny"/>, for hosts that need digests.</summary>
    public static WorldState CreateTinyWorld() => new(0, TerrainMap.Create(
        2, 2,
        [
            new CellView(1200, 165, 800, 800_000, Biomes.Grass, false),
            new CellView(500, 170, 850, 0, Biomes.Lake, true),
            new CellView(1600, 150, 920, 600_000, Biomes.Forest, false),
            new CellView(4000, 125, 650, 100_000, Biomes.Rock, false),
        ],
        [new RiverSegment(5000, 5000, 15000, 5000, 900, 400)]));
}
