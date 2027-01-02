using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>The trips of one morning and the land claimed for them.</summary>
/// <param name="Trips">By person ID, each about to leave camp.</param>
internal sealed record MorningPlan(string Outcome, ImmutableArray<Walker> Trips, ImmutableArray<(int Cell, ulong HouseholdId)> Claims);

/// <summary>
/// Gives each adult at camp at most one trip. Every site, tool, gram of seed and expected delivery is reserved as soon as
/// a trip is accepted, so later choices can rely on it. See "Daily orders" in docs/subsistence.md.
/// </summary>
internal sealed class MorningPlanner
{
    private readonly WorldRecords _records;
    private readonly Catalogue _catalogue;
    private readonly Settlement _camp;
    private readonly ulong _tick;
    private readonly ulong _day;
    private readonly int _month;
    private readonly Season _season;
    private readonly bool _sowing;
    private readonly CampSearch _search;
    private readonly CampSites _sites;
    private readonly List<Home> _homes = [];
    private readonly HashSet<int> _booked = [];
    private readonly Dictionary<int, ulong> _owners = [];
    private readonly List<(int Cell, ulong HouseholdId)> _claims = [];
    private readonly SortedDictionary<ulong, Walker> _trips = [];

    private MorningPlanner(WorldRecords records, ulong tick, Settlement camp, bool sowing)
    {
        _records = records;
        _catalogue = records.Catalogue;
        _camp = camp;
        _tick = tick;
        _day = SimulationCalendar.DayAt(tick);
        _month = SimulationCalendar.DateAt(tick).Month;
        _season = SimulationCalendar.SeasonAt(tick);
        _sowing = sowing;
        _search = CampSearch.Of(records.Terrain, records.CellOf(camp), records.Transport.Wear, _catalogue.Walking);
        _sites = _search.SitesFor(_catalogue);
        foreach (Field field in records.Environment.Fields)
        {
            _owners.Add(field.Cell, field.HouseholdId);
        }

        ILookup<ulong, Person> living = records.People.Where(p => p.Life == LifeStatus.Alive).ToLookup(p => p.HouseholdId);
        PointCm centre = PointCm.CentreOf(camp.Column, camp.Row);
        foreach (Household household in records.Households.Where(h => h.SettlementId == camp.Id))
        {
            _homes.Add(new Home(household, HouseholdNeeds.Of(_day, living[household.Id], _catalogue))
            {
                Adults = new Queue<ulong>(living[household.Id]
                    .Where(p => p.AgeYearsAt(tick) >= _catalogue.Walking.AdultYears && (p.XCm, p.YCm) == (centre.XCm, centre.YCm))
                    .Select(p => p.Id).Order()),
                ToolsLeft = household.Stock.Tools,
            });
        }

        // One pass over the fields instead of one for each household.
        Dictionary<ulong, Home> byId = _homes.ToDictionary(h => h.Id);
        foreach (Field field in records.Environment.Fields)
        {
            if (byId.TryGetValue(field.HouseholdId, out Home? home))
            {
                home.Field = field;
            }
        }
    }

    /// <param name="records">The world after the elapsed hour.</param>
    /// <param name="script">Orders to carry out in place of the households' own choices, or null.</param>
    /// <param name="sowing">False for a trial without farming.</param>
    public static MorningPlan Plan(
        WorldRecords records, ulong tick, Settlement camp, ImmutableArray<WorkOrder>? script, bool sowing)
    {
        var planner = new MorningPlanner(records, tick, camp, sowing);
        if (planner._homes.TrueForAll(h => h.Adults.Count == 0))
        {
            return new MorningPlan(WalkOutcomes.NoAdult, [], []);
        }

        if (script is { } orders)
        {
            planner.Follow(orders);
        }
        else
        {
            planner.Choose();
        }

        return new MorningPlan(
            planner._trips.Count > 0 ? WalkOutcomes.Assigned : WalkOutcomes.NoTask, [.. planner._trips.Values], [.. planner._claims]);
    }

