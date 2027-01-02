using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>An ordered instruction for one boundary, such as a recorded player or scenario input.</summary>
public readonly record struct PendingCommand(ulong DueTick, ulong Sequence, string Kind, EntityRef Target);

/// <summary>Work the simulation has committed to resolve at a later boundary.</summary>
public readonly record struct ScheduledWork(ulong DueTick, ulong Sequence, string Kind, EntityRef Subject);

/// <summary>A committed fact about the world. Most events use only the four main fields.</summary>
public sealed record HistoryEvent(ulong Id, ulong Tick, string Kind, EntityRef Subject)
{
    /// <summary>Who took part, ordered by type, then ID, without repeats.</summary>
    public ImmutableArray<EntityRef> Actors { get; init; } = [];

    /// <summary>Rising IDs of the earlier events that led to this one.</summary>
    public ImmutableArray<ulong> Causes { get; init; } = [];

    /// <summary>Where it happened, or null.</summary>
    public (int Column, int Row)? Cell { get; init; }

    /// <summary>The numbers that explain it, in the record its kind calls for. Null for a kind without any.</summary>
    public EventFacts? Facts { get; init; }

    /// <summary>A stable identifier, or null.</summary>
    public string? Reason { get; init; }
}

/// <summary>All authoritative state. Only the simulation advances it.</summary>
public sealed class WorldState
{
    /// <summary>
    /// Version 2 added terrain deposits in P1.4. Version 3 added flow to river segments. Version 4 added settlements,
    /// households, people and the longer history record in P2.1. Version 5 added transport in P2.4. Version 6 added the
    /// environment, household accounts and work trips in P2.2.
    /// </summary>
    public const int SchemaVersion = 6;

