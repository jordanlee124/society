namespace Society.Simulation;

/// <summary>An ordered instruction for one boundary, such as a recorded player or scenario input.</summary>
public readonly record struct PendingCommand(ulong DueTick, ulong Sequence, string Kind, EntityRef Target);

/// <summary>Work the simulation has committed to resolve at a later boundary.</summary>
public readonly record struct ScheduledWork(ulong DueTick, ulong Sequence, string Kind, EntityRef Subject);

/// <summary>A committed fact about the world.</summary>
public readonly record struct HistoryEvent(ulong Id, ulong Tick, string Kind, EntityRef Subject);

/// <summary>All authoritative state. Only the simulation advances it.</summary>
public sealed class WorldState
{
    public const int SchemaVersion = 1;

    private readonly SortedDictionary<string, ulong> _nextIds = new(StringComparer.Ordinal);
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), PendingCommand> _commands = [];
    private readonly SortedDictionary<(ulong DueTick, ulong Sequence), ScheduledWork> _work = [];
    private readonly List<HistoryEvent> _events = [];

    public WorldState(ulong seed, TerrainMap terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        Seed = seed;
        Terrain = terrain;
    }

    public ulong Seed { get; }

    public ulong Tick { get; private set; }

    public TerrainMap Terrain { get; private set; }

    /// <summary>Next ID per entity type. A type that never issued an ID is omitted and starts at 1.</summary>
    public IEnumerable<KeyValuePair<string, ulong>> NextIds => _nextIds;

    public IEnumerable<PendingCommand> PendingCommands => _commands.Values;

    public IEnumerable<ScheduledWork> ScheduledWork => _work.Values;

    public IReadOnlyList<HistoryEvent> Events => _events.AsReadOnly();

    /// <summary>Queues a command. Rejects a boundary already committed or a sequence already queued.</summary>
    public bool TryEnqueue(PendingCommand command)
    {
        CanonicalWriter.ValidateIdentifier(command.Kind);
        if (command.DueTick <= Tick || _commands.Values.Any(c => c.Sequence == command.Sequence))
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
        _events.Add(new HistoryEvent(IssueId("event").Id, tick, kind, subject));
    }

    internal List<PendingCommand> TakeDueCommands(ulong tick) => TakeDue(_commands, tick);

    internal List<ScheduledWork> TakeDueWork(ulong tick) => TakeDue(_work, tick);

    internal void ReplaceTerrain(TerrainMap terrain) => Terrain = terrain;

    internal void CommitTick(ulong tick) => Tick = tick;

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
