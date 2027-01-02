using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>
/// Settles the day that ends at midnight: meals, fuel, spoilage and shortages, then the night's changes to paths and
/// land. All of it belongs to the day just finished, which closes last.
/// </summary>
internal sealed class NeedsSystem(SubsistenceOptions options, WorkSystem work) : ISimulationSystem
{
    public StepPhase Phase => StepPhase.MarketsAndPopulation;

    public int Order => 0;

    public string Key => "needs";

    public void Run(StepContext context)
    {
        ulong day = SimulationCalendar.DayAt(context.Boundary.Tick - 1);
        if (!context.Households.IsEmpty)
        {
            Provide(context, day);
        }

        ClearTrips(context);
        if (context.Boundary.IsSeason)
        {
            Renew(context);
        }

        RecordRules records = context.Definitions.Catalogue.Records;
        WorldEnvironment environment = context.Environment;
        context.ReplaceEnvironment(environment with { Renewals = environment.Renewals.CloseDay(records) });
        if (!context.Households.IsEmpty)
        {
            context.ReplaceHouseholds([.. context.Households.Select(h => h with { Accounts = h.Accounts.CloseDay(records) })]);
        }
    }

    private void Provide(StepContext context, ulong day)
    {
        WorldRecords records = context.Records;
        Catalogue catalogue = records.Catalogue;
        NutritionRules rules = catalogue.Nutrition;
        ILookup<ulong, Person> living = records.People.Where(p => p.Life == LifeStatus.Alive).ToLookup(p => p.HouseholdId);
        Dictionary<ulong, Field> fields = records.Environment.Fields.ToDictionary(f => f.HouseholdId);
        var edit = new StepEdit(context);
        foreach (Household household in records.Households)
        {
            DailyNeed need = HouseholdNeeds.Of(day, living[household.Id], catalogue);
            long kept = options.Sowing && !MayEatSeed(household, rules)
                ? HouseholdNeeds.ProtectedSeedGrams(day, household, records) : 0;
            Stock stock = household.Stock;
            long available = HouseholdNeeds.PartsIn(stock with { Grain = stock.Grain - kept }, rules) / (Catalogue.PartsPerRation / 1_000);
            var (fed, eaten, missingMilli) = Eat(household, need.FoodMilli, kept, rules);

            long burned = Math.Min(stock.Firewood, need.FuelGrams);
            fed = fed with { Stock = fed.Stock with { Firewood = fed.Stock.Firewood - burned } };
            fed = Expire(fed, day, rules, out Stock spoiled);
            if (context.Boundary.IsMonth)
            {
                long remainder = fed.LossRemainder;
                long lost = PpmAccrual.Accrue(fed.Stock.Grain, rules.GrainLossPpmPerMonth, ref remainder);
                fed = fed with { Stock = fed.Stock with { Grain = fed.Stock.Grain - lost }, LossRemainder = remainder };
                spoiled += Stock.Of(Goods.Grain, lost);
                if (fields.TryGetValue(household.Id, out Field? field))
                {
                    remainder = field.LossRemainder;
                    lost = PpmAccrual.Accrue(field.StoredGrams, rules.GrainLossPpmPerMonth, ref remainder);
                    edit.Set(field with { StoredGrams = field.StoredGrams - lost, LossRemainder = remainder });
                    spoiled += Stock.Of(Goods.Grain, lost);
                }
            }

            fed = fed with
            {
                Accounts = fed.Accounts.Add(Totals.Zero with
                {
                    FoodDueMilli = need.FoodMilli, FoodMissingMilli = missingMilli,
                    FuelDueGrams = need.FuelGrams, FuelMissingGrams = need.FuelGrams - burned,
                    Eaten = eaten, Spoiled = spoiled,
                }),
            };
            edit.Set(Judge(context, fed, need, available, stock.Firewood));
        }

        edit.Commit();
    }