    private readonly SortedDictionary<string, ulong> _nextIds = new(StringComparer.Ordinal);
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), PendingCommand> _commands = [];
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), ScheduledWork> _work = [];
    private readonly List<HistoryEvent> _events = [];
    private bool _tickOpen;

    /// <param name="settings">How the terrain was generated, or null for a hand-built map.</param>
    /// <param name="definitions">Null for <see cref="Definitions.Standard"/>.</param>
    public WorldState(ulong seed, TerrainMap terrain, TerrainSettings? settings = null, Definitions? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        Seed = seed;
        Terrain = terrain;
        Settings = settings;
        Definitions = definitions ?? Definitions.Standard;
        Environment = WorldEnvironment.Start(Definitions.WeatherAt(seed, 0));
    }

    /// <summary>A new world at tick 0 with generated terrain.</summary>
    public static WorldState Generate(ulong seed, int widthCells, int heightCells, TerrainSettings settings) =>
        new(seed, TerrainGenerator.Generate(seed, widthCells, heightCells, settings), settings);

    /// <summary>
    /// A new world at tick 0 in which one arriving group has surveyed the whole map and either made camp at the best
    /// viable site or found none. Both outcomes are valid and record one event.
    /// </summary>
    public static WorldState CreateFounders(
        ulong seed, TerrainMap terrain, TerrainSettings? settings, Definitions? definitions = null)
    {
        var world = new WorldState(seed, terrain, settings, definitions);
        Catalogue catalogue = world.Definitions.Catalogue;
        FoundingStart start = FoundingStart.From(
            FoundingSurvey.Of(seed, terrain, catalogue.Site), catalogue, type => world.IssueId(type).Id);
        world.Settlements = start.Settlements;
        world.Households = start.Households;
        world.People = start.People;
        world._events.Add(start.Event);
        return world;
    }

    /// <summary>Quantity of every good over some households, at the camp.</summary>
    public static Stock TotalStock(IEnumerable<Household> households) =>
        households.Aggregate(Stock.Empty, (sum, household) => sum + household.Stock);

    /// <summary>
    /// A world exactly as saved. The caller has checked queue order, sequences, counters and event order.
    /// Going through <see cref="TryEnqueue"/> instead would refuse a waiting command below the cursor.
    /// </summary>
    internal static WorldState Restore(
        ulong seed, TerrainSettings? settings, TerrainMap terrain, ulong tick, ulong commandCursor,
        IEnumerable<KeyValuePair<string, ulong>> nextIds, IEnumerable<PendingCommand> commands,
        IEnumerable<ScheduledWork> work, IEnumerable<HistoryEvent> events, ImmutableArray<Settlement> settlements,
        ImmutableArray<Household> households, ImmutableArray<Person> people, Transport transport,
        WorldEnvironment environment, Definitions definitions)
    {
        var world = new WorldState(seed, terrain, settings, definitions)
        {
            Environment = environment,
            Tick = tick,
            CommandCursor = commandCursor,
            Settlements = settlements,
            Households = households,
            People = people,
            Transport = transport,
        };
        foreach (var (type, next) in nextIds)
        {
            world._nextIds.Add(type, next);
        }

        foreach (PendingCommand command in commands)
        {
            world._commands.Add((command.DueTick, command.Sequence), command);
        }

        foreach (ScheduledWork item in work)
        {
            world._work.Add((item.DueTick, item.Sequence), item);
        }

        world._events.AddRange(events);
        return world;
    }

    public ulong Seed { get; }

    public TerrainSettings? Settings { get; }

    public Definitions Definitions { get; }

    public ulong Tick { get; private set; }

    public TerrainMap Terrain { get; private set; }

    /// <summary>Next ID per entity type. A type that never issued an ID is omitted and starts at 1.</summary>
    public IEnumerable<KeyValuePair<string, ulong>> NextIds => _nextIds;

    public IEnumerable<PendingCommand> PendingCommands => _commands.Values;

    public IEnumerable<ScheduledWork> ScheduledWork => _work.Values;

    public IReadOnlyList<HistoryEvent> Events => _events.AsReadOnly();

    /// <summary>Settlements in ID order.</summary>
    public ImmutableArray<Settlement> Settlements { get; private set; } = [];

    /// <summary>Households in ID order.</summary>
    public ImmutableArray<Household> Households { get; private set; } = [];

    /// <summary>People in ID order.</summary>
    public ImmutableArray<Person> People { get; private set; } = [];

    public WorldEnvironment Environment { get; private set; }

    /// <summary>Today's trips and the wear of recent ones.</summary>
    public Transport Transport { get; private set; } = Transport.Empty;

    /// <summary>
    /// How people moved in the last step, in ID order, without those who did not. For views only. It is never saved,
    /// so a loaded world has none.
    /// </summary>
    internal ImmutableArray<WalkRow> Motion { get; private set; } = [];

    /// <summary>The records that food, fuel and work decisions read, as they stand now.</summary>
    public WorldRecords Records => new(
        Seed, Definitions.Catalogue, Terrain, Settlements, Households, People, Environment, Transport);

    /// <summary>The founding attempt with the current records, or null if this world never had one.</summary>
    public FoundingView? Founding => _events is [{ } first, ..] && FoundingEvents.IsReserved(first.Kind)
        ? new FoundingView(first, Settlements, Households, People)
        : null;

    /// <summary>Highest command sequence applied so far, or zero. New sequences must be higher.</summary>
    public ulong CommandCursor { get; private set; }

    /// <summary>
    /// Queues a command only between ticks. Rejects a boundary already committed and any sequence that is queued
    /// or not above <see cref="CommandCursor"/>, so a resubmitted command cannot apply twice.
    /// </summary>
    public bool TryEnqueue(PendingCommand command)
    {
        CanonicalWriter.ValidateIdentifier(command.Kind);
        if (_tickOpen
            || command.DueTick <= Tick
            || command.Sequence <= CommandCursor
            || _commands.Values.Any(c => c.Sequence == command.Sequence))
        {
            return false;
        }

        _commands.Add((command.DueTick, command.Sequence), command);
        return true;
    }

    internal bool WasIssued(EntityRef reference) =>
        _nextIds.TryGetValue(reference.Type!, out ulong next) && reference.Id < next;

    internal EntityRef IssueId(string type)
    {
        ulong id = _nextIds.GetValueOrDefault(type, 1UL);
        var reference = new EntityRef(type, id);
        _nextIds[type] = checked(id + 1);
        return reference;
    }

    internal void Schedule(ulong dueTick, string kind, EntityRef subject)
    {
        CanonicalWriter.ValidateIdentifier(kind);
        ulong sequence = IssueId("work").Id;
        _work.Add((dueTick, sequence), new ScheduledWork(dueTick, sequence, kind, subject));
    }

    internal void Record(ulong tick, string kind, EntityRef subject)
    {
        if (SubsistenceEvents.IsReserved(kind))
        {
            throw new ArgumentException($"'{kind}' needs its facts.", nameof(kind));
        }

        Record(new HistoryEvent(0, tick, kind, subject));
    }

    /// <summary>Commits an event under the next ID, which replaces the one given.</summary>
    internal ulong Record(HistoryEvent entry)
    {
        CanonicalWriter.ValidateIdentifier(entry.Kind);
        if (FoundingEvents.IsReserved(entry.Kind))
        {
            throw new ArgumentException($"'{entry.Kind}' is reserved for the start of a world.", nameof(entry));
        }

        ulong id = IssueId(EntityTypes.Event).Id;
        _events.Add(entry with { Id = id });
        return id;
    }

    internal List<PendingCommand> TakeDueCommands(ulong tick)
    {
        List<PendingCommand> due = TakeDue(_commands, tick);
        if (due.Count > 0)
        {
            CommandCursor = Math.Max(CommandCursor, due[^1].Sequence);
        }

        return due;
    }

    internal List<ScheduledWork> TakeDueWork(ulong tick) => TakeDue(_work, tick);

    internal void ReplaceTerrain(TerrainMap terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        if (terrain.WidthCells != Terrain.WidthCells || terrain.HeightCells != Terrain.HeightCells)
        {
            throw new ArgumentException("A world cannot change its dimensions.", nameof(terrain));
        }

        if (!ReferenceEquals(terrain, Terrain))
        {
            Terrain = terrain.AtRevision(checked(Terrain.Revision + 1));
        }
    }

    internal void Move(Transport transport, ImmutableArray<Person> people, ImmutableArray<WalkRow> motion)
    {
        if (!people.Select(p => p.Id).SequenceEqual(People.Select(p => p.Id)))
        {
            throw new ArgumentException("Moving people cannot add, remove or reorder them.", nameof(people));
        }

        (Transport, People, Motion) = (transport, people, motion);
    }

    internal void ReplaceHouseholds(ImmutableArray<Household> households)
    {
        if (!households.Select(h => h.Id).SequenceEqual(Households.Select(h => h.Id)))
        {
            throw new ArgumentException("Accounting cannot add, remove or reorder households.", nameof(households));
        }

        Households = households;
    }

    internal void ReplaceEnvironment(WorldEnvironment environment) => Environment = environment;

    /// <summary>Marks the state as incomplete until <see cref="CommitTick"/>.</summary>
    internal void BeginTick()
    {
        ThrowIfFaulted();
        _tickOpen = true;
        Motion = [];
    }

    internal void CommitTick(ulong tick)
    {
        Tick = tick;
        _tickOpen = false;
    }

    /// <summary>Refuses a world whose last step did not finish.</summary>
    internal void ThrowIfFaulted()
    {
        if (_tickOpen)
        {
            throw new InvalidOperationException($"The step after tick {Tick} did not complete. Discard this world.");
        }
    }

    private static List<T> TakeDue<T>(
        SortedDictionary<(ulong DueTick, ulong Sequence), T> queue, ulong tick)
    {
        var due = new List<T>();
        while (queue.Count > 0)
        {
            var first = queue.First();
            if (first.Key.DueTick > tick)
            {
                break;
            }

            due.Add(first.Value);
            queue.Remove(first.Key);
        }

        return due;
    }
}
