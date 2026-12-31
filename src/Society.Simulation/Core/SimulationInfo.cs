namespace Society.Simulation;

/// <summary>Identifies the rules implemented by this library, for hosts and saves.</summary>
public static class SimulationInfo
{
    /// <summary>
    /// Bump, with a documented reason, whenever a change affects replay. Version 2 is P1.4: the same seed now
    /// generates eroded land with lakes, rivers, soil, biomes and deposits.
    /// </summary>
    public static int RulesVersion => 2;
}
