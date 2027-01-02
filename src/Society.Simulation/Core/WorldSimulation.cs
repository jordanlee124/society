using System.Collections.Immutable;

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

    /// <summary>
    /// Kinds of scheduled work this system claims with <see cref="StepContext.TakeWork"/>. Each run must take all
    /// due work of these kinds and no other, so that a host can tell from these whether it can continue a save.
    /// </summary>
    IReadOnlyCollection<string> WorkKinds => [];

    void Run(StepContext context);
}

/// <summary>Applies one kind of command. Commands of every kind share one recorded sequence.</summary>
public interface ICommandHandler
{
    string Kind { get; }

    void Handle(StepContext context, PendingCommand command);
}

/// <summary>What a system may read and change while one elapsed hour is resolved.</summary>
public sealed class StepContext
{
    private readonly WorldState _world;
    private readonly List<ScheduledWork> _work;
    private ISimulationSystem? _running;

    internal StepContext(WorldState world, TickBoundary boundary)
    {
        _world = world;
        Boundary = boundary;
        _work = world.TakeDueWork(boundary.Tick);
    }

    /// <summary>The boundary being committed, one hour after the last committed tick.</summary>
    public TickBoundary Boundary { get; }

    public ulong Seed => _world.Seed;

    public TerrainMap Terrain => _world.Terrain;

    /// <summary>Settlements in ID order.</summary>
    public ImmutableArray<Settlement> Settlements => _world.Settlements;

    /// <summary>People in ID order.</summary>
    public ImmutableArray<Person> People => _world.People;

    /// <summary>Households in ID order.</summary>
    public ImmutableArray<Household> Households => _world.Households;

    public WorldEnvironment Environment => _world.Environment;

    public Transport Transport => _world.Transport;

    public Definitions Definitions => _world.Definitions;

    /// <summary>The records that food, fuel and work decisions read, as they stand now.</summary>
    public WorldRecords Records => _world.Records;

    /// <summary>History so far, including what this step has recorded.</summary>
    public IReadOnlyList<HistoryEvent> Events => _world.Events;

    /// <summary>Commits new stocks and accounts for the same households in the same order.</summary>
    public void ReplaceHouseholds(ImmutableArray<Household> households) => _world.ReplaceHouseholds(households);

    public void ReplaceEnvironment(WorldEnvironment environment) => _world.ReplaceEnvironment(environment);

    /// <summary>Commits trips and wear, the people with their new positions, and how they moved in this hour.</summary>
    /// <param name="motion">In ID order, without those who did not move. Shown by views and never saved.</param>
    public void Move(Transport transport, ImmutableArray<Person> people, ImmutableArray<WalkRow> motion) =>
        _world.Move(transport, people, motion);

    /// <summary>Changes cells or rivers. The world assigns the next revision.</summary>
    public void ReplaceTerrain(TerrainMap terrain) => _world.ReplaceTerrain(terrain);

    public EntityRef IssueId(string type) => _world.IssueId(type);

    public void Record(string kind, EntityRef subject = default) =>
        _world.Record(Boundary.Tick, kind, subject);

    /// <summary>Records an event with its facts, actors, causes, cell and reason at this boundary.</summary>
    /// <param name="entry">Its ID and tick are filled in here.</param>
    /// <returns>The ID it was given.</returns>
    public ulong Record(HistoryEvent entry) => _world.Record(entry with { Tick = Boundary.Tick });

