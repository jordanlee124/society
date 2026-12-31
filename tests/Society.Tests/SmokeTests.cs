using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class SmokeTests
{
    [Fact]
    public void LibraryReportsRulesVersionOne() => Assert.Equal(1, SimulationInfo.RulesVersion);

    [Fact]
    public void LibraryHasNoGodotReference() =>
        Assert.DoesNotContain(
            typeof(SimulationInfo).Assembly.GetReferencedAssemblies(),
            a => a.Name!.Contains("Godot", StringComparison.OrdinalIgnoreCase));
}
