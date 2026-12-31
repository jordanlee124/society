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
    public void CommandsApplyInSequenceAtTheirBoundary()
    {
        WorldState world = EmptyWorld();
        var applied = new List<(ulong Tick, ulong Sequence)>();
        var system = new RecordingSystem(StepPhase.Commands, "commands", context =>
            applied.AddRange(context.TakeCommands("go").Select(c => (context.Boundary.Tick, c.Sequence))));

        Assert.True(world.TryEnqueue(new PendingCommand(2, 9, "go", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(2, 4, "go", default)));
        Assert.True(world.TryEnqueue(new PendingCommand(1, 5, "go", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(3, 9, "go", default)));
        Assert.False(world.TryEnqueue(new PendingCommand(0, 1, "go", default)));
        new WorldSimulation(world, [system]).Run(3);

        Assert.Equal([(1UL, 5UL), (2UL, 4UL), (2UL, 9UL)], applied);
        Assert.Empty(world.PendingCommands);
        Assert.False(world.TryEnqueue(new PendingCommand(2, 4, "go", default)));
    }

    [Fact]
    public void StaleTargetsAndUnclaimedCommandsAreRecordedAsRejected()
    {
        WorldState world = EmptyWorld();
        var claimed = new List<ulong>();
        var system = new RecordingSystem(StepPhase.Commands, "commands", context =>
            claimed.AddRange(context.TakeCommands("go").Select(c => c.Sequence)));
        world.TryEnqueue(new PendingCommand(1, 1, "go", new EntityRef("person", 5)));
        world.TryEnqueue(new PendingCommand(1, 2, "unknown", default));

        new WorldSimulation(world, [system]).Step();

        Assert.Empty(claimed);
        Assert.Equal(["command-rejected", "command-rejected"], world.Events.Select(e => e.Kind));
        Assert.Equal(new EntityRef("person", 5), world.Events[0].Subject);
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
        });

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

    private static WorldState EmptyWorld() => new(0, TerrainMap.CreateFlat(1, 1));
}
