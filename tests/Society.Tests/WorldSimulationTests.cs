using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class WorldSimulationTests
{
    private const string Hourly = "Commands MovementAndWork";

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, Hourly + " Commit")]
    [InlineData(24, Hourly + " ProductionAndPay MarketsAndPopulation Commit")]
    [InlineData(168, Hourly + " ProductionAndPay MarketsAndPopulation WeeklyDecisions Commit")]
    [InlineData(744, Hourly + " ProductionAndPay MarketsAndPopulation MonthlyPlanning Commit")]
    [InlineData(2160, Hourly + " SeasonStart ProductionAndPay MarketsAndPopulation MonthlyPlanning Commit")]
    [InlineData(8760, Hourly + " SeasonStart ProductionAndPay MarketsAndPopulation MonthlyPlanning YearlyReview Commit")]
    [InlineData(61320, Hourly + " SeasonStart ProductionAndPay MarketsAndPopulation WeeklyDecisions MonthlyPlanning YearlyReview Commit")]
    public void HandlersRunInContractOrderAtEachBoundary(ulong tick, string expected)
    {
        var last = new List<string>();
        // Registered backwards, so only the scheduler can produce the contract order.
        var systems = Enum.GetValues<StepPhase>().Reverse().Select(phase =>
            new RecordingSystem(phase, phase.ToString(), context =>
            {
                if (context.Boundary.Tick == tick)
                {
                    last.Add(phase.ToString());
                }
            }));
        var simulation = new WorldSimulation(EmptyWorld(), systems);

        simulation.Run(tick);

        Assert.Equal(tick, simulation.World.Tick);
        Assert.Equal(expected, string.Join(' ', last));
    }

    [Fact]
    public void SystemsWithinAPhaseSortByOrderThenKey()
    {
        var ran = new List<string>();
        RecordingSystem Make(string key, int order) =>
            new(StepPhase.MovementAndWork, key, _ => ran.Add(key), order);

        new WorldSimulation(EmptyWorld(), [Make("b", 1), Make("c", 0), Make("a", 1)]).Step();

        Assert.Equal(["c", "a", "b"], ran);
        Assert.Throws<ArgumentException>(() => new WorldSimulation(EmptyWorld(), [Make("a", 0), Make("a", 1)]));
    }

    [Fact]
    public void CommandsOfDifferentKindsShareOneSequence()
    {
        WorldState world = EmptyWorld();
        var applied = new List<(ulong Tick, ulong Sequence)>();
        void Apply(StepContext context, PendingCommand command) =>
            applied.Add((context.Boundary.Tick, command.Sequence));

        Assert.True(world.TryEnqueue(new PendingCommand(2, 9, "a", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(2, 4, "b", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(2, 7, "a", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(1, 5, "b", default)));
        new WorldSimulation(world, null, [new RecordingHandler("a", Apply), new RecordingHandler("b", Apply)]).Run(3);

        Assert.Equal([(1UL, 5UL), (2UL, 4UL), (2UL, 7UL), (2UL, 9UL)], applied);
        Assert.Empty(world.PendingCommands);
    }

    [Fact]
    public void DuplicateAndLateCommandsAreRefused()
    {
        WorldState world = EmptyWorld();
        Assert.True(world.TryEnqueue(new PendingCommand(1, 5, "a", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(2, 5, "a", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(0, 6, "a", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(1, 0, "a", default)));

        new WorldSimulation(world).Step();

        Assert.Equal(5UL, world.CommandCursor);
        Assert.False(world.TryEnqueue(new PendingCommand(9, 5, "a", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(9, 6, "a", default)));
    }

    [Fact]
    public void StalenessIsCheckedWhenEachCommandsTurnComes()
    {
        WorldState world = EmptyWorld();
        var handled = new List<ulong>();
        var create = new RecordingHandler("create", (context, _) => context.IssueId("person"));
        var greet = new RecordingHandler("greet", (_, command) => handled.Add(command.Sequence));
        var person = new EntityRef("person", 1);
        world.TryEnqueue(new PendingCommand(1, 1, "greet", person));
        world.TryEnqueue(new PendingCommand(1, 2, "create", default));
        world.TryEnqueue(new PendingCommand(1, 3, "greet", person));
        world.TryEnqueue(new PendingCommand(1, 4, "unknown", default));

        new WorldSimulation(world, null, [create, greet]).Step();

        Assert.Equal([3UL], handled);
        Assert.Equal(["command-rejected", "command-rejected"], world.Events.Select(e => e.Kind));
        Assert.Equal([person, default], world.Events.Select(e => e.Subject));
    }

    [Fact]
    public void ScheduledWorkArrivesOnceAtItsTick()
    {
        var arrived = new List<ulong>();
        var system = new RecordingSystem(StepPhase.Commit, "work", context =>
        {
            if (context.Boundary.Tick == 19)
            {
                context.Schedule(25, "wake");
                Assert.Throws<ArgumentOutOfRangeException>(() => context.Schedule(19, "wake"));
            }

            arrived.AddRange(context.TakeWork("wake").Select(_ => context.Boundary.Tick));
        }, workKinds: "wake");

        new WorldSimulation(EmptyWorld(), [system]).Run(30);

        Assert.Equal([25UL], arrived);
    }

    [Fact]
    public void AFailedStepCannotBeCommittedOrResumed()
    {
        WorldState world = EmptyWorld();
        var system = new RecordingSystem(StepPhase.MovementAndWork, "fails", context =>
        {
            if (context.Boundary.Tick == 2)
            {
                throw new OverflowException();
            }
        });
        var simulation = new WorldSimulation(world, [system]);
        simulation.Step();

        Assert.Throws<OverflowException>(simulation.Step);
        Assert.Throws<InvalidOperationException>(simulation.Step);
        Assert.Equal(1UL, world.Tick);
        Assert.Throws<InvalidOperationException>(() => new WorldSimulation(world));
        Assert.Throws<InvalidOperationException>(() => CanonicalState.Digest(world));
    }

    [Fact]
    public void FailedStepCannotPublishPartialTerrainThroughANewHost()
    {
        var system = new RecordingSystem(StepPhase.MovementAndWork, "flood", context =>
        {
            context.ReplaceTerrain(TerrainMap.CreateFlat(1, 1));
            throw new OverflowException();
        });
        var simulation = new WorldSimulation(EmptyWorld(), [system]);
        var host = new WorldHost(simulation);

        Assert.Throws<OverflowException>(() => host.TryStep());
        Assert.Equal(0UL, host.Current.TerrainRevision);
        Assert.Throws<InvalidOperationException>(() => new WorldHost(simulation));
    }

    [Fact]
    public void CommandsCannotSlipIntoAnAlreadyResolvingBoundary()
    {
        WorldState world = EmptyWorld();
        var system = new RecordingSystem(StepPhase.Commit, "late", context =>
            Assert.False(world.TryEnqueue(new PendingCommand(context.Boundary.Tick, 1, "late", default))));
        new WorldSimulation(world, [system]).Step();
        Assert.Empty(world.PendingCommands);
    }

    [Fact]
    public void EarlierQueuedSequenceDoesNotLowerTheCursor()
    {
        WorldState world = EmptyWorld();
        Assert.True(world.TryEnqueue(new PendingCommand(2, 1, "a", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(1, 2, "a", default)));
        new WorldSimulation(world).Run(2);
        Assert.Equal(2UL, world.CommandCursor);
        Assert.False(world.TryEnqueue(new PendingCommand(3, 1, "a", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(3, 2, "a", default)));
    }

    [Fact]
    public void WorkNobodyClaimsFailsLoudly()
    {
        var system = new RecordingSystem(StepPhase.Commit, "forgetful", context =>
        {
            if (context.Boundary.Tick == 1)
            {
                context.Schedule(2, "orphan");
            }
        });

        Assert.Throws<InvalidOperationException>(() => new WorldSimulation(EmptyWorld(), [system]).Run(2));
    }

    [Fact]
    public void SystemsMustDeclareTheWorkTheyTake()
    {
        var system = new RecordingSystem(StepPhase.Commit, "sly", context => context.TakeWork("wake"), workKinds: "sleep");
        var handler = new RecordingHandler("grab", (context, _) => context.TakeWork("sleep"));
        WorldState world = EmptyWorld();
        world.TryEnqueue(new PendingCommand(1, 1, "grab", default));

        Assert.Contains("'sly'", Assert.Throws<InvalidOperationException>(
            new WorldSimulation(EmptyWorld(), [system]).Step).Message);
        Assert.Contains("command handler", Assert.Throws<InvalidOperationException>(
            new WorldSimulation(world, [system], [handler]).Step).Message);
    }

    [Fact]
    public void SystemsMustTakeTheWorkTheyDeclare()
    {
        var idle = new RecordingSystem(StepPhase.Commit, "idle", context =>
        {
            if (context.Boundary.Tick == 1)
            {
                context.Schedule(2, "wake");
            }
        }, workKinds: "wake");
        var simulation = new WorldSimulation(EmptyWorld(), [idle]);
        simulation.Step();
        Assert.Contains("'idle'", Assert.Throws<InvalidOperationException>(simulation.Step).Message);
    }

    [Fact]
    public void UnsupportedKindsConsidersEverySystem()
    {
        WorldState world = EmptyWorld();
        world.TryEnqueue(new PendingCommand(30, 1, "plough", default));
        // Work at tick 24 falls on midnight. Work at tick 25 does not.
        new WorldSimulation(world, [new RecordingSystem(StepPhase.Commit, "plan", context =>
        {
            context.Schedule(24, "bake");
            context.Schedule(25, "bake");
            context.Schedule(25, "wake");
        })]).Step();
        static RecordingSystem Claims(string key, StepPhase phase, params string[] kinds) => new(phase, key, _ => { }, workKinds: kinds);
        RecordingSystem other = Claims("other", StepPhase.Commit, "unrelated");
        RecordingSystem wake = Claims("wake", StepPhase.Commit, "wake");
        var handler = new RecordingHandler("plough", (_, _) => { });

        Assert.Equal(["bake", "plough", "wake"], new WorldSimulation(world).UnsupportedKinds());
        Assert.Equal(["bake", "plough", "wake"], new WorldSimulation(world, [other]).UnsupportedKinds());
        Assert.Equal(["bake"], new WorldSimulation(world, [other, wake], [handler]).UnsupportedKinds());
        // A midnight system never runs at tick 25, so it cannot claim all the baking.
        Assert.Equal(["bake"], new WorldSimulation(
            world, [other, wake, Claims("bake", StepPhase.ProductionAndPay, "bake")], [handler]).UnsupportedKinds());
        Assert.Empty(new WorldSimulation(
            world, [other, wake, Claims("bake", StepPhase.MovementAndWork, "bake")], [handler]).UnsupportedKinds());
    }

    private static WorldState EmptyWorld() => new(0, TerrainMap.CreateFlat(1, 1));
}
