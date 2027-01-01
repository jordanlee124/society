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
            reader.Key("stage");
            string stage = reader.Text(WalkStages.All);
            reader.Key("surveyRemainingSeconds");
            int survey = reader.Int32();
            reader.Key("usedSeconds");
            walkers.Add(new Walker(person, stage, [.. cells], [.. seconds], depart, edge, elapsed, survey, reader.Int32()));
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
            reader.Key("highCell");
            int high = reader.Int32();
            reader.Key("lowCell");
            int low = reader.Int32();
            reader.Key("passes");
            wear.Add(new Wear(low, high, reader.Int32(), active));
            reader.EndObject();
        }

        reader.Section("transport");
        reader.EndObject();
        return new Transport(dispatch, outcome, walkers.ToImmutable(), wear.ToImmutable());
    }

    /// <summary>
    /// Requires trips and wear that the walking rules could have left at this tick. Who walks and where to is not
    /// checked, since later tasks and test fixtures send other people to other places.
    /// </summary>
    public static void Check(
        Transport transport, TerrainMap terrain, ImmutableArray<Settlement> settlements, ImmutableArray<Person> people, ulong clock)
    {
        WalkingRules rules = Catalogue.Current.Walking;
        ulong hour = clock % SimulationCalendar.HoursPerDay;
        ulong? due = settlements.IsEmpty || hour < (ulong)rules.StartHour ? null : clock - hour + (ulong)rules.StartHour;
        Require(transport.DispatchTick == due, $"the dispatch tick must be {due?.ToString() ?? "null"} at tick {clock}");
        Require((transport.Outcome == WalkOutcomes.Pending) == (due is null), $"'{transport.Outcome}' cannot be the outcome at tick {clock}");
        Require((transport.Outcome == WalkOutcomes.Assigned) == !transport.Walkers.IsEmpty, "only an assigned dispatch has walkers");
        Require((!settlements.IsEmpty && clock > (ulong)rules.StartHour) || transport.Wear.IsEmpty, "nobody can have worn the ground yet");

        WalkGraph graph = WalkGraph.Of(terrain);
        CheckWear(transport.Wear, graph, rules);
        int next = 0;
        foreach (Person person in people)
        {
            // Founding made one camp, which is everyone's home.
            Settlement camp = settlements[0];
            PointCm at = PointCm.CentreOf(camp.Column, camp.Row);
            if (next < transport.Walkers.Length && transport.Walkers[next].PersonId == person.Id)
            {
                Walker walker = transport.Walkers[next++];
                Require(person.Life == LifeStatus.Alive && person.AgeYearsAt(due.GetValueOrDefault()) >= rules.AdultYears,
                    $"walker {person.Id} is not a living adult");
                CheckWalker(walker, graph, camp.Row * terrain.WidthCells + camp.Column, terrain.Cells.Length, due.GetValueOrDefault(), clock, rules);
                at = WalkMotion.PositionOf(walker, terrain.WidthCells);
            }

            Require((person.XCm, person.YCm) == (at.XCm, at.YCm),
                $"person {person.Id} is at {person.XCm},{person.YCm} but should be at {at.XCm},{at.YCm}");
        }

        // People are in ID order, so a walker who was not met is repeated, out of order or nobody.
        Require(next == transport.Walkers.Length, "walkers must be different people in ID order");
        CheckTraffic(transport, rules);
    }

    /// <summary>Wear fades only at midnight, so every edge still shows at least the passes of today's trips.</summary>
    private static void CheckTraffic(Transport transport, WalkingRules rules)
    {
        var today = new Dictionary<(int Low, int High), int>();
        foreach (Walker walker in transport.Walkers)
        {
            int edges = walker.EdgeSeconds.Length;
            int walkedOut = walker.Stage switch
            {
                WalkStages.Waiting => 0,
                WalkStages.Outbound => walker.EdgeIndex.GetValueOrDefault(),
                _ => edges,
            };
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
                    (int a, int b) = (walker.Cells[i], walker.Cells[i + 1]);
                    (int, int) edge = (Math.Min(a, b), Math.Max(a, b));
                    today[edge] = today.GetValueOrDefault(edge) + passes;
                }
            }
        }

        Dictionary<(int, int), int> worn = transport.Wear.ToDictionary(w => (w.LowCell, w.HighCell), w => w.Passes);
        foreach (var (edge, passes) in today)
        {
            Require(worn.GetValueOrDefault(edge) >= Math.Min(passes, rules.WearCap),
                $"the wear between cells {edge.Low} and {edge.High} is below today's {passes} passes");
        }
    }

    private static void CheckWear(ImmutableArray<Wear> wear, WalkGraph graph, WalkingRules rules)
    {
        (int, int) last = (-1, -1);
        foreach (Wear edge in wear)
        {
            string name = $"the wear between cells {edge.LowCell} and {edge.HighCell}";
            Require(edge.LowCell < edge.HighCell, $"{name} must name the lower cell first");
            Require(last.CompareTo((edge.LowCell, edge.HighCell)) < 0, $"{name} is repeated or out of order");
            Require(graph.EdgeSeconds(edge.LowCell, edge.HighCell, false, rules) is not null, $"{name} is where nobody can walk");
            Require(edge.Passes >= 1 && edge.Passes <= rules.WearCap, $"{name} must be from 1 to {rules.WearCap} passes");
            Require(edge.Passes >= rules.PathEndsBelow || !edge.Active, $"{name} is too light for a path");
            Require(edge.Passes < rules.PathStartsAt || edge.Active, $"{name} is heavy enough to be a path");
            last = (edge.LowCell, edge.HighCell);
        }
    }

    private static void CheckWalker(
        Walker walker, WalkGraph graph, int camp, int cellCount, ulong dispatch, ulong clock, WalkingRules rules)
    {
        string name = $"walker {walker.PersonId}";
        ImmutableArray<int> cells = walker.Cells;
        ulong end = dispatch - (ulong)rules.StartHour + (ulong)rules.EndHour;
        Require(walker.DepartTick >= dispatch && walker.DepartTick < end, $"{name} cannot leave at tick {walker.DepartTick}");
        Require(cells.Length >= 2 && walker.EdgeSeconds.Length == cells.Length - 1, $"{name} needs one duration for each edge of a route");
        Require(cells[0] == camp, $"{name} must start at the camp");
        Require(cells.All(c => c >= 0 && c < cellCount) && cells.Distinct().Count() == cells.Length, $"{name} has an impossible route");
        for (int i = 0; i < walker.EdgeSeconds.Length; i++)
        {
            // A path can open or close during a trip, so the saved duration may be either one.
            int seconds = walker.EdgeSeconds[i];
            int? plain = graph.EdgeSeconds(cells[i], cells[i + 1], false, rules);
            Require(plain is not null, $"{name} cannot walk from cell {cells[i]} to {cells[i + 1]}");
            Require(seconds == plain || seconds == graph.EdgeSeconds(cells[i], cells[i + 1], true, rules),
                $"{name} cannot walk from cell {cells[i]} to {cells[i + 1]} in {seconds} s");
        }

        long trip = 2 * walker.EdgeSeconds.Sum(s => (long)s) + rules.SurveySeconds;
        Require(trip <= rules.DailySeconds && trip <= (long)(end - walker.DepartTick) * SecondsPerHour, $"{name} cannot finish today");

        // Nothing interrupts a trip, so the hours on duty decide exactly how far it has come.
        long duty = clock <= walker.DepartTick ? 0 : (long)(Math.Min(clock, end) - walker.DepartTick) * SecondsPerHour;
        Walker expected = WalkMotion.Progress(walker, clock < walker.DepartTick ? null : Math.Min(duty, trip), rules);
        Require((walker.Stage, walker.EdgeIndex, walker.EdgeElapsedSeconds, walker.SurveyRemainingSeconds, walker.UsedSeconds)
            == (expected.Stage, expected.EdgeIndex, expected.EdgeElapsedSeconds, expected.SurveyRemainingSeconds, expected.UsedSeconds),
            $"{name} must be at stage {expected.Stage} with {expected.UsedSeconds} s used at tick {clock}");
    }

    private static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }
}
