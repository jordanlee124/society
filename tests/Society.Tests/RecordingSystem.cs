using Society.Simulation;

namespace Society.Tests;

/// <summary>Stands in for a future rule so tests can observe when and in what order it runs.</summary>
internal sealed class RecordingSystem(StepPhase phase, string key, Action<StepContext> action, int order = 0)
    : ISimulationSystem
{
    public StepPhase Phase { get; } = phase;

    public int Order { get; } = order;

    public string Key { get; } = key;

    public void Run(StepContext context) => action(context);
}
