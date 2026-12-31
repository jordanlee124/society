using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Drives the real main scene with input events and compares rendered pixels with the world view.
/// Needs a window. Saves captures to the folder after <c>--out</c> and exits with 1 on a failure.
/// </summary>
public partial class MapCheck : Node
{
    private Main _main = null!;
    private MapView _map = null!;
    private string? _output;
    private int _failures;

    private MapCanvas Canvas => _map.Canvas;

    private IWorldView View => _main.Host.Current;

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

        GD.Print(_failures == 0 ? "Map check passed." : $"Map check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The map check needs a window. Run without --headless.");
        }

        string[] arguments = OS.GetCmdlineUserArgs();
        int option = Array.IndexOf(arguments, "--out");
        if (option >= 0 && option + 1 < arguments.Length)
        {
            _output = Directory.CreateDirectory(arguments[option + 1]).FullName;
        }

        _main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        _main.StartingWorld = WorldFixtures.CreateTinyWorld();
        AddChild(_main);
        _map = _main.GetNode<MapView>("MapView");
        await Frames(3);
        GD.Print($"godot={Engine.GetVersionInfo()["string"]} renderer={RenderingServer.GetVideoAdapterName()} "
            + $"window={GetWindow().Size} tick={View.Tick}");

        await CheckFixture("fit");
        await CheckSelection();
        await CheckCamera();
        await CheckTime();
        await CheckResizeAndScale();
        await CheckReplacement();
    }

    private async Task CheckFixture(string name)
    {
        using Image image = await Capture(name);
        for (int row = 0; row < View.HeightCells; row++)
        {
            for (int column = 0; column < View.WidthCells; column++)
            {
                View.TryCell(column, row, out CellView cell);
                Expect($"{name}: colour of cell {column},{row}", Hex(TerrainPalette.RgbOf(cell.BiomeKey)),
                    PixelAt(image, column + 0.25, row + 0.75));
            }
        }

        // The river runs along the top row between cell centres, and nowhere else.
        string river = PixelAt(image, 0.75, 0.5);
        Expect($"{name}: river continues into the lake", river, PixelAt(image, 1.25, 0.5));
        Expect($"{name}: river differs from grass", true, river != Hex(TerrainPalette.RgbOf(Biomes.Grass)));
        Expect($"{name}: no river west of its source", Hex(TerrainPalette.RgbOf(Biomes.Grass)), PixelAt(image, 0.25, 0.5));
        Expect($"{name}: no river in the lower row", Hex(TerrainPalette.RgbOf(Biomes.Forest)), PixelAt(image, 0.75, 1.5));
    }

    private async Task CheckSelection()
    {
        Vector2 topLeft = ScreenOf(0, 0);
        Vector2 bottomRight = ScreenOf(2, 2);
        foreach ((int column, int row) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
        {
            // Two pixels inside each outer corner of the world.
            await Click(new Vector2(
                column == 0 ? topLeft.X + 2 : bottomRight.X - 2, row == 0 ? topLeft.Y + 2 : bottomRight.Y - 2));
            Expect($"corner click {column},{row}", (column, row), Canvas.Selected);
            Expect($"inspector {column},{row}",
                string.Join('\n', CellReadout.Describe(View, column, row)!.Select(item => item.Value)),
                _map.GetNode<Label>("%Values").Text);
            GD.Print($"inspector: {_map.GetNode<Label>("%Values").Text.Replace("\n", " | ")}");
        }

        await Click(new Vector2(topLeft.X - 10, topLeft.Y + 50));
        Expect("margin click keeps the selection", (1, 1), Canvas.Selected);
        (await Capture("selected")).Dispose();
        await Tap(Key.Escape);
        Expect("Escape clears the selection", null, Canvas.Selected);
    }

    private async Task CheckCamera()
    {
        Vector2 cursor = ScreenOf(0.8, 0.7);
        for (int i = 0; i < 3; i++)
        {
            await Button(cursor, MouseButton.WheelUp);
        }

        // Until the world is larger than the viewport, centring it takes priority over the cursor.
        Expect("world exceeds the viewport", true, Canvas.Camera!.PixelsPerCell * 2 > Canvas.Size.X);
        (long X, long Y) before = CmAt(cursor);
        for (int i = 0; i < 9; i++)
        {
            await Button(cursor, MouseButton.WheelUp);
        }

        (long X, long Y) after = CmAt(cursor);
        Expect("maximum zoom", 800.0, Canvas.Camera!.PixelsPerCell);
        Expect("zoom stays under the cursor", true, Math.Abs(after.X - before.X) <= 1 && Math.Abs(after.Y - before.Y) <= 1);
        await CheckRiverAt("close");
        await Click(cursor);
        Expect("click at close zoom", (0, 0), Canvas.Selected);

        await Drag(cursor, new Vector2(-300, -200));
        (long X, long Y) dragged = CmAt(cursor + new Vector2(-300, -200));
        Expect("drag moves the world with the pointer", true,
            Math.Abs(dragged.X - after.X) <= 1 && Math.Abs(dragged.Y - after.Y) <= 1);
        Expect("drag does not select", (0, 0), Canvas.Selected);
        await Click(ScreenOf(1.1, 1.1));
        Expect("click after a drag", (1, 1), Canvas.Selected);
        (await Capture("close-panned")).Dispose();

        double x = Canvas.Camera.CellToScreen(0, 0).X;
        await Press(Key.Left, true);
        await Frames(5);
        await Press(Key.Left, false);
        Expect("the left key moves the view left", true, Canvas.Camera.CellToScreen(0, 0).X > x);

        for (int i = 0; i < 12; i++)
        {
            await Button(cursor, MouseButton.WheelDown);
        }

        Expect("minimum zoom fits", Canvas.Camera.FitPixelsPerCell, Canvas.Camera.PixelsPerCell);
        Expect("camera leaves the tick alone", 0UL, View.Tick);
    }

    private async Task CheckRiverAt(string name)
    {
        using Image image = await Capture(name);
        Expect($"{name}: river in the grass cell", true,
            PixelAt(image, 0.75, 0.5) != Hex(TerrainPalette.RgbOf(Biomes.Grass)));
        Expect($"{name}: grass below it", Hex(TerrainPalette.RgbOf(Biomes.Grass)), PixelAt(image, 0.75, 0.6));
    }

    private async Task CheckTime()
    {
        var pause = _map.GetNode<Button>("%Pause");
        var step = _map.GetNode<Button>("%Step");
        await Seconds(1.2);
        Expect("a new world stays paused", (true, 0UL), (_main.Host.IsPaused, View.Tick));

        IWorldView retained = View;
        await Click(Centre(step));
        await Tap(Key.Period);
        Expect("two steps", (true, 2UL), (_main.Host.IsPaused, View.Tick));
        Expect("an earlier view keeps its tick", 0UL, retained.Tick);
        Expect("clock", CellReadout.Clock(2), _map.GetNode<Label>("%Clock").Text);
        Expect("inspector follows the tick", "2", _map.GetNode<Label>("%Values").Text.Split('\n')[1]);

        await Click(Centre(pause));
        await Frames(2);
        Expect("resumed", (false, true), (_main.Host.IsPaused, step.Disabled));
        await Tap(Key.Period);
        Expect("no stepping while running", 2UL, View.Tick);
        await Seconds(3.3);
        Expect("one hour per second", true, View.Tick is >= 4 and <= 6);
        (await Capture("running")).Dispose();
        await Tap(Key.Space);
        ulong paused = View.Tick;
        await Seconds(1.2);
        Expect("paused by key", (true, paused), (_main.Host.IsPaused, View.Tick));
    }

    private async Task CheckResizeAndScale()
    {
        Window window = GetWindow();
        Vector2I original = window.Size;
        window.Size = new Vector2I(800, 720);
        await Seconds(0.3);
        await CheckFixture("resized");
        await Click(ScreenOf(1.9, 0.1));
        Expect("click after a resize", (1, 0), Canvas.Selected);

        window.Size = new Vector2I(1600, 1000);
        window.ContentScaleFactor = 2;
        await Seconds(0.3);
        await CheckFixture("scaled");
        await Click(ScreenOf(0.1, 1.9));
        Expect("click at double display scale", (0, 1), Canvas.Selected);
        window.ContentScaleFactor = 1;
        window.Size = original;
        await Seconds(0.3);
    }

    private async Task CheckReplacement()
    {
        // This world floods its first cell on the first step, which must reach the picture.
        var cell = new CellView(100, 150, 800, 500_000, Biomes.Desert, false);
        var terrain = TerrainMap.Create(5, 2, Enumerable.Repeat(cell, 10));
        var host = new WorldHost(new WorldSimulation(new WorldState(0, terrain), [new Flood()]));
        _map.Attach(host);
        await Frames(2);
        Expect("replacement clears the selection", null, Canvas.Selected);
        Expect("replacement fits", Canvas.Camera!.FitPixelsPerCell, Canvas.Camera.PixelsPerCell);
        using (Image before = await Capture("replaced"))
        {
            Expect("replacement is drawn", Hex(TerrainPalette.RgbOf(Biomes.Desert)), PixelAt(before, 0.25, 0.75));
        }

        await Tap(Key.Period);
        using Image after = await Capture("flooded");
        Expect("new terrain revision is drawn", Hex(TerrainPalette.RgbOf(Biomes.Sea)), PixelAt(after, 0.25, 0.75));
        Expect("other cells are unchanged", Hex(TerrainPalette.RgbOf(Biomes.Desert)), PixelAt(after, 1.25, 0.75));
    }

    private void Expect<T>(string name, T expected, T actual)
    {
        bool passed = Equals(expected, actual);
        _failures += passed ? 0 : 1;
        GD.Print(passed ? $"ok    {name}" : $"FAIL  {name}: expected {expected}, got {actual}");
    }

    // Positions below are in logical window coordinates, as pointer events are.
    private Vector2 ScreenOf(double cellX, double cellY)
    {
        (double x, double y) = Canvas.Camera!.CellToScreen(cellX, cellY);
        return Canvas.GlobalPosition + new Vector2((float)x, (float)y);
    }

    private (long X, long Y) CmAt(Vector2 position)
    {
        Vector2 local = position - Canvas.GlobalPosition;
        return Canvas.Camera!.ScreenToCm(local.X, local.Y);
    }

    private string PixelAt(Image image, double cellX, double cellY)
    {
        Vector2 position = ScreenOf(cellX, cellY) * GetWindow().ContentScaleFactor;
        return image.GetPixel((int)position.X, (int)position.Y).ToHtml(false);
    }

    private static string Hex(int rgb) => rgb.ToString("x6");

    private static Vector2 Centre(Control control) => control.GetGlobalRect().GetCenter();

    private async Task<Image> Capture(string name)
    {
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Image image = GetViewport().GetTexture().GetImage();
        if (_output is not null)
        {
            Error error = image.SavePng(Path.Combine(_output, $"{name}.png"));
            Expect($"save {name}.png", Error.Ok, error);
        }

        return image;
    }

    private async Task Click(Vector2 position) => await Button(position, MouseButton.Left);

    private async Task Button(Vector2 position, MouseButton button)
    {
        Send(new InputEventMouseMotion { Position = position });
        Send(new InputEventMouseButton { Position = position, ButtonIndex = button, Pressed = true, Factor = 1 });
        Send(new InputEventMouseButton { Position = position, ButtonIndex = button, Pressed = false, Factor = 1 });
        await Frames(2);
    }

    private async Task Drag(Vector2 start, Vector2 distance)
    {
        Send(new InputEventMouseButton { Position = start, ButtonIndex = MouseButton.Left, Pressed = true });
        for (int i = 1; i <= 10; i++)
        {
            Send(new InputEventMouseMotion
            {
                Position = start + distance * i / 10,
                Relative = distance / 10,
                ButtonMask = MouseButtonMask.Left,
            });
        }

        Send(new InputEventMouseButton { Position = start + distance, ButtonIndex = MouseButton.Left, Pressed = false });
        await Frames(2);
    }

    private async Task Tap(Key key)
    {
        await Press(key, true);
        await Press(key, false);
    }

    private async Task Press(Key key, bool pressed)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
        await Frames(2);
    }

    /// <summary>Sends a pointer event in physical pixels, so that Godot applies the display scale itself.</summary>
    private void Send(InputEventMouse pointer)
    {
        float scale = GetWindow().ContentScaleFactor;
        pointer.Position *= scale;
        pointer.GlobalPosition = pointer.Position;
        if (pointer is InputEventMouseMotion motion)
        {
            motion.Relative *= scale;
        }

        Input.ParseInputEvent(pointer);
        Input.FlushBufferedEvents();
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task Seconds(double seconds) =>
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private sealed class Flood : ISimulationSystem
    {
        public StepPhase Phase => StepPhase.Commit;

        public int Order => 0;

        public string Key => "map-check-flood";

        public void Run(StepContext context) => context.ReplaceTerrain(
            context.Terrain.WithCell(0, 0, new CellView(0, 150, 800, 0, Biomes.Sea, true)));
    }
}
