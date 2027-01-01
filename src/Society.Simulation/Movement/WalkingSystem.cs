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
    /// <param name="chooseOrders">
    /// Replaces only the choice of walkers, departures and target, for tests. Called once a day at the dispatch hour
    /// with the camp and the people after the elapsed hour. Null for the daily survey.
    /// </param>
    public WalkingSystem(Func<ulong, Settlement, ImmutableArray<Person>, MorningOrders>? chooseOrders = null)
    {
    }

    public StepPhase Phase => StepPhase.MovementAndWork;

    public int Order => 0;

    public string Key => "walking";

    public void Run(StepContext context)
    {
    }
}
