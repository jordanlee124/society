using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>One person to send, and the tick at which their first hour of walking starts.</summary>
public sealed record WalkOrder(ulong PersonId, ulong DepartTick);

/// <summary>Who goes out on one morning, and where to.</summary>
/// <param name="Walkers">By rising person ID. Empty if there is nobody to send, which is reported as no-adult.</param>
/// <param name="TargetCell">A cell to visit, or null for the fastest forest outside the camp cell.</param>
public sealed record MorningOrders(ImmutableArray<WalkOrder> Walkers, int? TargetCell);

/// <summary>
/// Moves people through each elapsed hour, wears in paths, and sends out the day's walkers at 07:00.
/// See docs/walking.md. P2.2 replaces the survey dispatch.
/// </summary>
public sealed class WalkingSystem : ISimulationSystem
{
    private const int SecondsPerHour = 3_600;

    private readonly Func<ulong, Settlement, ImmutableArray<Person>, MorningOrders> _chooseOrders;

    /// <param name="chooseOrders">
    /// Replaces only the choice of walkers, departures and target, for tests. Called once a day at the dispatch hour
    /// with the camp and the people after the elapsed hour. Null for the daily survey.
    /// </param>
    public WalkingSystem(Func<ulong, Settlement, ImmutableArray<Person>, MorningOrders>? chooseOrders = null)
    {
        _chooseOrders = chooseOrders ?? DailySurvey;
    }

    public StepPhase Phase => StepPhase.MovementAndWork;

    public int Order => 0;

    public string Key => "walking";

    public void Run(StepContext context)
    {
        if (context.Settlements.IsEmpty)
        {
            return;
        }

        WalkingRules rules = Catalogue.Current.Walking;
        ulong tick = context.Boundary.Tick;
        Transport before = context.Transport;
        ImmutableArray<Person> people = context.People;
        var motion = ImmutableArray.CreateBuilder<WalkRow>();
        var passes = new SortedDictionary<(int Low, int High), int>();
        Transport after = before with { Walkers = Settle(before.Walkers, tick, context.Terrain.WidthCells, rules, ref people, motion, passes) };
        if (passes.Count > 0)
        {
            after = after with { Wear = WearIn(after.Wear, passes, rules) };
        }

        if (context.Boundary.IsMidnight)
        {
            after = new Transport(null, WalkOutcomes.Pending, [], Decay(after.Wear, rules));
        }

        if (tick % SimulationCalendar.HoursPerDay == (ulong)rules.StartHour)
        {
            after = Dispatch(after, tick, context.Settlements[0], people, context.Terrain, rules);
        }

        // Records compare their arrays by reference, so this is false only if every part was left alone.
        if (after != before || motion.Count > 0)
        {
            context.Move(after, people, motion.ToImmutable());
        }
    }