    /// <summary>Households take turns in one drawn order, so nobody gets a second site before all have had a first.</summary>
    private void Choose()
    {
        Dictionary<ulong, Home> homes = _homes.ToDictionary(h => h.Id);
        Home[] order = [.. KeyedRandom.RankTies(homes.Keys, _records.Seed, _tick, RandomDomain.FoodTies, _camp.Id).Select(id => homes[id])];
        while (Array.Exists(order, home => home.Adults.Count > 0))
        {
            foreach (Home home in order)
            {
                if (home.Adults.TryDequeue(out ulong person) && NextTask(home) is { } task)
                {
                    Accept(home, person, task);
                }
            }
        }
    }

    private void Follow(ImmutableArray<WorkOrder> orders)
    {
        Dictionary<ulong, Home> homes = _homes.SelectMany(h => h.Adults, (Home, Id) => (Home, Id)).ToDictionary(a => a.Id, a => a.Home);
        foreach (WorkOrder order in orders)
        {
            if (homes.TryGetValue(order.PersonId, out Home? home) && !_trips.ContainsKey(order.PersonId)
                && TaskAt(home, order.Activity, order.Cell, order.MaxUnits) is { } task)
            {
                Accept(home, order.PersonId, task);
            }
        }
    }

    /// <summary>The first priority with something that can be done, or null to rest.</summary>
    private WorkTask? NextTask(Home home)
    {
        // Below a day of fresh food, a household that is also short of stores looks for any food it can bring home.
        const int UrgentDays = 1;
        WorkRules work = _catalogue.Work;
        NutritionRules nutrition = _catalogue.Nutrition;
        Stock goods = home.Goods + home.Arriving;
        long fresh = HouseholdNeeds.PartsIn(goods with { Grain = 0 }, nutrition);
        long protectedParts = ProtectedSeed(home, goods) * HouseholdNeeds.PartsPerGram(Goods.Grain, nutrition);
        long food = HouseholdNeeds.PartsIn(goods, nutrition) - protectedParts;
        long partsPerDay = home.Need.FoodMilli * (Catalogue.PartsPerRation / 1_000);

        WorkTask? task = null;
        if (goods.Firewood < home.Need.FuelGrams * UrgentDays)
        {
            task = Nearest(home, Activities.Wood, _sites.Wood);
        }

        if (task is null && food < partsPerDay * work.FoodBufferDays && fresh < partsPerDay * UrgentDays)
        {
            task = MostFood(home, withGrain: true);
        }

        if (home.Field is { } field)
        {
            task ??= TaskAt(home, Activities.Haul, field.Cell);
        }

        task ??= FieldTask(home);
        if (task is null && fresh < partsPerDay * work.FreshBufferDays)
        {
            task = MostFood(home, withGrain: false);
        }

        if (task is null && goods.Firewood < home.Need.FuelGrams * work.FuelBufferDays)
        {
            task = Nearest(home, Activities.Wood, _sites.Wood);
        }

        return task;
    }

    private WorkTask? Nearest(Home home, string activity, ImmutableArray<int> nearestFirst)
    {
        foreach (int cell in nearestFirst)
        {
            if (TaskAt(home, activity, cell) is { } task)
            {
                return task;
            }
        }

        return null;
    }

    private WorkTask? FieldTask(Home home)
    {
        if (home.Field is { } field)
        {
            // At most one of these is in season.
            return TaskAt(home, Activities.Cut, field.Cell) ?? TaskAt(home, Activities.Tend, field.Cell)
                ?? TaskAt(home, Activities.Sow, field.Cell);
        }

        return IsInSeason(Activities.Sow) && home.Goods.Grain >= _catalogue.Crop.SeedGramsPerM2 ? FirstClaim(home) : null;
    }

    /// <summary>The most fertile free land within an easy walk, or else the nearest beyond it.</summary>
    private WorkTask? FirstClaim(Home home)
    {
        WorkTask? best = null;
        int bestFertility = 0;
        foreach (int cell in _sites.Fields)
        {
            if (_search.SecondsTo(cell) > _catalogue.Crop.PreferredWalkSeconds && best is not null)
            {
                break;
            }

            int fertility = _records.Terrain.Cells[cell].FertilityPpm;
            if ((best is null || fertility > bestFertility) && TaskAt(home, Activities.Sow, cell) is { } task)
            {
                (best, bestFertility) = (task, fertility);
                if (task.Seconds > _catalogue.Crop.PreferredWalkSeconds)
                {
                    break;
                }
            }
        }

        return best;
    }

