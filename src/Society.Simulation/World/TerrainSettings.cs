namespace Society.Simulation;

/// <summary>Generation choices beyond seed and dimensions. Saved with the world, so replay can regenerate it.</summary>
/// <param name="HasCoastline">
/// Lowers one map side, chosen by the seed, below sea level. Otherwise all land lies above 0 cm and there is no sea.
/// </param>
public sealed record TerrainSettings(bool HasCoastline = true);