    public void Schedule(ulong dueTick, string kind, EntityRef subject = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dueTick, Boundary.Tick);
        _world.Schedule(dueTick, kind, subject);
    }

    /// <summary>Claims this boundary's scheduled work of one kind in recorded sequence.</summary>
    /// <exception cref="InvalidOperationException">The running system does not declare the kind.</exception>
    public IReadOnlyList<ScheduledWork> TakeWork(string kind)
    {
        if (_running?.WorkKinds.Contains(kind) != true)
        {
            throw new InvalidOperationException(
                $"{(_running is null ? "A command handler" : $"System '{_running.Key}'")} took scheduled work '{kind}' "
                + "without declaring it in WorkKinds.");
        }

        List<ScheduledWork> taken = _work.FindAll(w => w.Kind == kind);
        _work.RemoveAll(w => w.Kind == kind);
        return taken;
    }

    /// <summary>
    /// Applies due commands one at a time, so a later command sees the effects of an earlier one.
    /// A target that does not exist at that point, or an unknown kind, is recorded as rejected.
    /// </summary>
    internal void ApplyCommands(IReadOnlyDictionary<string, ICommandHandler> handlers)
    {
        foreach (PendingCommand command in _world.TakeDueCommands(Boundary.Tick))
        {
            bool stale = !command.Target.IsAbsent && !_world.WasIssued(command.Target);
            if (!stale && handlers.TryGetValue(command.Kind, out ICommandHandler? handler))
            {
                handler.Handle(this, command);
            }
            else
            {
                Record("command-rejected", command.Target);
            }
        }
    }

    internal void Run(ISimulationSystem system)
    {
        _running = system;
        system.Run(this);
        _running = null;
        int left = _work.FindIndex(work => system.WorkKinds.Contains(work.Kind));
        if (left >= 0)
        {
            throw new InvalidOperationException(
                $"System '{system.Key}' declares scheduled work '{_work[left].Kind}' but left it at tick {Boundary.Tick}.");
        }
    }

    internal void RequireAllWorkClaimed()
    {
        if (_work.Count > 0)
        {
            throw new InvalidOperationException(
                $"No system claimed scheduled work '{_work[0].Kind}' due at tick {Boundary.Tick}.");
        }
    }
}

/// <summary>Advances one world by whole hours in the contract's resolution order.</summary>
public sealed class WorldSimulation
{
    private readonly ISimulationSystem[] _systems;
    private readonly Dictionary<string, ICommandHandler> _commandHandlers;

    public WorldSimulation(
        WorldState world,
        IEnumerable<ISimulationSystem>? systems = null,
        IEnumerable<ICommandHandler>? commandHandlers = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.ThrowIfFaulted();
        World = world;
        _commandHandlers = (commandHandlers ?? []).ToDictionary(h => h.Kind, StringComparer.Ordinal);
        _systems = (systems ?? [])
            .OrderBy(s => s.Phase).ThenBy(s => s.Order).ThenBy(s => s.Key, StringComparer.Ordinal)
            .ToArray();
        string? duplicate = _systems.GroupBy(s => s.Key).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicate is not null)
        {
            throw new ArgumentException($"System key '{duplicate}' is registered twice.", nameof(systems));
        }
    }

    /// <summary>
    /// The rules that the game and the runner share. Register each new system and command handler here, so that both
    /// hosts and their saves agree on what can be continued.
    /// </summary>
    public static WorldSimulation CreateStandard(WorldState world) => new(world, SubsistenceSystems.Create());

    public WorldState World { get; }

    /// <summary>
    /// Kinds of queued commands and work that this simulation cannot resolve. A command needs a handler. Work needs
    /// a system that declares its kind and runs at the boundary when it is due. A host must not continue a world while
    /// any is listed.
    /// </summary>
    public IReadOnlyList<string> UnsupportedKinds() =>
        [.. World.PendingCommands.Select(c => c.Kind).Where(kind => !_commandHandlers.ContainsKey(kind))
            .Concat(World.ScheduledWork.Where(work => !CanResolve(work)).Select(work => work.Kind))
            .Distinct().Order(StringComparer.Ordinal)];

    private bool CanResolve(ScheduledWork work)
    {
        TickBoundary due = SimulationCalendar.BoundaryAt(work.DueTick);
        return _systems.Any(system => IsDue(system.Phase, due) && system.WorkKinds.Contains(work.Kind));
    }

    /// <summary>
    /// Closes one hour. If a system throws, the world may be part-way through a tick,
    /// so the world is marked as faulted. It can no longer be advanced, digested or saved.
    /// </summary>
    public void Step()
    {
        TickBoundary boundary = SimulationCalendar.BoundaryAt(checked(World.Tick + 1));
        World.BeginTick();
        var context = new StepContext(World, boundary);
        context.ApplyCommands(_commandHandlers);
        foreach (ISimulationSystem system in _systems)
        {
            if (IsDue(system.Phase, boundary))
            {
                context.Run(system);
            }
        }

        context.RequireAllWorkClaimed();
        World.CommitTick(boundary.Tick);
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
