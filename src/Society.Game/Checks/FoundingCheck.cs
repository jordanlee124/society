using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Shows a founded camp, a failed attempt and a plain world in the main scene, and steps, saves and loads them through
/// the real controls. Needs a window. Takes <c>--out DIR</c> for the captures. Exits with 1 on a failure.
/// </summary>
public partial class FoundingCheck : Node
{
    private Main _main = null!;
    private MapView _map = null!;
    private string _output = null!;
    private string _slot = null!;
    private int _failures;

    private IWorldView View => _main.Host.Current;

    private Control Section => _map.GetNode<Control>("%Settlement");

    private string Notice => _map.GetNode<Label>("%NoticeText").Text;

    /// <summary>Every line of the section as a player reads it, with each label beside its value.</summary>
    private string Panel => !Section.IsVisibleInTree() ? "" : string.Join('\n',
        Text("%FoundingOutcome"), Rows("%FoundingNames", "%FoundingValues"),
        Text("%EvidenceTitle"), Rows("%EvidenceNames", "%EvidenceValues"));

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception);
            _failures++;
        }

        GD.Print(_failures == 0 ? "Founding check passed." : $"Founding check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The founding check needs a window. Run without --headless.");
        }

        _output = Directory.CreateDirectory(Option("--out") ?? throw new ArgumentException("Pass --out DIR.")).FullName;
        _slot = Path.Combine(_output, "founding-check.society");
        GetWindow().Size = new Vector2I(1600, 1000);

        await Open(WorldFixtures.CreateTinyWorld());
        Expect("a plain world has no attempt and no section", (true, ""), (View.Founding is null, Panel));
        Vector2 mapSize = _map.Canvas.Size;
        await Capture("plain");

        await Open(WorldState.CreateFounders(0, AllSea(), null));
        await CheckFailed(mapSize);
        byte[] failedSave = File.ReadAllBytes(_slot);

        var settings = new TerrainSettings();
        await Open(WorldState.CreateFounders(16, TerrainGenerator.Generate(16, 512, 512, settings), settings));
        await CheckFounded(mapSize);

        // Loading another world into the same scene must replace the section.
        File.WriteAllBytes(_slot, failedSave);
        await Click("%Load");
        Expect("another world replaces the section", true, Panel.StartsWith("The founders found no viable site."));
        new SaveSlot(_slot).Write(WorldFixtures.CreateTinyWorld());
        await Click("%Load");
        Expect("a loaded plain world has no section", (true, ""), (View.Founding is null, Panel));
    }

    private async Task CheckFailed(Vector2 mapSize)
    {
        const string Expected =
            """
            The founders found no viable site. No camp was made.
            People: 0
            Cells ruled out
            Sea or lake: 64
            Unsuitable ground: 0
            Already occupied: 0
            No lasting water nearby: 0
            No wood within reach: 0
            """;
        Expect("a failure starts paused at tick 0", (0UL, true), (View.Tick, _main.Host.IsPaused));
        Expect("a failure has no inhabitants, households or camp", (0, 0, 0),
            (View.Founding!.People.Count, View.Founding.Households.Count, View.Founding.Settlements.Count));
        Expect("the failure is explained", Expected.ReplaceLineEndings("\n"), Panel);
        Expect("the section leaves the map its size", mapSize, _map.Canvas.Size);
        await Capture("failed");
        Expect("a failure has no marker", 0, View.CampsIn(BoundsCm.OfCells(0, 0, View.WidthCells, View.HeightCells)).Count);
        await CheckStepSaveAndLoad("the failure");
    }

    private async Task CheckFounded(Vector2 mapSize)
    {
        FoundingView founding = View.Founding!;
        GD.Print($"founded root={_main.Host.Digest().Root}");
        Expect("a camp starts paused at tick 0", (0UL, true), (View.Tick, _main.Host.IsPaused));
        Expect("people and households", (48, 12), (founding.People.Count, founding.Households.Count));
        string[] lines = Panel.Split('\n');
        foreach (string line in new[]
        {
            "The founders made camp in year 1, month 1, day 1.", "Camp cell: 198, 479", "People: 48", "Households: 12",
            "Grain: 1728 kg", "Firewood: 288 kg", "Tools: 12", "Why this site", "Overall score: 84.2192%",
            "Distance to wood: 200 m",
        })
        {
            Expect($"the section says \"{line}\"", true, lines.Contains(line));
        }

        FoundingCandidate second = ((FoundingFacts)founding.Event.Facts!).RunnerUp!;
        Expect("the runner-up is named", true, lines.Contains($"Runner-up cell: {second.Column}, {second.Row}"));
        Expect("the section leaves the map its size", mapSize, _map.Canvas.Size);
        await Capture("founded");

        _map.Canvas.ZoomAt(_map.Canvas.Size / 2, 8);
        await Click(_map.Canvas.GetGlobalRect().GetCenter());
        Expect("a selected cell leaves the map its size", (true, mapSize),
            (_map.Canvas.Selected is not null, _map.Canvas.Size));
        await CheckStepSaveAndLoad("the camp");
    }

    /// <summary>Steps, saves, steps on and loads, which must bring back the saved digest and an unchanged section.</summary>
    private async Task CheckStepSaveAndLoad(string name)
    {
        string panel = Panel;
        await Click("%Step");
        Expect($"a step keeps {name}", (1UL, panel), (View.Tick, Panel));
        await Click("%Save");
        Expect($"{name} is saved", true, Notice.StartsWith("Saved.") && File.Exists(_slot));
        string saved = _main.Host.Digest().Root;
        await Click("%Step");
        Expect("the world moved on", (2UL, true), (View.Tick, _main.Host.Digest().Root != saved));
        WorldHost old = _main.Host;
        await Click("%Load");
        Expect($"loading restores {name}, paused", (false, 1UL, true, saved, panel),
            (ReferenceEquals(old, _main.Host), View.Tick, _main.Host.IsPaused, _main.Host.Digest().Root, Panel));
    }

    private async Task Open(WorldState world)
    {
        if (_main is not null)
        {
            _main.QueueFree();
            await Frames(2);
        }

        File.Delete(_slot);
        File.Delete(_slot + ".bak");
        _main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        _main.StartingWorld = world;
        _main.SavePath = _slot;
        AddChild(_main);
        _map = _main.GetNode<MapView>("MapView");
        await Frames(3);
    }

    private static TerrainMap AllSea() => TerrainMap.Create(
        8, 8, Enumerable.Repeat(new CellView(-1_000, 120, 800, 0, Biomes.Sea, true), 64));

    private string Text(string label) => _map.GetNode<Label>(label).Text;

    private string Rows(string names, string values) => string.Join('\n',
        Text(names).Split('\n').Zip(Text(values).Split('\n'), (name, value) => $"{name}: {value}"));

    private void Expect<T>(string name, T expected, T actual)
    {
        bool passed = Equals(expected, actual);
        _failures += passed ? 0 : 1;
        GD.Print(passed ? $"ok    {name}" : $"FAIL  {name}: expected {expected}, got {actual}");
    }

    private async Task Capture(string name)
    {
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Image image = GetViewport().GetTexture().GetImage();
        Expect($"save {name}.png", Error.Ok, image.SavePng(Path.Combine(_output, $"{name}.png")));
    }

    private Task Click(string button) => Click(_map.GetNode<Control>(button).GetGlobalRect().GetCenter());

    private async Task Click(Vector2 position)
    {
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton
            {
                Position = position, GlobalPosition = position, ButtonIndex = MouseButton.Left, Pressed = pressed,
            });
        }

        await Frames(2);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static string? Option(string name)
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }
}
