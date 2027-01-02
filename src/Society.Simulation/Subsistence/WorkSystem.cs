using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>
/// Moves people through each elapsed hour, hands over goods as they work, wears in paths, and gives the day's orders at
/// 07:00. Everything a trip has done follows from the seconds spent on it, so hours are never rounded one by one.
/// </summary>
internal sealed class WorkSystem(SubsistenceOptions options) : ISimulationSystem
{
    private const int SecondsPerHour = 3_600;

    public StepPhase Phase => StepPhase.MovementAndWork;

    public int Order => 0;

    public string Key => "work";

    /// <summary>How people moved in the hour being resolved. Clearing the trips at midnight must not take it off the view.</summary>
    public ImmutableArray<WalkRow> Motion { get; private set; } = [];

    public void Run(StepContext context)
    {
        Motion = [];
        if (context.Settlements.IsEmpty)
        {
            return;
        }

        Settle(context);
        WalkingRules rules = context.Definitions.Catalogue.Walking;
        if (context.Boundary.Tick % SimulationCalendar.HoursPerDay == (ulong)rules.StartHour)
        {
            Dispatch(context);
        }
    }

    /// <summary>Spends the elapsed hour of every walker, in ID order.</summary>
    private void Settle(StepContext context)
    {
        WalkingRules rules = context.Definitions.Catalogue.Walking;
        ulong start = context.Boundary.Tick - 1;
        ulong hour = start % SimulationCalendar.HoursPerDay;
        ImmutableArray<Walker> before = context.Transport.Walkers;
        if (hour < (ulong)rules.StartHour || hour >= (ulong)rules.EndHour || before.All(w => w.Stage == WalkStages.Done))
        {
            return;
        }

        int width = context.Terrain.WidthCells;
        var edit = new StepEdit(context);
        var harvests = new List<(ulong HouseholdId, HistoryEvent Entry)>();
        var motion = ImmutableArray.CreateBuilder<WalkRow>();
        var passes = new SortedDictionary<(int Low, int High), int>();
        ImmutableArray<Walker>.Builder walkers = before.ToBuilder();
        ImmutableArray<Person>.Builder people = context.People.ToBuilder();
        int at = 0;
        for (int i = 0; i < walkers.Count; i++)
        {
            Walker walker = walkers[i];
            if (walker.Stage == WalkStages.Done)
            {
                continue;
            }

            while (people[at].Id != walker.PersonId)
            {
                at++;
            }

            var waypoints = new List<TimedWaypoint>();
            Walker moved = Spend(walker, Math.Min(SecondsPerHour, rules.DailySeconds - walker.UsedSeconds), width, waypoints, passes);
            if (waypoints.Exists(w => (w.XCm, w.YCm) != (waypoints[0].XCm, waypoints[0].YCm)))
            {
                motion.Add(new WalkRow(walker.PersonId, [.. waypoints]));
            }

            walkers[i] = HandOver(context, edit, people[at].HouseholdId, walker, moved, harvests);
            PointCm position = WalkMotion.PositionOf(moved, width);
            if ((people[at].XCm, people[at].YCm) != (position.XCm, position.YCm))
            {
                people[at] = people[at] with { XCm = position.XCm, YCm = position.YCm };
            }
        }

        Motion = motion.ToImmutable();
        Transport after = context.Transport with { Walkers = walkers.MoveToImmutable() };
        context.Move(
            passes.Count > 0 ? after with { Wear = WearIn(after.Wear, passes, rules) } : after, people.MoveToImmutable(), Motion);
        edit.Commit();
        foreach (var (_, harvest) in harvests.OrderBy(h => h.HouseholdId))
        {
            context.Record(harvest);
        }
    }

