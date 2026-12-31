namespace Society.Simulation;

/// <summary>A finite mineral reserve reachable from the surface of one cell. A cell holds at most one.</summary>
/// <param name="RemainingGrams">Zero once exhausted.</param>
public readonly record struct Deposit(int Column, int Row, string ResourceKey, long RemainingGrams);

/// <summary>The case-sensitive resource keys a deposit can hold.</summary>
public static class DepositResources
{
    public const string IronOre = "iron-ore";
    public const string Stone = "stone";

    public static IReadOnlyList<string> All { get; } = [IronOre, Stone];

    public static bool IsKnown(string? key) => key is not null && All.Contains(key);
}
