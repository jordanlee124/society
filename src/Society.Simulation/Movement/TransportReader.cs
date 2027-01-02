using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>Reads trips and wear, and checks them against the land, the people and the saved clock.</summary>
internal static class TransportReader
{
    private const int SecondsPerHour = 3_600;

    public static Transport Read(ref CanonicalReader reader)
    {
        reader.Section("transport");
        reader.Key("transport");
        reader.BeginObject();
        reader.Key("dispatchTick");
        ulong? dispatch = reader.OptionalUnsigned();
        reader.Key("outcome");
        string outcome = reader.Text(WalkOutcomes.All);
        reader.Key("walkers");
        reader.Section("transport.walkers");
        var walkers = ImmutableArray.CreateBuilder<Walker>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("activity");
            string activity = reader.Text(Activities.All);
            reader.Key("cargo");
            Stock cargo = RecordCodec.ReadStock(ref reader);
            reader.Key("cells");
            List<int> cells = reader.Int32Array();
            reader.Key("departTick");
            ulong depart = reader.Unsigned();
            reader.Key("edgeElapsedSeconds");
            int elapsed = reader.Int32();
            reader.Key("edgeIndex");
            int? edge = reader.OptionalInt32();
            reader.Key("edgeSeconds");
            List<int> seconds = reader.Int32Array();
            reader.Key("personId");
            ulong person = reader.Unsigned();
            long units = RecordCodec.ReadAmount(ref reader, "plannedUnits");
            int work = RecordCodec.ReadCount(ref reader, "plannedWorkSeconds");
            reader.Key("stage");
            string stage = reader.Text(WalkStages.All);
            reader.Key("tool");
            bool tool = reader.Bool();
            reader.Key("usedSeconds");
            int used = reader.Int32();
            reader.Key("workRemainingSeconds");
            walkers.Add(new Walker(
                person, activity, stage, [.. cells], [.. seconds], depart, edge, elapsed, units, work, reader.Int32(), tool, cargo, used));
            reader.EndObject();
        }

