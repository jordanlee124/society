namespace Society.Simulation;

/// <summary>Identifies the rules implemented by this library, for hosts and saves.</summary>
public static class SimulationInfo
{
    /// <summary>
    /// Bump, with a documented reason, whenever a change affects replay. Version 2 is P1.4: the same seed now
    /// generates eroded land with lakes, rivers, soil, biomes and deposits. Version 3 makes rivers depend on
    /// climate, which also changes fertility and biomes beside them and turns lakes that cannot stay full to salt pans.
    /// Version 4 is P2.1: a founders start surveys the map, breaks ties and creates the first camp. Version 5 is P2.4: two adults
    /// walk to woodland and back each day, and repeated walks wear in paths. Version 6 is P2.2: seasons, and households that fish, gather, farm, eat and
    /// burn fuel, with morning prices that never use a path before the day after it forms.
    /// </summary>
    public static int RulesVersion => 6;
}
