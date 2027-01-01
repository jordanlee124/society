using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>Reads settlements, households, people and founding evidence, and checks them against each other.</summary>
internal static class SettlementReader
{
    public static (ImmutableArray<Settlement> Settlements, ImmutableArray<Household> Households, ImmutableArray<Person> People)
        ReadRecords(ref CanonicalReader reader, int width, int height)
    {
        var households = ImmutableArray.CreateBuilder<Household>();
        var people = ImmutableArray.CreateBuilder<Person>();
        var settlements = ImmutableArray.CreateBuilder<Settlement>();
        reader.Section("settlements");
        reader.Key("settlements");
        reader.BeginObject();
        reader.Key("households");
        reader.Section("settlements.households");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("id");
            ulong id = reader.Unsigned();
            reader.Key("settlementId");
            ulong settlementId = reader.Unsigned();
            reader.Key("stock");
            households.Add(new Household(id, settlementId, ReadStock(ref reader)));
            reader.EndObject();
        }

        reader.Section("settlements");
        reader.Key("people");
        reader.Section("settlements.people");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            people.Add(ReadPerson(ref reader, width, height));
            reader.EndObject();
        }

        reader.Section("settlements");
        reader.Key("settlements");
        reader.Section("settlements.settlements");
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("column");
            int column = reader.Int32();
            reader.Key("foundedTick");
            ulong founded = reader.Unsigned();
            reader.Key("id");
            ulong id = reader.Unsigned();
            reader.Key("row");
            settlements.Add(new Settlement(id, column, reader.Int32(), founded));
            reader.EndObject();
        }

        reader.Section("settlements");
        reader.EndObject();
        return (settlements.ToImmutable(), households.ToImmutable(), people.ToImmutable());
    }

    /// <summary>The evidence of a founding event, or null for the empty object of any other.</summary>
    public static FoundingFacts? ReadFacts(ref CanonicalReader reader)
    {
        reader.BeginObject();
        if (!reader.NextKey(out string first))
        {
            return null;
        }

        Require(first == "eligibleCount", "expected eligibleCount");
        int eligible = reader.Int32();
        reader.Key("openingStock");
        ImmutableSortedDictionary<string, long> opening = ReadStock(ref reader);
        reader.Key("rejected");
        reader.BeginObject();
        var rejected = ImmutableSortedDictionary.CreateBuilder<string, int>(StringComparer.Ordinal);
        foreach (string reason in SiteRejections.InOrder.Order(StringComparer.Ordinal))
        {
            reader.Key(reason);
            int count = reader.Int32();
            Require(count >= 0, "a count cannot be negative");
            rejected.Add(reason, count);
        }

        reader.EndObject();
        reader.Key("runnerUp");
        FoundingCandidate? runnerUp = ReadCandidate(ref reader);
        reader.Key("winner");
        FoundingCandidate? winner = ReadCandidate(ref reader);
        reader.EndObject();
        return new FoundingFacts(eligible, opening, rejected.ToImmutable(), runnerUp, winner);
    }

    /// <summary>
    /// Requires the records to be those that the founding event explains. Rebuilding them from its evidence checks
    /// every ID and family link at once. Only founding adds or relinks people so far, so this holds at any tick, while
    /// stock, health and positions are free to change after tick 0. A task that lets other fields change must relax
    /// this and check those links itself.
    /// </summary>
    public static void CheckFounding(
        HistoryEvent? founding, ImmutableArray<Settlement> settlements, ImmutableArray<Household> households,
        ImmutableArray<Person> people, IReadOnlyDictionary<string, ulong> nextIds, ulong seed, int width, int height, ulong clock)
    {
        if (founding is null)
        {
            Require(settlements.IsEmpty && households.IsEmpty && people.IsEmpty, "no founding event explains these records");
            return;
        }

        FoundingFacts facts = founding.Facts ?? throw new JsonException("the founding event has no evidence");
        Catalogue catalogue = Catalogue.Current;
        CheckSurvey(facts, catalogue.Site, seed, width, height);

        var issued = new Dictionary<string, ulong>();
        FoundingStart expected = FoundingStart.From(
            new FoundingSurvey(facts.EligibleCount, facts.Rejected, facts.Winner, facts.RunnerUp), catalogue,
            type => issued[type] = issued.GetValueOrDefault(type) + 1);
        HistoryEvent start = expected.Event;
        Require((start.Id, start.Tick, start.Kind, start.Subject, start.Cell, start.Reason)
            == (founding.Id, founding.Tick, founding.Kind, founding.Subject, founding.Cell, founding.Reason),
            "the founding event does not match its evidence");
        Require(founding.Causes.IsEmpty, "a founding has no earlier cause");
        Require(founding.Actors.SequenceEqual(start.Actors), "the founding event must name every founder");
        Require(facts.OpeningStock.SequenceEqual(start.Facts!.OpeningStock), "the opening stock does not match the catalogue");
        Require(settlements.SequenceEqual(expected.Settlements), "the settlement does not match the founding event");

        // Nothing else has run at tick 0, so an attempt alone explains every ID.
        Require(clock > 0 || new[] { EntityTypes.Settlement, EntityTypes.Household, EntityTypes.Person, EntityTypes.Event }
            .All(type => nextIds.GetValueOrDefault(type, 1UL) == issued.GetValueOrDefault(type) + 1),
            "the next IDs at tick 0 do not match the founding");

        Require(households.Length == expected.Households.Length, $"expected {expected.Households.Length} households");
        for (int i = 0; i < households.Length; i++)
        {
            Household household = households[i];
            Household founded = expected.Households[i];
            Require((household.Id, household.SettlementId) == (founded.Id, founded.SettlementId)
                && (clock > 0 || household.Stock.SequenceEqual(founded.Stock)),
                $"household {household.Id} does not match the founding roster");
        }

        Require(people.Length == expected.People.Length, $"expected {expected.People.Length} people");
        for (int i = 0; i < people.Length; i++)
        {
            Person person = people[i];
            Person founder = expected.People[i];
            Require(person == (clock == 0 ? founder : founder with
            {
                HealthPpm = person.HealthPpm, XCm = person.XCm, YCm = person.YCm,
            }), $"person {person.Id} does not match the founding roster");
        }

        // Both throw on overflow, so that no reader of a loaded world has to.
        WorldState.TotalStock(households);
        foreach (Person person in people)
        {
            person.AgeHoursAt(clock);
        }
    }

    /// <summary>
    /// Requires a founding just made to agree with the land it was made on, by surveying the saved terrain again. Only
    /// for tick 0: land can change later, and then the evidence stands as history.
    /// </summary>
    public static void CheckEvidence(FoundingFacts facts, TerrainMap terrain, ulong seed)
    {
        FoundingSurvey survey = FoundingSurvey.Of(seed, terrain, Catalogue.Current.Site);
        Require(facts.Winner == survey.Winner && facts.RunnerUp == survey.RunnerUp
            && facts.EligibleCount == survey.EligibleCount && facts.Rejected.SequenceEqual(survey.Rejected),
            "the founding evidence does not match the saved terrain");
    }

    private static void CheckSurvey(FoundingFacts facts, SiteRules rules, ulong seed, int width, int height)
    {
        Require(facts.EligibleCount >= 0
            && facts.EligibleCount + facts.Rejected.Values.Sum(count => (long)count) == (long)width * height,
            "eligible and rejected cells must cover the map");
        Require(facts.Rejected[SiteRejections.Occupied] == 0, "no camp can exist before the first");
        Require(facts.Winner is not null == facts.EligibleCount > 0, "a winner needs an eligible cell");
        Require(facts.RunnerUp is not null == facts.EligibleCount > 1, "a runner-up needs a second eligible cell");
        foreach (FoundingCandidate? candidate in new[] { facts.Winner, facts.RunnerUp })
        {
            if (candidate is not { } site)
            {
                continue;
            }

            string name = $"candidate {site.Column},{site.Row}";
            Require(site.Column >= 0 && site.Row >= 0 && site.Column < width && site.Row < height, $"{name} is outside the map");
            Require(new[] { site.WaterPpm, site.FoodPpm, site.GroundPpm, site.TradePpm, site.FloodRiskPpm }
                .All(ppm => ppm is >= 0 and <= (int)PpmAccrual.Scale), $"{name} has a score out of range");
            var score = new SiteScore(site.WaterPpm, site.FoodPpm, site.GroundPpm, site.TradePpm, site.FloodRiskPpm);
            Require(score.IsSuitable && site.WoodDistanceCm >= 0 && site.WoodDistanceCm < rules.WoodReachCm
                && site.WoodDistanceCm % WorldScale.CmPerCell == 0, $"{name} was not eligible");
            Require(site.GeographyPpm == score.TotalPpm && site.WoodPpm == FoundingSurvey.WoodPpm(site.WoodDistanceCm, rules)
                && site.FoundingPpm == FoundingSurvey.FoundingPpm(site.GeographyPpm, site.WoodPpm, rules),
                $"{name} has a total that does not follow from its parts");
        }

        Require(facts.RunnerUp is null || (facts.RunnerUp.Column, facts.RunnerUp.Row) != (facts.Winner!.Column, facts.Winner.Row),
            "the winner and runner-up must be different cells");
        Require(facts.RunnerUp is null || FoundingSurvey.CompareRank(seed, width, facts.Winner!, facts.RunnerUp) < 0,
            "the winner must rank above the runner-up");
    }

    private static Person ReadPerson(ref CanonicalReader reader, int width, int height)
    {
        reader.Key("ageAtEntryHours");
        long age = reader.Signed();
        reader.Key("birthplaceId");
        ulong? birthplace = reader.OptionalUnsigned();
        reader.Key("enteredTick");
        ulong entered = reader.Unsigned();
        reader.Key("fatherId");
        ulong? father = reader.OptionalUnsigned();
        reader.Key("healthPpm");
        int health = reader.Int32();
        Require(health is >= 0 and <= Person.FullHealthPpm, $"{health} must be from 0 to {Person.FullHealthPpm}");
        reader.Key("householdId");
        ulong household = reader.Unsigned();
        reader.Key("id");
        ulong id = reader.Unsigned();
        reader.Key("life");
        string life = reader.Text();
        reader.Key("motherId");
        ulong? mother = reader.OptionalUnsigned();
        reader.Key("partnerId");
        ulong? partner = reader.OptionalUnsigned();
        reader.Key("sex");
        string sex = reader.Text();
        reader.Key("xCm");
        long x = reader.Signed();
        reader.Key("yCm");
        long y = reader.Signed();
        Require(WorldScale.TryCellAtCm(width, height, x, y, out _, out _), $"position {x},{y} is outside the map");
        return new Person(id, household, sex, life, age, entered, birthplace, mother, father, partner, health, x, y);
    }

    private static ImmutableSortedDictionary<string, long> ReadStock(ref CanonicalReader reader)
    {
        var stock = ImmutableSortedDictionary.CreateBuilder<string, long>(StringComparer.Ordinal);
        reader.BeginObject();
        foreach (string good in Goods.All)
        {
            reader.Key(good);
            long quantity = reader.Signed();
            Require(quantity >= 0, "a stock cannot be negative");
            stock.Add(good, quantity);
        }

        reader.EndObject();
        return stock.ToImmutable();
    }

    private static FoundingCandidate? ReadCandidate(ref CanonicalReader reader)
    {
        if (!reader.BeginOptional(JsonTokenType.StartObject))
        {
            return null;
        }

        reader.Key("column");
        int column = reader.Int32();
        reader.Key("floodRiskPpm");
        int flood = reader.Int32();
        reader.Key("foodPpm");
        int food = reader.Int32();
        reader.Key("foundingPpm");
        int founding = reader.Int32();
        reader.Key("geographyPpm");
        int geography = reader.Int32();
        reader.Key("groundPpm");
        int ground = reader.Int32();
        reader.Key("row");
        int row = reader.Int32();
        reader.Key("tradePpm");
        int trade = reader.Int32();
        reader.Key("waterPpm");
        int water = reader.Int32();
        reader.Key("woodDistanceCm");
        long distance = reader.Signed();
        reader.Key("woodPpm");
        int wood = reader.Int32();
        reader.EndObject();
        return new FoundingCandidate(column, row, founding, geography, water, food, ground, trade, flood, wood, distance);
    }

    private static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }
}