        reader.Section("transport");
        reader.Key("wear");
        reader.Section("transport.wear");
        var wear = ImmutableArray.CreateBuilder<Wear>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("active");
            bool active = reader.Bool();
            reader.Key("dawnActive");
            bool dawnActive = reader.Bool();
            reader.Key("dawnPasses");
            int dawnPasses = reader.Int32();
            reader.Key("highCell");
            int high = reader.Int32();
            reader.Key("lowCell");
            int low = reader.Int32();
            reader.Key("passes");
            wear.Add(new Wear(low, high, reader.Int32(), active, dawnPasses, dawnActive));
            reader.EndObject();
        }

        reader.Section("transport");
        reader.EndObject();
        return new Transport(dispatch, outcome, walkers.ToImmutable(), wear.ToImmutable());
    }

    /// <summary>
    /// Requires trips and wear that the rules could have left at this tick. Whether a household would have chosen a trip
    /// is not checked. The goods and areas that trips moved are checked with the fields, sites and accounts.
    /// </summary>
    public static void Check(WorldRecords records, ulong clock)
    {
        WalkingRules rules = records.Catalogue.Walking;
        Transport transport = records.Transport;
        ulong hour = clock % SimulationCalendar.HoursPerDay;
        ulong? due = records.Settlements.IsEmpty || hour < (ulong)rules.StartHour ? null : clock - hour + (ulong)rules.StartHour;
        Require(transport.DispatchTick == due, $"the dispatch tick must be {due?.ToString() ?? "null"} at tick {clock}");
        Require((transport.Outcome == WalkOutcomes.Pending) == (due is null), $"'{transport.Outcome}' cannot be the outcome at tick {clock}");
        Require((transport.Outcome == WalkOutcomes.Assigned) == !transport.Walkers.IsEmpty, "only an assigned dispatch has walkers");
        Require((!records.Settlements.IsEmpty && clock > (ulong)rules.StartHour) || transport.Wear.IsEmpty, "nobody can have worn the ground yet");

        WalkGraph graph = WalkGraph.Of(records.Terrain);
        int width = records.Terrain.WidthCells;
        Dictionary<(int, int), Wear> worn = CheckWear(transport.Wear, graph, clock, rules);
        int next = 0;
        bool hasAdult = false;
        foreach (Person person in records.People)
        {
            // Founding made one camp, which is everyone's home.
            Settlement camp = records.Settlements[0];
            PointCm at = PointCm.CentreOf(camp.Column, camp.Row);
            bool isAdult = due is { } start && person.Life == LifeStatus.Alive && person.AgeYearsAt(start) >= rules.AdultYears;
            hasAdult |= isAdult;
            if (next < transport.Walkers.Length && transport.Walkers[next].PersonId == person.Id)
            {
                Walker walker = transport.Walkers[next++];
                Require(isAdult, $"walker {person.Id} is not a living adult");
                CheckRoute(walker, graph, worn, records.CellOf(camp), due.GetValueOrDefault(), rules);
                CheckWork(walker, records, person.HouseholdId);
                CheckProgress(walker, clock, rules);
                at = WalkMotion.PositionOf(walker, width);
            }

            Require((person.XCm, person.YCm) == (at.XCm, at.YCm),
                $"person {person.Id} is at {person.XCm},{person.YCm} but should be at {at.XCm},{at.YCm}");
        }

        // People are in ID order, so a walker who was not met is repeated, out of order or nobody.
        Require(next == transport.Walkers.Length, "walkers must be different people in ID order");
        Require(due is null || (transport.Outcome == WalkOutcomes.NoAdult) == !hasAdult, $"'{transport.Outcome}' does not fit the adults at camp");
        HashSet<int> booked = [];
        Require(transport.Walkers.All(w => booked.Add(w.Site)), "two people work in one cell");
        CheckTraffic(transport, worn, rules);
    }

    /// <summary>Square metres or grams that a trip has finished.</summary>
    public static long UnitsDone(Walker walker, Catalogue catalogue) => Math.Min(walker.PlannedUnits, WorkRates.UnitsDone(
        walker.Activity, walker.WorkedSeconds, walker.Tool, SimulationCalendar.SeasonAt(walker.DepartTick), catalogue));

    /// <summary>Wear fades only at midnight, so every edge shows its wear at dawn and the passes of today's trips.</summary>
    private static void CheckTraffic(Transport transport, Dictionary<(int, int), Wear> worn, WalkingRules rules)
    {
        var today = new Dictionary<(int Low, int High), int>();
        foreach (Walker walker in transport.Walkers)
        {
            int edges = walker.EdgeSeconds.Length;
            int walkedOut = walker.Stage == WalkStages.Outbound ? walker.EdgeIndex.GetValueOrDefault() : edges;
            // The way back starts at the last edge.
            int firstWalkedBack = walker.Stage switch
            {
                WalkStages.Return => walker.EdgeIndex.GetValueOrDefault() + 1,
                WalkStages.Done => 0,
                _ => edges,
            };
            for (int i = 0; i < edges; i++)
            {
                int passes = (i < walkedOut ? 1 : 0) + (i >= firstWalkedBack ? 1 : 0);
                if (passes > 0)
                {
                    (int, int) edge = Edge(walker.Cells[i], walker.Cells[i + 1]);
                    Require(worn.ContainsKey(edge), $"{walker.PersonId} left no wear between cells {edge.Item1} and {edge.Item2}");
                    today[edge] = today.GetValueOrDefault(edge) + passes;
                }
            }
        }

        foreach (var (edge, wear) in worn)
        {
            int passes = Math.Min(rules.WearCap, wear.DawnPasses + today.GetValueOrDefault(edge));
            Require(wear.Passes == passes && wear.Active == (wear.DawnActive || passes >= rules.PathStartsAt),
                $"the wear between cells {wear.LowCell} and {wear.HighCell} does not follow from today's trips");
        }
    }

    private static Dictionary<(int, int), Wear> CheckWear(ImmutableArray<Wear> wear, WalkGraph graph, ulong clock, WalkingRules rules)
    {
        var worn = new Dictionary<(int, int), Wear>();
        (int, int) last = (-1, -1);
        foreach (Wear edge in wear)
        {
            string name = $"the wear between cells {edge.LowCell} and {edge.HighCell}";
            Require(edge.LowCell < edge.HighCell, $"{name} must name the lower cell first");
            Require(last.CompareTo((edge.LowCell, edge.HighCell)) < 0, $"{name} is repeated or out of order");
            Require(graph.EdgeSeconds(edge.LowCell, edge.HighCell, false, rules) is not null, $"{name} is where nobody can walk");
            Require(edge.Passes >= 1 && edge.Passes <= rules.WearCap, $"{name} must be from 1 to {rules.WearCap} passes");
            // Each day begins after a night's decay, and the first one on bare ground.
            int most = clock < SimulationCalendar.HoursPerDay ? 0 : rules.WearCap - rules.NightlyDecay;
            Require(edge.DawnPasses >= 0 && edge.DawnPasses <= most, $"{name} cannot have begun the day with {edge.DawnPasses} passes");
            Require(edge.DawnPasses >= rules.PathEndsBelow || !edge.DawnActive, $"{name} was too light for a path at dawn");
            Require(edge.DawnPasses < rules.PathStartsAt || edge.DawnActive, $"{name} was heavy enough to be a path at dawn");
            last = (edge.LowCell, edge.HighCell);
            worn.Add(last, edge);
        }

        return worn;
    }

    private static void CheckRoute(
        Walker walker, WalkGraph graph, Dictionary<(int, int), Wear> worn, int camp, ulong dispatch, WalkingRules rules)
    {
        string name = $"walker {walker.PersonId}";
        ImmutableArray<int> cells = walker.Cells;
        Require(walker.DepartTick == dispatch, $"{name} cannot leave at tick {walker.DepartTick}");
        Require(cells.Length >= 2 && walker.EdgeSeconds.Length == cells.Length - 1, $"{name} needs one duration for each edge of a route");
        Require(cells[0] == camp, $"{name} must start at the camp");
        Require(cells.Distinct().Count() == cells.Length, $"{name} crosses its own route");
        for (int i = 0; i < walker.EdgeSeconds.Length; i++)
        {
            // Only a path that was there at dawn makes today's trips shorter.
            bool onPath = worn.TryGetValue(Edge(cells[i], cells[i + 1]), out Wear? wear) && wear.DawnActive;
            Require(graph.EdgeSeconds(cells[i], cells[i + 1], onPath, rules) == walker.EdgeSeconds[i],
                $"{name} cannot walk from cell {cells[i]} to {cells[i + 1]} in {walker.EdgeSeconds[i]} s");
        }
    }

    private static void CheckWork(Walker walker, WorldRecords records, ulong householdId)
    {
        string name = $"walker {walker.PersonId}";
        Catalogue catalogue = records.Catalogue;
        CropRules crop = catalogue.Crop;
        int month = SimulationCalendar.DateAt(walker.DepartTick).Month;
        Season season = SimulationCalendar.SeasonAt(walker.DepartTick);
        Require(!walker.Tool || Activities.UsesTool(walker.Activity), $"{name} has no use for a tool");
        long load = walker.Activity switch
        {
            Activities.Sow => checked(walker.PlannedUnits * crop.SeedGramsPerM2),
            Activities.Tend or Activities.Cut => 0,
            _ => walker.PlannedUnits,
        };
        Require(walker.PlannedUnits >= 1 && load <= catalogue.Work.LoadGrams, $"{name} cannot plan {walker.PlannedUnits} units");
        Require(walker.PlannedWorkSeconds == WorkRates.SecondsFor(walker.Activity, walker.PlannedUnits, walker.Tool, season, catalogue),
            $"{name} cannot do {walker.PlannedUnits} units in {walker.PlannedWorkSeconds} s");
        Require(2 * walker.EdgeSeconds.Sum(s => (long)s) + walker.PlannedWorkSeconds <= catalogue.Walking.TripSeconds,
            $"{name} cannot finish today");
        Require(walker.WorkRemainingSeconds >= 0 && walker.WorkRemainingSeconds <= walker.PlannedWorkSeconds,
            $"{name} cannot have {walker.WorkRemainingSeconds} s of work left");

        // Trips never outlast the day, so what they still promise has to be there.
        long done = UnitsDone(walker, catalogue);
        long left = walker.PlannedUnits - done;
        Field? field = records.Environment.FieldAt(walker.Site);
        Site site = WildStocks.At(records, walker.Site);
        Require(!Activities.IsFieldWork(walker.Activity) || field?.HouseholdId == householdId, $"{name} works on a field that is not its own");
        bool possible = walker.Activity switch
        {
            Activities.Fish => (field is null || field.HouseholdId == householdId) && site.FishGrams >= left,
            Activities.Forage => field is null && site.ForageGrams >= left,
            Activities.Wood => field is null && site.TimberGrams >= left,
            Activities.Haul => field!.StoredGrams >= left,
            Activities.Sow => month >= crop.SowMonth && month < crop.TendMonth && field!.SownM2 >= done && field.SownM2 + left <= crop.MaxAreaM2,
            Activities.Tend => month >= crop.TendMonth && season == Season.Spring && field!.TendedM2 >= done
                && field.SownM2 - field.TendedM2 >= left,
            _ => month >= crop.CutMonth && month < crop.CloseMonth && field!.RipeGrams > 0 && field.CutM2 >= done
                && field.SownM2 - field.CutM2 >= left,
        };
        Require(possible, $"{name} cannot {walker.Activity} {walker.PlannedUnits} units in cell {walker.Site}");

        // Cut grain joins the cargo after the last square metre. What it left behind stays at the field until midnight.
        Stock cargo = walker.Stage == WalkStages.Done ? Stock.Empty : walker.Activity switch
        {
            Activities.Fish => Stock.Of(Goods.Fish, done),
            Activities.Forage => Stock.Of(Goods.ForagedFood, done),
            Activities.Wood => Stock.Of(Goods.Firewood, done),
            Activities.Haul => Stock.Of(Goods.Grain, done),
            Activities.Sow => Stock.Of(Goods.Grain, left * crop.SeedGramsPerM2),
            Activities.Cut when left == 0 => Stock.Of(Goods.Grain,
                Math.Min(catalogue.Work.LoadGrams, checked(field!.StoredGrams + walker.Cargo.Grain))),
            _ => Stock.Empty,
        };
        Require(walker.Cargo == cargo, $"{name} carries {walker.Cargo} but should have {cargo}");
    }

    /// <summary>Nothing interrupts a trip, so the hours on duty decide exactly how far it has come.</summary>
    private static void CheckProgress(Walker walker, ulong clock, WalkingRules rules)
    {
        long trip = 2 * walker.EdgeSeconds.Sum(s => (long)s) + walker.PlannedWorkSeconds;
        long duty = Math.Min(rules.TripSeconds, (long)(clock - walker.DepartTick) * SecondsPerHour);
        Walker expected = WalkMotion.Progress(walker, Math.Min(duty, trip));
        Require((walker.Stage, walker.EdgeIndex, walker.EdgeElapsedSeconds, walker.WorkRemainingSeconds, walker.UsedSeconds)
            == (expected.Stage, expected.EdgeIndex, expected.EdgeElapsedSeconds, expected.WorkRemainingSeconds, expected.UsedSeconds),
            $"walker {walker.PersonId} must be at stage {expected.Stage} with {expected.UsedSeconds} s used at tick {clock}");
    }

    private static (int, int) Edge(int a, int b) => (Math.Min(a, b), Math.Max(a, b));

    private static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }
}