    /// <summary>The trip that brings home the most food. Ties go to the shorter walk, the lower cell, then the activity.</summary>
    private WorkTask? MostFood(Home home, bool withGrain)
    {
        WorkTask? best = null;
        Scan(Activities.Fish, _sites.Fish);
        Scan(Activities.Forage, _sites.Forage);
        if (withGrain && home.Field is { } field)
        {
            Offer(TaskAt(home, Activities.Haul, field.Cell));
            Offer(TaskAt(home, Activities.Cut, field.Cell));
        }

        return best;

        void Scan(string activity, ImmutableArray<int> nearestFirst)
        {
            int from = -1;
            long most = 0;
            foreach (int cell in nearestFirst)
            {
                int seconds = _search.SecondsTo(cell)!.Value;
                if (seconds != from)
                {
                    // Nothing this far away or farther can bring home more than this, however full the site is.
                    from = seconds;
                    most = Math.Min(_catalogue.Work.LoadGrams, UnitsIn(activity, seconds, tool: false))
                        * HouseholdNeeds.PartsPerGram(GoodOf(activity), _catalogue.Nutrition);
                }

                if (best is not null && (most < best.Parts || (most == best.Parts && seconds > best.Seconds)))
                {
                    return;
                }

                Offer(TaskAt(home, activity, cell));
            }
        }

        void Offer(WorkTask? task)
        {
            if (task?.Parts > 0 && (best is null || IsBetter(task, best)))
            {
                best = task;
            }
        }

        static bool IsBetter(WorkTask a, WorkTask b) =>
            a.Parts != b.Parts ? a.Parts > b.Parts
            : a.Seconds != b.Seconds ? a.Seconds < b.Seconds
            : a.Cell != b.Cell ? a.Cell < b.Cell
            : string.CompareOrdinal(a.Activity, b.Activity) < 0;
    }

    /// <summary>The largest batch of some work that every rule allows at a cell, or null if there is none.</summary>
    private WorkTask? TaskAt(Home home, string activity, int cell, long maxUnits = long.MaxValue)
    {
        if (_search.SecondsTo(cell) is not { } seconds || _booked.Contains(cell) || !IsInSeason(activity))
        {
            return null;
        }

        bool claimed = _owners.TryGetValue(cell, out ulong owner);
        Field? field = claimed && owner == home.Id ? home.Field : null;
        long load = _catalogue.Work.LoadGrams;
        long available = activity switch
        {
            Activities.Fish when !claimed || field is not null => Math.Min(load, WildStocks.At(_records, cell).FishGrams),
            Activities.Forage when !claimed => Math.Min(load, WildStocks.At(_records, cell).ForageGrams),
            Activities.Wood when !claimed => Math.Min(load, WildStocks.At(_records, cell).TimberGrams),
            Activities.Haul when field is not null => Math.Min(load, field.StoredGrams),
            Activities.Cut when field?.RipeGrams > 0 => field.SownM2 - field.CutM2,
            Activities.Tend when field is not null => field.SownM2 - field.TendedM2,
            Activities.Sow when field is not null
                || (home.Field is null && !claimed && CropYield.IsEligible(_records.Terrain, cell, _catalogue.Crop)) => Sowable(home),
            _ => 0,
        };
        bool tool = Activities.UsesTool(activity) && home.ToolsLeft > 0;
        long units = Math.Min(Math.Min(available, maxUnits), UnitsIn(activity, seconds, tool));
        if (units < 1)
        {
            return null;
        }

        string good = GoodOf(activity);
        long grams = activity switch
        {
            Activities.Cut => Math.Min(load, field!.StoredGrams
                + CropYield.Cut(field.RipeGrams, field.CutM2 + (int)units, field.SownM2)
                - CropYield.Cut(field.RipeGrams, field.CutM2, field.SownM2)),
            Activities.Sow or Activities.Tend => 0,
            _ => units,
        };
        return new WorkTask(
            activity, cell, seconds, units, tool, Stock.Of(good, grams), grams * HouseholdNeeds.PartsPerGram(good, _catalogue.Nutrition));
    }