    /// <summary>Spends the elapsed hour of every walker, in ID order.</summary>
    private static ImmutableArray<Walker> Settle(
        ImmutableArray<Walker> walkers, ulong tick, int widthCells, WalkingRules rules, ref ImmutableArray<Person> people,
        ImmutableArray<WalkRow>.Builder motion, SortedDictionary<(int Low, int High), int> passes)
    {
        ulong start = tick - 1;
        bool onDuty = start % SimulationCalendar.HoursPerDay is var hour && hour >= (ulong)rules.StartHour && hour < (ulong)rules.EndHour;
        ImmutableArray<Walker>.Builder? settled = null;
        ImmutableArray<Person>.Builder? moved = null;
        int at = 0;
        for (int i = 0; i < walkers.Length; i++)
        {
            Walker walker = walkers[i];
            if (walker.Stage == WalkStages.Waiting && tick == walker.DepartTick)
            {
                walker = WalkMotion.Progress(walker, 0, rules);
            }
            else if (onDuty && walker.Stage is not (WalkStages.Waiting or WalkStages.Done))
            {
                var waypoints = new List<TimedWaypoint>();
                walker = Spend(walker, Math.Min(SecondsPerHour, rules.DailySeconds - walker.UsedSeconds), widthCells, waypoints, passes);
                if (waypoints.Exists(w => (w.XCm, w.YCm) != (waypoints[0].XCm, waypoints[0].YCm)))
                {
                    motion.Add(new WalkRow(walker.PersonId, [.. waypoints]));
                }
            }

            if (ReferenceEquals(walker, walkers[i]))
            {
                continue;
            }

            settled ??= walkers.ToBuilder();
            settled[i] = walker;
            while (people[at].Id != walker.PersonId)
            {
                at++;
            }

            PointCm position = WalkMotion.PositionOf(walker, widthCells);
            if ((people[at].XCm, people[at].YCm) != (position.XCm, position.YCm))
            {
                moved ??= people.ToBuilder();
                moved[at] = people[at] with { XCm = position.XCm, YCm = position.YCm };
            }
        }

        people = moved?.ToImmutable() ?? people;
        return settled?.ToImmutable() ?? walkers;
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
                ? walker.EdgeSeconds[edge] - walker.EdgeElapsedSeconds : walker.SurveyRemainingSeconds;
            int spent = Math.Min(length, seconds - second);
            second += spent;
            walker = walker with { UsedSeconds = walker.UsedSeconds + spent };
            if (walker.EdgeIndex is not { } walked)
            {
                walker = walker with { SurveyRemainingSeconds = length - spent };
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
            : walker with { Stage = back ? WalkStages.Done : WalkStages.Survey, EdgeIndex = null, EdgeElapsedSeconds = 0 };
    }

    /// <summary>Adds the hour's completed traversals, then opens any edge that is now worn enough as a path.</summary>
    private static ImmutableArray<Wear> WearIn(
        ImmutableArray<Wear> wear, SortedDictionary<(int Low, int High), int> passes, WalkingRules rules)
    {
        var edges = new SortedDictionary<(int Low, int High), Wear>(wear.ToDictionary(w => (w.LowCell, w.HighCell)));
        foreach (var (edge, count) in passes)
        {
            Wear old = edges.GetValueOrDefault(edge) ?? new Wear(edge.Low, edge.High, 0, false);
            int total = (int)Math.Min((long)old.Passes + count, rules.WearCap);
            edges[edge] = old with { Passes = total, Active = old.Active || total >= rules.PathStartsAt };
        }

        return [.. edges.Values];
    }

    private static ImmutableArray<Wear> Decay(ImmutableArray<Wear> wear, WalkingRules rules) =>
        [.. wear.Where(w => w.Passes > rules.NightlyDecay).Select(w => w with
        {
            Passes = w.Passes - rules.NightlyDecay,
            Active = w.Active && w.Passes - rules.NightlyDecay >= rules.PathEndsBelow,
        })];

    private Transport Dispatch(
        Transport transport, ulong tick, Settlement camp, ImmutableArray<Person> people, TerrainMap terrain, WalkingRules rules)
    {
        MorningOrders orders = _chooseOrders(tick, camp, people);
        if (orders.Walkers.IsEmpty)
        {
            return transport with { DispatchTick = tick, Outcome = WalkOutcomes.NoAdult, Walkers = [] };
        }

        ulong end = tick + (ulong)(rules.EndHour - rules.StartHour);
        long budget = rules.DailySeconds;
        for (int i = 0; i < orders.Walkers.Length; i++)
        {
            WalkOrder order = orders.Walkers[i];
            if (order.DepartTick < tick || order.DepartTick >= end || (i > 0 && order.PersonId <= orders.Walkers[i - 1].PersonId))
            {
                throw new InvalidOperationException(
                    $"The order for person {order.PersonId} at tick {order.DepartTick} is out of ID order or working hours.");
            }

            budget = Math.Min(budget, (long)(end - order.DepartTick) * SecondsPerHour);
        }

        HashSet<(int, int)> paths = [.. transport.Wear.Where(w => w.Active).Select(w => (w.LowCell, w.HighCell))];
        // The start never qualifies, so the camp's own trees do not count.
        WalkRoute? route = budget <= rules.SurveySeconds ? null : WalkGraph.Of(terrain).FastestRoute(
            camp.Row * terrain.WidthCells + camp.Column,
            cell => orders.TargetCell is { } target ? cell == target : terrain.Cells[cell].BiomeKey == Biomes.Forest,
            (low, high) => paths.Contains((low, high)), rules, (budget - rules.SurveySeconds) / 2);
        return transport with
        {
            DispatchTick = tick,
            Outcome = route is null ? WalkOutcomes.NoReachableWood : WalkOutcomes.Assigned,
            Walkers = route is null ? [] : [.. orders.Walkers.Select(order => WalkMotion.Progress(
                new Walker(order.PersonId, WalkStages.Waiting, route.Cells, route.EdgeSeconds, order.DepartTick, null, 0, rules.SurveySeconds, 0),
                order.DepartTick == tick ? 0 : null, rules))],
        };
    }

    /// <summary>The lowest-ID adults at camp, leaving one after another for the nearest forest.</summary>
    private static MorningOrders DailySurvey(ulong tick, Settlement camp, ImmutableArray<Person> people)
    {
        WalkingRules rules = Catalogue.Current.Walking;
        PointCm centre = PointCm.CentreOf(camp.Column, camp.Row);
        return new MorningOrders(
            [.. people
                .Where(p => p.Life == LifeStatus.Alive && p.AgeYearsAt(tick) >= rules.AdultYears
                    && (p.XCm, p.YCm) == (centre.XCm, centre.YCm))
                .Take(rules.SurveyWalkers)
                .Select((p, i) => new WalkOrder(p.Id, tick + (ulong)(i * rules.DepartureGapHours)))],
            null);
    }
}
