using Society.Simulation;

namespace Society.Tests;

/// <summary>Stands in for a future rule so tests can observe when and in what order it runs.</summary>
internal sealed class RecordingSystem(StepPhase phase, string key, Action<StepContext> action, int order = 0, params string[] workKinds)
    : ISimulationSystem
{
    public StepPhase Phase { get; } = phase;

    public int Order { get; } = order;

    public string Key { get; } = key;

    public IReadOnlyCollection<string> WorkKinds { get; } = workKinds;

    public void Run(StepContext context) => action(context);
}

/// <summary>Stands in for a future command so tests can observe when it applies.</summary>
internal sealed class RecordingHandler(string kind, Action<StepContext, PendingCommand> action) : ICommandHandler
{
    public string Kind { get; } = kind;

    public void Handle(StepContext context, PendingCommand command) => action(context, command);
}