    /// <summary>Continues a trip, passing straight from one stage to the next while time is left.</summary>
    private static Walker Spend(
        Walker walker, int seconds, int widthCells, List<TimedWaypoint> waypoints, SortedDictionary<(int Low, int High), int> passes)
    {
        int second = 0;
        Mark();
        while (second < seconds && walker.Stage != WalkStages.Done)
        {
            int length = walker.EdgeIndex is { } edge
                ? walker.EdgeSeconds[edge] - walker.EdgeElapsedSeconds : walker.WorkRemainingSeconds;
            int spent = Math.Min(length, seconds - second);
            second += spent;
            walker = walker with { UsedSeconds = walker.UsedSeconds + spent };
            if (walker.EdgeIndex is not { } walked)
            {
                walker = walker with { WorkRemainingSeconds = length - spent };
                if (spent == length)
                {
                    walker = walker with { Stage = WalkStages.Return, EdgeIndex = walker.EdgeSeconds.Length - 1 };
                }
            }
            else if (spent < length)
            {
                walker = walker with { EdgeElapsedSeconds = walker.EdgeElapsedSeconds + spent };
            }
            else
            {
                int a = walker.Cells[walked];
                int b = walker.Cells[walked + 1];
                (int, int) key = (Math.Min(a, b), Math.Max(a, b));
                passes[key] = passes.GetValueOrDefault(key) + 1;
                walker = AfterEdge(walker, walked);
            }

            Mark();
        }

        second = SecondsPerHour;
        if (waypoints[^1].Second < second)
        {
            Mark();
        }

        return walker;

        void Mark()
        {
            PointCm at = WalkMotion.PositionOf(walker, widthCells);
            waypoints.Add(new TimedWaypoint(second, at.XCm, at.YCm));
        }
    }

    private static Walker AfterEdge(Walker walker, int edge)
    {
        bool back = walker.Stage == WalkStages.Return;
        int next = back ? edge - 1 : edge + 1;
        return next >= 0 && next < walker.EdgeSeconds.Length
            ? walker with { EdgeIndex = next, EdgeElapsedSeconds = 0 }
            : walker with { Stage = back ? WalkStages.Done : WalkStages.Work, EdgeIndex = null, EdgeElapsedSeconds = 0 };
    }

    /// <summary>Moves what the hour's work produced or used, and unloads anyone who got home.</summary>
    private static Walker HandOver(
        StepContext context, StepEdit edit, ulong householdId, Walker before, Walker after,
        List<(ulong HouseholdId, HistoryEvent Entry)> harvests)
    {
        Catalogue catalogue = edit.Catalogue;
        Season season = SimulationCalendar.SeasonAt(before.DepartTick);
        long was = Math.Min(before.PlannedUnits, WorkRates.UnitsDone(before.Activity, before.WorkedSeconds, before.Tool, season, catalogue));
        long now = Math.Min(after.PlannedUnits, WorkRates.UnitsDone(after.Activity, after.WorkedSeconds, after.Tool, season, catalogue));
        long done = now - was;
        Stock cargo = before.Cargo;
        int used = after.UsedSeconds - before.UsedSeconds;
        Totals totals = Totals.Zero with { LabourSeconds = used, TravelSeconds = used - (after.WorkedSeconds - before.WorkedSeconds) };
        if (done > 0)
        {
            switch (after.Activity)
            {
                case Activities.Wood or Activities.Forage or Activities.Fish:
                    Site site = edit.SiteAt(after.Site);
                    (site, Stock taken) = after.Activity switch
                    {
                        Activities.Wood => (site with { TimberGrams = site.TimberGrams - done }, Stock.Of(Goods.Firewood, done)),
                        Activities.Forage => (site with { ForageGrams = site.ForageGrams - done }, Stock.Of(Goods.ForagedFood, done)),
                        _ => (site with { FishGrams = site.FishGrams - done }, Stock.Of(Goods.Fish, done)),
                    };
                    edit.Set(site);
                    cargo += taken;
                    totals = totals with { Extracted = taken };
                    break;

                case Activities.Haul:
                    Field store = edit.FieldAt(after.Site);
                    edit.Set(store with { StoredGrams = store.StoredGrams - done });
                    cargo += Stock.Of(Goods.Grain, done);
                    break;

                case Activities.Sow:
                    Field bare = edit.FieldAt(after.Site);
                    edit.Set(bare with { SownM2 = bare.SownM2 + (int)done });
                    long seed = done * catalogue.Crop.SeedGramsPerM2;
                    cargo -= Stock.Of(Goods.Grain, seed);
                    totals = totals with { SeedGrams = seed };
                    break;

                case Activities.Tend:
                    Field green = edit.FieldAt(after.Site);
                    edit.Set(green with { TendedM2 = green.TendedM2 + (int)done });
                    break;

                case Activities.Cut:
                    Field ripe = edit.FieldAt(after.Site);
                    long earlier = CropYield.Cut(ripe.RipeGrams, ripe.CutM2, ripe.SownM2);
                    ripe = ripe with { CutM2 = ripe.CutM2 + (int)done };
                    long grams = CropYield.Cut(ripe.RipeGrams, ripe.CutM2, ripe.SownM2) - earlier;
                    ripe = ripe with { StoredGrams = ripe.StoredGrams + grams };
                    totals = totals with { CutGrams = grams };
                    if (earlier == 0 && grams > 0 && !HasHarvested(context, householdId))
                    {
                        harvests.Add((householdId, FirstHarvest(context, householdId, after.PersonId, ripe, grams)));
                    }

                    if (now == after.PlannedUnits)
                    {
                        long load = Math.Min(catalogue.Work.LoadGrams, ripe.StoredGrams);
                        ripe = ripe with { StoredGrams = ripe.StoredGrams - load };
                        cargo += Stock.Of(Goods.Grain, load);
                    }

                    edit.Set(ripe);
                    break;
            }
        }

        if (after.Stage == WalkStages.Done && cargo != Stock.Empty)
        {
            edit.Set(Unload(edit.HouseholdOf(householdId), cargo, SimulationCalendar.DayAt(after.DepartTick)));
            cargo = Stock.Empty;
        }

        edit.Count(householdId, totals);
        return after with { Cargo = cargo };
    }

