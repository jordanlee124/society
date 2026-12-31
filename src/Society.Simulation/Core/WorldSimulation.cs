namespace Society.Simulation;

/// <summary>Resolution order within a tick. The numeric order is part of the replay contract.</summary>
public enum StepPhase
{
    Commands = 1,
    MovementAndWork = 2,
    SeasonStart = 3,
    ProductionAndPay = 4,
    MarketsAndPopulation = 5,
    WeeklyDecisions = 6,
    MonthlyPlanning = 7,
    YearlyReview = 8,
    Commit = 9,
}

/// <summary>One world rule. Systems run by phase, then order, then key, whatever order they are registered in.</summary>
public interface ISimulationSystem
{
    StepPhase Phase { get; }

    int Order { get; }

    string Key { get; }

    void Run(StepContext context);
}

/// <summary>What a system may read and change while one elapsed hour is resolved.</summary>
public sealed class StepContext
{
    private readonly WorldState _world;
    private readonly List<PendingCommand> _commands;
    private readonly List<ScheduledWork> _work;

    internal StepContext(WorldState world, TickBoundary boundary)
    {
        _world = world;
        Boundary = boundary;
        _commands = world.TakeDueCommands(boundary.Tick);
        _work = world.TakeDueWork(boundary.Tick);
    }

    /// <summary>The boundary being committed, one hour after the last committed tick.</summary>
    public TickBoundary Boundary { get; }

    public ulong Seed => _world.Seed;

    public TerrainMap Terrain
    {
        get => _world.Terrain;
        set => _world.ReplaceTerrain(value);
    }

    public EntityRef IssueId(string type) => _world.IssueId(type);

    public void Record(string kind, EntityRef subject = default) =>
        _world.Record(Boundary.Tick, kind, subject);

    public void Schedule(ulong dueTick, string kind, EntityRef subject = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dueTick, Boundary.Tick);
        _world.Schedule(dueTick, kind, subject);
    }

    /// <summary>Claims this boundary's commands of one kind in recorded sequence.</summary>
    public IReadOnlyList<PendingCommand> TakeCommands(string kind) => Take(_commands, c => c.Kind == kind);

    /// <summary>Claims this boundary's scheduled work of one kind in recorded sequence.</summary>
    public IReadOnlyList<ScheduledWork> TakeWork(string kind) => Take(_work, w => w.Kind == kind);

    internal void RejectStaleCommands() =>
        Reject(Take(_commands, c => !c.Target.IsAbsent && !_world.WasIssued(c.Target)));

    internal void RejectUnclaimedCommands() => Reject(Take(_commands, _ => true));

    internal void RequireAllWorkClaimed()
    {
        if (_work.Count > 0)
        {
            throw new InvalidOperationException(
                $"No system claimed scheduled work '{_work[0].Kind}' due at tick {Boundary.Tick}.");
        }
    }

    private void Reject(List<PendingCommand> commands)
    {
        foreach (PendingCommand command in commands)
        {
            Record("command-rejected", command.Target);
        }
    }

    private static List<T> Take<T>(List<T> source, Predicate<T> match)
    {
        List<T> taken = source.FindAll(match);
        source.RemoveAll(match);
        return taken;
    }
}

/// <summary>Advances one world by whole hours in the contract's resolution order.</summary>
public sealed class WorldSimulation
{
    private readonly ISimulationSystem[] _systems;
    private bool _faulted;

    public WorldSimulation(WorldState world, IEnumerable<ISimulationSystem>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        World = world;
        _systems = (systems ?? [])
            .OrderBy(s => s.Phase).ThenBy(s => s.Order).ThenBy(s => s.Key, StringComparer.Ordinal)
            .ToArray();
        string? duplicate = _systems.GroupBy(s => s.Key).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicate is not null)
        {
            throw new ArgumentException($"System key '{duplicate}' is registered twice.", nameof(systems));
        }
    }

    public WorldState World { get; }

    /// <summary>
    /// Closes one hour. If a system throws, the world may be part-way through a tick,
    /// so this instance refuses to continue and must be discarded.
    /// </summary>
    public void Step()
    {
        if (_faulted)
        {
            throw new InvalidOperationException("The simulation failed in an earlier step and cannot continue.");
        }

        _faulted = true;
        TickBoundary boundary = SimulationCalendar.BoundaryAt(checked(World.Tick + 1));
        var context = new StepContext(World, boundary);
        context.RejectStaleCommands();
        bool commandsClosed = false;
        foreach (ISimulationSystem system in _systems)
        {
            if (!commandsClosed && system.Phase > StepPhase.Commands)
            {
                context.RejectUnclaimedCommands();
                commandsClosed = true;
            }

            if (IsDue(system.Phase, boundary))
            {
                system.Run(context);
            }
        }

        context.RejectUnclaimedCommands();
        context.RequireAllWorkClaimed();
        World.CommitTick(boundary.Tick);
        _faulted = false;
    }

    public void Run(ulong ticks)
    {
        for (ulong i = 0; i < ticks; i++)
        {
            Step();
        }
    }

    private static bool IsDue(StepPhase phase, TickBoundary boundary) => phase switch
    {
        StepPhase.Commands or StepPhase.MovementAndWork or StepPhase.Commit => true,
        StepPhase.SeasonStart => boundary.IsSeason,
        StepPhase.ProductionAndPay or StepPhase.MarketsAndPopulation => boundary.IsMidnight,
        StepPhase.WeeklyDecisions => boundary.IsWeek,
        StepPhase.MonthlyPlanning => boundary.IsMonth,
        StepPhase.YearlyReview => boundary.IsYear,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unknown phase."),
    };
}
