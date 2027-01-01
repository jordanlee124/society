using System.Globalization;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// The world that a new game starts from. Without <c>--scenario</c> founders arrive on the runner's default region. With
/// it, the same options as the runner's choose the land, and <c>terrain</c> leaves it bare. Has no Godot types.
/// </summary>
public sealed record StartOptions(ulong Seed, int Width, int Height, TerrainSettings Settings, bool HasFounders)
{
    /// <param name="arguments">User arguments, after <c>--</c>. Ignored without a scenario, since checks have their own.</param>
    /// <exception cref="ArgumentException">The scenario is unknown, or an option does not fit it.</exception>
    public static StartOptions Parse(IReadOnlyList<string> arguments)
    {
        var options = new StartOptions(
            0, WorldScale.RegionCellsPerSide, WorldScale.RegionCellsPerSide, new TerrainSettings(), true);
        if (!arguments.Contains("--scenario"))
        {
            return options;
        }

        for (int i = 0; i < arguments.Count; i += 2)
        {
            string value = i + 1 < arguments.Count
                ? arguments[i + 1] : throw new ArgumentException($"{arguments[i]} needs a value.");
            options = (arguments[i], value) switch
            {
                ("--scenario", "founders" or "terrain") => options with { HasFounders = value == "founders" },
                ("--scenario", _) => throw new ArgumentException($"Unknown scenario {value}."),
                ("--seed", _) when ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) =>
                    options with { Seed = seed },
                ("--width", _) => options with { Width = Cells(value) },
                ("--height", _) => options with { Height = Cells(value) },
                ("--coast", "on" or "off") => options with { Settings = new TerrainSettings(value == "on") },
                _ => throw new ArgumentException($"{arguments[i]} {value} cannot be used with a scenario."),
            };
        }

        WorldScale.ValidateDimensions(options.Width, options.Height);
        return options;
    }

    public WorldState CreateWorld()
    {
        TerrainMap terrain = TerrainGenerator.Generate(Seed, Width, Height, Settings);
        return HasFounders ? WorldState.CreateFounders(Seed, terrain, Settings) : new WorldState(Seed, terrain, Settings);
    }

    private static int Cells(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int cells)
            ? cells : throw new ArgumentException($"'{value}' is not a number of cells.");
}
