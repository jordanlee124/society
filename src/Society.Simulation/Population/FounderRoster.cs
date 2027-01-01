using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>The households and people who found a camp, in ID order.</summary>
public sealed record FounderGroup(ImmutableArray<Household> Households, ImmutableArray<Person> People);

/// <summary>Turns the catalogue's fixed roster into households and people with resolved family links.</summary>
public static class FounderRoster
{
    /// <param name="issueId">
    /// Issues the next ID of an entity type. Called for every household in roster order, then for every person in row
    /// and column order.
    /// </param>
    public static FounderGroup Create(Catalogue catalogue, Settlement camp, Func<string, ulong> issueId) =>
        throw new NotImplementedException();
}
