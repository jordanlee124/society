using System;
using System.IO;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Owns the world host and is the only caller of <see cref="IWorldHost.AdvanceFrame"/>. Saves and replaces the world
/// when the map asks for it.
/// </summary>
public partial class Main : Node2D
{
    private const string SaveFolder = "user://saves";

    private MapView _map = null!;
    private SaveSlot _slot = null!;
    private bool _discardElapsed;

    /// <summary>Set before the scene enters the tree to start from this world instead of a new region.</summary>
    public WorldState? StartingWorld { get; set; }

    /// <summary>Set before the scene enters the tree to use another file than the player's slot.</summary>
    public string? SavePath { get; set; }

    public WorldHost Host { get; private set; } = null!;

    public override void _Ready()
    {
        _slot = new SaveSlot(SavePath
            ?? Path.Combine(ProjectSettings.GlobalizePath(SaveFolder), "world" + SaveSlot.Extension));
        _map = GetNode<MapView>("MapView");
        _map.SaveRequested += Save;
        _map.LoadRequested += () => Load(_slot.Resume, "Loaded");
        _map.BackupRequested += () => Load(_slot.ResumeBackup, "Loaded the backup");
        try
        {
            Show(WorldSimulation.CreateStandard(
                StartingWorld ?? StartOptions.Parse(OS.GetCmdlineUserArgs()).CreateWorld()));
        }
        catch (ArgumentException error)
        {
            GD.PrintErr($"error: {error.Message}");
            SetProcess(false);
            GetTree().Quit(2);
            return;
        }

        IWorldView view = Host.Current;
        GD.Print($"Society game host: rules={SimulationInfo.RulesVersion} tick={view.Tick} "
            + $"width={view.WidthCells} height={view.HeightCells} paused={Host.IsPaused} "
            + $"founding={view.Founding?.Event.Kind ?? "no-attempt"}");
    }

    public override void _Process(double delta)
    {
        // The frame after a save or load includes the time it took, which is not time the player let pass.
        Host.AdvanceFrame(TimeSpan.FromSeconds(_discardElapsed ? 0 : delta));
        _discardElapsed = false;
    }

    private void Show(WorldSimulation simulation)
    {
        Host = new WorldHost(simulation);
        _map.Attach(Host);
        _discardElapsed = true;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_slot.Path)!);
            Host.Save(_slot);
            _map.ShowNotice($"Saved. {CellReadout.Clock(Host.Current.Tick)}");
        }
        catch (Exception error) when (error is SaveException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            _map.ShowFailure($"Could not save. {Explain(error)}");
        }

        _discardElapsed = true;
    }

    private void Load(Func<WorldSimulation> resume, string done)
    {
        try
        {
            Show(resume());
            _map.ShowNotice($"{done}. {CellReadout.Clock(Host.Current.Tick)}");
        }
        catch (SaveException error)
        {
            _map.ShowFailure($"Could not load. {Explain(error)}", _slot.BackupTick());
            _discardElapsed = true;
        }
    }

    private static string Explain(Exception error) => error is SaveException refused
        ? $"{refused.Message}\n{SaveErrors.ActionFor(refused.Code)}"
        : error is InvalidOperationException ? error.Message
        : $"{SaveErrors.Io}: {error.Message}\n{SaveErrors.ActionFor(SaveErrors.Io)}";
}