    /// <summary>Area that the seed at home, the yearly target and one load allow.</summary>
    private long Sowable(Home home)
    {
        CropRules crop = _catalogue.Crop;
        long target = crop.MaxAreaM2 - (home.Field?.SownM2 ?? 0) - home.OnTheWayM2;
        return Math.Min(target, Math.Min(home.Goods.Grain, _catalogue.Work.LoadGrams) / crop.SeedGramsPerM2);
    }

    private long ProtectedSeed(Home home, Stock goods) => !_sowing ? 0 : HouseholdNeeds.ProtectedSeedGrams(
        _day, goods, home.Field, home.OnTheWayM2, _search, _owners.ContainsKey, _catalogue);

    private bool IsInSeason(string activity)
    {
        CropRules crop = _catalogue.Crop;
        return activity switch
        {
            Activities.Sow => _sowing && _month >= crop.SowMonth && _month < crop.TendMonth,
            Activities.Tend => _month >= crop.TendMonth && _month < crop.CutMonth && _season == Season.Spring,
            Activities.Cut => _month >= crop.CutMonth && _month < crop.CloseMonth,
            _ => true,
        };
    }

    /// <summary>Most that one trip has time for at some distance.</summary>
    private long UnitsIn(string activity, int seconds, bool tool) =>
        WorkRates.UnitsDone(activity, _catalogue.Walking.TripSeconds - 2L * seconds, tool, _season, _catalogue);

    private static string GoodOf(string activity) => activity switch
    {
        Activities.Fish => Goods.Fish,
        Activities.Forage => Goods.ForagedFood,
        Activities.Wood => Goods.Firewood,
        _ => Goods.Grain,
    };

    private void Accept(Home home, ulong personId, WorkTask task)
    {
        _booked.Add(task.Cell);
        home.ToolsLeft -= task.Tool ? 1 : 0;
        home.Arriving += task.Delivery;
        Stock cargo = default;
        if (task.Activity == Activities.Sow)
        {
            cargo = Stock.Of(Goods.Grain, task.Units * _catalogue.Crop.SeedGramsPerM2);
            home.Goods -= cargo;
            home.OnTheWayM2 += task.Units;
            if (home.Field is null)
            {
                home.Field = Field.Claimed(task.Cell, home.Id);
                _owners.Add(task.Cell, home.Id);
                _claims.Add((task.Cell, home.Id));
            }
        }

        WalkRoute route = _search.RouteTo(task.Cell);
        int work = checked((int)WorkRates.SecondsFor(task.Activity, task.Units, task.Tool, _season, _catalogue));
        _trips.Add(personId, WalkMotion.Progress(new Walker(
            personId, task.Activity, WalkStages.Outbound, route.Cells, route.EdgeSeconds, _tick, 0, 0, task.Units, work, work,
            task.Tool, cargo, 0), 0));
    }

    /// <param name="Seconds">One way.</param>
    /// <param name="Units">Grams or square metres, as <see cref="Activities"/> says.</param>
    /// <param name="Delivery">What comes home at the end of the trip.</param>
    /// <param name="Parts">Parts of food in the delivery.</param>
    private sealed record WorkTask(string Activity, int Cell, int Seconds, long Units, bool Tool, Stock Delivery, long Parts);

    /// <summary>One household's side of the morning.</summary>
    private sealed class Home(Household household, DailyNeed need)
    {
        public ulong Id => household.Id;

        public DailyNeed Need => need;

        /// <summary>Adults at camp who have not had their turn, by ID.</summary>
        public required Queue<ulong> Adults { get; init; }

        public long ToolsLeft { get; set; }

        /// <summary>At home, without the seed that today's trips take along.</summary>
        public Stock Goods { get; set; } = household.Stock;

        /// <summary>What today's trips will bring. Only the planner counts it before it is home.</summary>
        public Stock Arriving { get; set; }

        public Field? Field { get; set; }

        public long OnTheWayM2 { get; set; }
    }
}
