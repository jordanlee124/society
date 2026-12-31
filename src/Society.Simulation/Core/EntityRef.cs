namespace Society.Simulation;

/// <summary>A typed reference to an entity. The default value means absent.</summary>
public readonly record struct EntityRef
{
    public EntityRef(string type, ulong id)
    {
        CanonicalWriter.ValidateIdentifier(type);
        ArgumentOutOfRangeException.ThrowIfZero(id);
        Type = type;
        Id = id;
    }

    public string? Type { get; }

    public ulong Id { get; }

    public bool IsAbsent => Id == 0;
}