    /// <summary>Only a run of short meals right before this one releases seed. An open shortage does not.</summary>
    private static bool MayEatSeed(Household household, NutritionRules rules)
    {
        ReadOnlySpan<DayEntry<Totals>> closed = household.Accounts.Closed;
        if (closed.Length < rules.SeedReleaseAfterMisses)
        {
            return false;
        }

        foreach (DayEntry<Totals> day in closed[^rules.SeedReleaseAfterMisses..])
        {
            if (day.Totals.FoodMissingMilli == 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Takes the oldest fresh food first, then grain down to what is kept as seed.</summary>
    private static (Household Fed, Stock Eaten, long MissingMilli) Eat(Household household, long dueMilli, long keptGrain, NutritionRules rules)
    {
        const int PartsPerMilli = Catalogue.PartsPerRation / 1_000;
        long hungry = dueMilli * PartsPerMilli;
        Stock eaten = default;
        var lots = ImmutableArray.CreateBuilder<Lot>(household.Lots.Length);
        foreach (Lot lot in household.Lots)
        {
            long left = lot.Grams - Take(lot.Good, lot.Grams);
            if (left > 0)
            {
                lots.Add(lot with { Grams = left });
            }
        }

        Take(Goods.Grain, household.Stock.Grain - keptGrain);
        return (household with { Stock = household.Stock - eaten, Lots = lots.DrainToImmutable() }, eaten,
            (hungry + PartsPerMilli - 1) / PartsPerMilli);

        // The last bite can hold more than is needed. The rest of it is not carried into tomorrow.
        long Take(string good, long grams)
        {
            long parts = HouseholdNeeds.PartsPerGram(good, rules);
            long taken = Math.Min(grams, (hungry + parts - 1) / parts);
            hungry = Math.Max(0, hungry - taken * parts);
            eaten += Stock.Of(good, taken);
            return taken;
        }
    }

    private static Household Expire(Household household, ulong day, NutritionRules rules, out Stock spoiled)
    {
        ImmutableArray<Lot> keeps = household.Lots.RemoveAll(lot => day >= lot.Day + (ulong)rules.FreshMeals - 1);
        Stock lost = default;
        foreach (Lot lot in household.Lots[..(household.Lots.Length - keeps.Length)])
        {
            lost += Stock.Of(lot.Good, lot.Grams);
        }

        spoiled = lost;
        return household with { Stock = household.Stock - lost, Lots = keeps };
    }

    /// <summary>Opens, continues or ends the household's two kinds of shortage.</summary>
    private static Household Judge(StepContext context, Household household, DailyNeed need, long foodAvailable, long fuelAvailable)
    {
        // Ends come before starts, and food before fuel, which is the order of the event's kind and reason.
        var (foodEnd, foodStart) = Check(SubsistenceEvents.Food, household.FoodGap, t => t.FoodMissingMilli, need.FoodMilli, foodAvailable);
        var (fuelEnd, fuelStart) = Check(SubsistenceEvents.Fuel, household.FuelGap, t => t.FuelMissingGrams, need.FuelGrams, fuelAvailable);
        Gap? food = Grown(household.FoodGap, household.Accounts.Today.FoodMissingMilli);
        Gap? fuel = Grown(household.FuelGap, household.Accounts.Today.FuelMissingGrams);
        food = foodEnd is null ? food : Record(foodEnd, null);
        fuel = fuelEnd is null ? fuel : Record(fuelEnd, null);
        food = foodStart is null ? food : Record(foodStart, (ShortageFacts)foodStart.Facts!);
        fuel = fuelStart is null ? fuel : Record(fuelStart, (ShortageFacts)fuelStart.Facts!);
        return household with { FoodGap = food, FuelGap = fuel };

        static Gap? Grown(Gap? gap, long missing) =>
            gap is null || missing == 0 ? gap : gap with { ShortDays = gap.ShortDays + 1, Missing = gap.Missing + missing };

        Gap? Record(HistoryEvent entry, ShortageFacts? start)
        {
            ulong id = context.Record(entry);
            return start is null ? null : new Gap(start.FirstDay, id, start.ShortDays, start.Missing);
        }

        (HistoryEvent? End, HistoryEvent? Start) Check(string reason, Gap? gap, Func<Totals, long> missing, long due, long available)
        {
            RecordRules rules = context.Definitions.Catalogue.Records;
            ImmutableArray<DayEntry<Totals>> days = household.Accounts.Days;
            int span = gap is null ? rules.ShortageWindowDays : rules.ShortageRecoveryDays;
            DayEntry<Totals>[] shorts = [.. days.Skip(days.Length - span).Where(d => missing(d.Totals) > 0)];
            if (gap is null)
            {
                return shorts.Length < rules.ShortageStartDays ? default : (null, Entry(
                    SubsistenceEvents.ShortageStarted, [],
                    new ShortageFacts(shorts[0].Day, shorts.Length, due, available, shorts.Sum(d => missing(d.Totals)))));
            }

            return shorts.Length > 0 || days.Length < span ? default : (Entry(
                SubsistenceEvents.ShortageEnded, [gap.StartEventId],
                new ShortageFacts(gap.FirstDay, gap.ShortDays, due, available, gap.Missing)), null);

            HistoryEvent Entry(string kind, ImmutableArray<ulong> causes, ShortageFacts facts)
            {
                Settlement camp = context.Settlements.First(s => s.Id == household.SettlementId);
                return new HistoryEvent(0, context.Boundary.Tick, kind, new EntityRef(EntityTypes.Household, household.Id))
                {
                    Causes = causes, Cell = (camp.Column, camp.Row), Facts = facts, Reason = reason,
                };
            }
        }
    }

    private void ClearTrips(StepContext context)
    {
        Transport before = context.Transport;
        if (before.DispatchTick is null && before.Wear.IsEmpty)
        {
            return;
        }

        WalkingRules rules = context.Definitions.Catalogue.Walking;
        ImmutableArray<Wear> wear = [.. before.Wear.Where(w => w.Passes > rules.NightlyDecay).Select(w =>
        {
            int passes = w.Passes - rules.NightlyDecay;
            bool active = w.Active && passes >= rules.PathEndsBelow;
            return w with { Passes = passes, Active = active, DawnPasses = passes, DawnActive = active };
        })];
        context.Move(Transport.Empty with { Wear = wear }, context.People, work.Motion);
    }

    /// <summary>Fills up the wild food, turns woods without a tree into grass, then lets the others grow.</summary>
    private static void Renew(StepContext context)
    {
        ImmutableArray<Site> sites = context.Environment.Sites;
        int[] bare = [.. sites.Where(s => s.TimberGrams == 0 && context.Terrain.Cells[s.Cell].BiomeKey == Biomes.Forest).Select(s => s.Cell)];
        if (bare.Length > 0)
        {
            // Grass holds as much wild food as forest, so changing the land first does not alter what grows back.
            context.ReplaceTerrain(context.Terrain.WithLand(bare, Biomes.Grass));
        }

        WildRules rules = context.Definitions.Catalogue.Wild;
        var edit = new StepEdit(context);
        foreach (Site site in sites)
        {
            Site full = WildStocks.Full(context.Terrain, site.Cell, context.Environment.FieldAt(site.Cell) is not null, rules);
            long grown = Math.Min(rules.WoodRegrowthGramsPerSeason, full.TimberGrams - site.TimberGrams);
            edit.Count(new Renewal(grown, full.FishGrams - site.FishGrams, full.ForageGrams - site.ForageGrams, 0));
            edit.Set(full with { TimberGrams = site.TimberGrams + grown });
        }

        edit.Commit();
    }
}
