using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Everything a founding attempt adds to a world at tick 0, which is only the event if it failed.</summary>
internal sealed record FoundingStart(
    HistoryEvent Event, ImmutableArray<Settlement> Settlements,
    ImmutableArray<Household> Households, ImmutableArray<Person> People)
{
    /// <summary>
    /// Follows from the survey and the catalogue alone. A new world commits the result. A loaded one is compared with
    /// it, using the survey in its own history, so that land which changed since cannot alter the outcome.
    /// </summary>
    public static FoundingStart From(FoundingSurvey survey, Catalogue catalogue, Func<string, ulong> issueId)
    {
        ImmutableArray<Settlement> settlements = [];
        var group = new FounderGroup([], []);
        EntityRef subject = default;
        if (survey.Winner is { } site)
        {
            var camp = new Settlement(issueId(EntityTypes.Settlement), site.Column, site.Row, 0);
            settlements = [camp];
            group = FounderRoster.Create(catalogue, camp, issueId);
            subject = new EntityRef(EntityTypes.Settlement, camp.Id);
        }

        bool founded = survey.Winner is not null;
        var start = new HistoryEvent(
            issueId(EntityTypes.Event), 0, founded ? FoundingEvents.Founded : FoundingEvents.Failed, subject)
        {
            Actors = [.. group.People.Select(p => new EntityRef(EntityTypes.Person, p.Id))],
            Cell = survey.Winner is { } cell ? (cell.Column, cell.Row) : null,
            Facts = new FoundingFacts(
                survey.EligibleCount, WorldState.TotalStock(group.Households), survey.Rejected, survey.RunnerUp, survey.Winner),
            Reason = founded ? FoundingEvents.BestViableSite : FoundingEvents.NoViableSite,
        };
        return new FoundingStart(start, settlements, group.Households, group.People);
    }
}
