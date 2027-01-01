using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>The households and people who found a camp, in ID order.</summary>
public sealed record FounderGroup(ImmutableArray<Household> Households, ImmutableArray<Person> People);

/// <summary>Turns the catalogue's fixed roster into households and people with resolved family links.</summary>
public static class FounderRoster
{
    private const int DaysPerYear = 365;
    private const int HoursPerDay = Person.HoursPerYear / DaysPerYear;
    private const int BirthdayStepDays = 37;

    /// <param name="issueId">
    /// Issues the next ID of an entity type. Called for every household in roster order, then for every person in row
    /// and column order.
    /// </param>
    public static FounderGroup Create(Catalogue catalogue, Settlement camp, Func<string, ulong> issueId)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(camp);
        ArgumentNullException.ThrowIfNull(issueId);
        ImmutableArray<Household> households =
        [
            .. catalogue.Founders.Select(_ =>
                new Household(issueId(EntityTypes.Household), camp.Id, catalogue.StockPerHousehold)),
        ];

        long xCm = camp.Column * WorldScale.CmPerCell + WorldScale.CmPerCell / 2;
        long yCm = camp.Row * WorldScale.CmPerCell + WorldScale.CmPerCell / 2;
        var people = ImmutableArray.CreateBuilder<Person>(households.Length * 4);
        for (int row = 0; row < households.Length; row++)
        {
            FounderAges ages = catalogue.Founders[row];
            ulong household = households[row].Id;
            ulong mother = issueId(EntityTypes.Person);
            ulong father = issueId(EntityTypes.Person);
            ulong older = issueId(EntityTypes.Person);
            ulong younger = issueId(EntityTypes.Person);

            // Alternating the order of daughter and son spreads both sexes over the children's ages.
            var (olderSex, youngerSex) = household % 2 == 1 ? (Sexes.Female, Sexes.Male) : (Sexes.Male, Sexes.Female);
            Add(mother, Sexes.Female, ages.Mother, null, null, father);
            Add(father, Sexes.Male, ages.Father, null, null, mother);
            Add(older, olderSex, ages.OlderChild, mother, father, null);
            Add(younger, youngerSex, ages.YoungerChild, mother, father, null);

            void Add(ulong id, string sex, int years, ulong? motherId, ulong? fatherId, ulong? partnerId) =>
                people.Add(new Person(
                    id, household, sex, LifeStatus.Alive, AgeAtEntryHours(years, id), camp.FoundedTick,
                    BirthplaceId: null, motherId, fatherId, partnerId, Person.FullHealthPpm, xCm, yCm));
        }

        return new FounderGroup(households, people.MoveToImmutable());
    }

    /// <summary>Adds (37 × ID) mod 365 days to the completed years, so that birthdays do not all fall on 1 January.</summary>
    internal static long AgeAtEntryHours(int completedYears, ulong personId)
    {
        // Reducing the ID first gives the same day without overflowing on a large one.
        long offsetDays = (long)(personId % DaysPerYear) * BirthdayStepDays % DaysPerYear;
        return (long)completedYears * Person.HoursPerYear + offsetDays * HoursPerDay;
    }
}
