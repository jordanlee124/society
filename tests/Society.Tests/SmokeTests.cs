using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class SmokeTests
{
    // Version 5 is P2.4, in which adults walk each day.
    [Fact]
    public void LibraryReportsItsRulesVersion() => Assert.Equal(5, SimulationInfo.RulesVersion);

    [Fact]
    public void LibraryHasNoGodotReference() =>
        Assert.DoesNotContain(
            typeof(SimulationInfo).Assembly.GetReferencedAssemblies(),
            a => a.Name!.Contains("Godot", StringComparison.OrdinalIgnoreCase));
}
