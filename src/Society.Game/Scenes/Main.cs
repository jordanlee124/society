using Godot;
using Society.Simulation;

namespace Society.Game;

public partial class Main : Node2D
{
    public override void _Ready() =>
        GD.Print($"Society game host: simulation rules {SimulationInfo.RulesVersion}");
}
