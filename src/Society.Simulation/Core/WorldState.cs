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

    /// <summary>Evidence for a founding attempt, or null for every other kind.</summary>
    public FoundingFacts? Facts { get; init; }

    /// <summary>A stable identifier, or null.</summary>
    public string? Reason { get; init; }
}

/// <summary>All authoritative state. Only the simulation advances it.</summary>
public sealed class WorldState
{
    /// <summary>
    /// Version 2 added terrain deposits in P1.4. Version 3 added flow to river segments. Version 4 added settlements,
    /// households, people and the longer history record in P2.1.
    /// </summary>
    public const int SchemaVersion = 4;

    private readonly SortedDictionary<string, ulong> _nextIds = new(StringComparer.Ordinal);
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), PendingCommand> _commands = [];
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), ScheduledWork> _work = [];
    private readonly List<HistoryEvent> _events = [];
    private bool _tickOpen;

    /// <param name="settings">How the terrain was generated, or null for a hand-built map.</param>
    public WorldState(ulong seed, TerrainMap terrain, TerrainSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        Seed = seed;
        Terrain = terrain;
        Settings = settings;
    }

    /// <summary>A new world at tick 0 with generated terrain.</summary>
    public static WorldState Generate(ulong seed, int widthCells, int heightCells, TerrainSettings settings) =>
        new(seed, TerrainGenerator.Generate(seed, widthCells, heightCells, settings), settings);

    /// <summary>
    /// A new world at tick 0 in which one arriving group has surveyed the whole map and either made camp at the best
    /// viable site or found none. Both outcomes are valid and record one event.
    /// </summary>
    public static WorldState CreateFounders(ulong seed, TerrainMap terrain, TerrainSettings? settings)
    {
        var world = new WorldState(seed, terrain, settings);
        Catalogue catalogue = Catalogue.Current;
        FoundingSurvey survey = FoundingSurvey.Of(seed, terrain, catalogue.Site);
        if (survey.Winner is { } site)
        {
            EntityRef camp = world.IssueId(EntityTypes.Settlement);
            var settlement = new Settlement(camp.Id, site.Column, site.Row, world.Tick);
            FounderGroup group = FounderRoster.Create(catalogue, settlement, type => world.IssueId(type).Id);
            world.Settlements = [settlement];
            world.Households = group.Households;
            world.People = group.People;
            world._events.Add(new HistoryEvent(
                world.IssueId(EntityTypes.Event).Id, world.Tick, FoundingEvents.Founded, camp)
            {
                Actors = [.. group.People.Select(p => new EntityRef(EntityTypes.Person, p.Id))],
                Cell = (site.Column, site.Row),
                Facts = Facts(survey, group.Households),
                Reason = FoundingEvents.BestViableSite,
            });
        }
        else
        {
            world._events.Add(new HistoryEvent(
                world.IssueId(EntityTypes.Event).Id, world.Tick, FoundingEvents.Failed, default)
            {
                Facts = Facts(survey, []),
                Reason = FoundingEvents.NoViableSite,
            });
        }

        return world;

        static FoundingFacts Facts(FoundingSurvey survey, ImmutableArray<Household> households) => new(
            survey.EligibleCount, TotalStock(households), survey.Rejected, survey.RunnerUp, survey.Winner);
    }

    /// <summary>Quantity of every good over some households, including zero.</summary>
    public static ImmutableSortedDictionary<string, long> TotalStock(IReadOnlyCollection<Household> households) =>
        Goods.All.ToImmutableSortedDictionary(
            good => good, good => households.Sum(h => h.Stock[good]), StringComparer.Ordinal);

    /// <summary>
    /// A world exactly as saved. The caller has checked queue order, sequences, counters and event order.
    /// Going through <see cref="TryEnqueue"/> instead would refuse a waiting command below the cursor.
    /// </summary>
    internal static WorldState Restore(
        ulong seed, TerrainSettings? settings, TerrainMap terrain, ulong tick, ulong commandCursor,
        IEnumerable<KeyValuePair<string, ulong>> nextIds, IEnumerable<PendingCommand> commands,
        IEnumerable<ScheduledWork> work, IEnumerable<HistoryEvent> events, ImmutableArray<Settlement> settlements,
        ImmutableArray<Household> households, ImmutableArray<Person> people)
    {
        var world = new WorldState(seed, terrain, settings)
        {
            Tick = tick,
            CommandCursor = commandCursor,
            Settlements = settlements,
            Households = households,
            People = people,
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
        CanonicalWriter.ValidateIdentifier(kind);
        if (FoundingEvents.IsReserved(kind))
        {
            throw new ArgumentException($"'{kind}' is reserved for the start of a world.", nameof(kind));
        }

        _events.Add(new HistoryEvent(IssueId(EntityTypes.Event).Id, tick, kind, subject));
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

    /// <summary>Marks the state as incomplete until <see cref="CommitTick"/>.</summary>
    internal void BeginTick()
    {
        ThrowIfFaulted();
        _tickOpen = true;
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
