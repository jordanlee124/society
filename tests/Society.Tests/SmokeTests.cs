using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class SmokeTests
{
    // Version 6 is P2.2, in which households eat, heat and farm.
    [Fact]
    public void LibraryReportsItsRulesVersion() => Assert.Equal(6, SimulationInfo.RulesVersion);

    [Fact]
    public void LibraryHasNoGodotReference() =>
        Assert.DoesNotContain(
            typeof(SimulationInfo).Assembly.GetReferencedAssemblies(),
            a => a.Name!.Contains("Godot", StringComparison.OrdinalIgnoreCase));
}