    /// <summary>Adds a load to the stock, and its fresh food to the lots of that day.</summary>
    private static Household Unload(Household household, Stock cargo, ulong day)
    {
        ImmutableArray<Lot> lots = household.Lots;
        foreach (string good in (string[])[Goods.Fish, Goods.ForagedFood])
        {
            if (cargo[good] == 0)
            {
                continue;
            }

            // Deliveries are never older than what is there, so only today's entries can come after this one.
            int at = lots.Length;
            while (at > 0 && lots[at - 1].Day == day && string.CompareOrdinal(lots[at - 1].Good, good) >= 0)
            {
                at--;
            }

            lots = at < lots.Length && (lots[at].Day, lots[at].Good) == (day, good)
                ? lots.SetItem(at, lots[at] with { Grams = lots[at].Grams + cargo[good] })
                : lots.Insert(at, new Lot(day, good, cargo[good]));
        }

        return household with { Stock = household.Stock + cargo, Lots = lots };
    }

    private static bool HasHarvested(StepContext context, ulong householdId) => context.Events.Any(e =>
        e.Kind == SubsistenceEvents.FirstHarvest && e.Subject == new EntityRef(EntityTypes.Household, householdId));

    private static HistoryEvent FirstHarvest(StepContext context, ulong householdId, ulong personId, Field field, long grams) =>
        new(0, context.Boundary.Tick, SubsistenceEvents.FirstHarvest, new EntityRef(EntityTypes.Household, householdId))
        {
            Actors = [new EntityRef(EntityTypes.Person, personId)],
            Cell = (field.Cell % context.Terrain.WidthCells, field.Cell / context.Terrain.WidthCells),
            Facts = new HarvestFacts(field.SownM2, field.CutM2, field.SpringRainPercent!.Value, grams),
            Reason = SubsistenceEvents.Cut,
        };

    /// <summary>Adds the hour's completed traversals, then opens any edge that is now worn enough as a path.</summary>
    private static ImmutableArray<Wear> WearIn(
        ImmutableArray<Wear> wear, SortedDictionary<(int Low, int High), int> passes, WalkingRules rules)
    {
        var edges = new SortedDictionary<(int Low, int High), Wear>(wear.ToDictionary(w => (w.LowCell, w.HighCell)));
        foreach (var (edge, count) in passes)
        {
            Wear old = edges.GetValueOrDefault(edge) ?? new Wear(edge.Low, edge.High, 0, false, 0, false);
            int total = (int)Math.Min((long)old.Passes + count, rules.WearCap);
            edges[edge] = old with { Passes = total, Active = old.Active || total >= rules.PathStartsAt };
        }

        return [.. edges.Values];
    }

    private void Dispatch(StepContext context)
    {
        ulong tick = context.Boundary.Tick;
        WorldRecords records = context.Records;
        ImmutableArray<WorkOrder>? script = options.Orders?.Invoke(tick, records);
        MorningPlan plan = MorningPlanner.Plan(records, tick, context.Settlements[0], script, options.Sowing);
        var edit = new StepEdit(context);
        foreach (var (cell, household) in plan.Claims)
        {
            edit.Claim(cell, household);
        }

        int at = 0;
        foreach (Walker trip in plan.Trips)
        {
            while (context.People[at].Id != trip.PersonId)
            {
                at++;
            }

            if (trip.Cargo != Stock.Empty)
            {
                Household home = edit.HouseholdOf(context.People[at].HouseholdId);
                edit.Set(home with { Stock = home.Stock - trip.Cargo });
            }
        }

        edit.Commit();
        context.Move(
            context.Transport with { DispatchTick = tick, Outcome = plan.Outcome, Walkers = plan.Trips }, context.People, Motion);
    }
}
