using System;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>Owns the world host and is the only caller of <see cref="IWorldHost.AdvanceFrame"/>.</summary>
public partial class Main : Node2D
{
    /// <summary>Supplied to child scenes. Uses the shared fixture until P1.6 connects generated terrain.</summary>
    public IWorldHost Host { get; } = WorldFixtures.CreateTiny();

    public override void _Ready()
    {
        IWorldView view = Host.Current;
        GD.Print($"Society game host: rules={SimulationInfo.RulesVersion} tick={view.Tick} "
            + $"width={view.WidthCells} height={view.HeightCells} paused={Host.IsPaused}");
        GetNode<MapView>("MapView").Attach(Host);
    }

    public override void _Process(double delta) => Host.AdvanceFrame(TimeSpan.FromSeconds(delta));
}
