using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Loads a save made by the headless runner through the real controls, inspects its largest river outlet, steps, saves
/// and tries damaged files. Needs a window. Takes <c>--load FILE</c> and <c>--out DIR</c>, and optionally
/// <c>--founders FILE</c> with the runner's founders start to compare with a new game. Leaves
/// <c>from-godot.society</c> there for the runner to compare. Exits with 1 on a failure.
/// </summary>
public partial class SaveCheck : Node
{
    private Main _main = null!;
    private MapView _map = null!;
    private string _output = null!;
    private int _failures;

    private MapCanvas Canvas => _map.Canvas;

    private IWorldView View => _main.Host.Current;

    private string Notice => _map.GetNode<Label>("%NoticeText").Text;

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

        GD.Print(_failures == 0 ? "Save check passed." : $"Save check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The save check needs a window. Run without --headless.");
        }

        string source = Option("--load") ?? throw new ArgumentException("Pass --load FILE with a save from the runner.");
        _output = Directory.CreateDirectory(Option("--out") ?? throw new ArgumentException("Pass --out DIR.")).FullName;
        string slot = Path.Combine(_output, "from-godot.society");
        File.Delete(slot);
        File.Delete(slot + ".bak");

        GetWindow().Size = new Vector2I(1600, 1000);
        _main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        _main.SavePath = slot;
        AddChild(_main);
        _map = _main.GetNode<MapView>("MapView");
        await Frames(3);

        StateDigests defaults = _main.Host.Digest();
        Expect("a new game is founders on the runner's default region, paused", (512, 512, 0UL, true, true),
            (View.WidthCells, View.HeightCells, View.Tick, View.Founding is not null, _main.Host.IsPaused));
        GD.Print($"new game root={defaults.Root}");
        if (Option("--founders") is { } founders)
        {
            StateDigests runner = CanonicalState.Digest(new SaveSlot(founders).Read());
            Expect("a new game is the runner's founders start", (0UL, runner.Root), (runner.Tick, defaults.Root));
        }

        byte[] first = (await Capture("new-game")).GetData();

        await Click("%Load");
        Expect("no save yet", true, Notice.Contains(SaveErrors.Io));
        Expect("a failed load keeps the world", defaults.Root, _main.Host.Digest().Root);

        // Both worlds are at terrain revision 0, so only the replaced host tells the map to redraw.
        File.Copy(source, slot);
        Canvas.ZoomAt(Canvas.Size / 2, 4);
        await Click("%Load");
        StateDigests loaded = _main.Host.Digest();
        GD.Print($"loaded tick={loaded.Tick} root={loaded.Root}");
        Expect("equal terrain revisions", 0UL, View.TerrainRevision);
        Expect("another world", true, loaded.Root != defaults.Root);
        Expect("paused, fitted and nothing selected", (true, Canvas.Camera!.FitPixelsPerCell, null, null, null, null),
            (_main.Host.IsPaused, Canvas.Camera.PixelsPerCell, Canvas.Selected, Canvas.SelectedPerson, Canvas.SelectedCamp, Canvas.SelectedHousehold));
        Expect("the picture changed", false, (await Capture("loaded")).GetData().AsSpan().SequenceEqual(first));

        await InspectOutlet();
        await SaveWhileRunning(slot);
        await RefuseDamagedSave(slot);
    }

    private async Task InspectOutlet()
    {
        RiverSegment outlet = View.Rivers.Where(river => EndsAtSeaOrEdge(river)).MaxBy(river => river.MeanFlowLps);
        int column = (int)(outlet.X1Cm / WorldScale.CmPerCell);
        int row = (int)(outlet.Y1Cm / WorldScale.CmPerCell);
        Canvas.ZoomAt(Canvas.Size / 2, 24 / Canvas.Camera!.PixelsPerCell);
        (double x, double y) = Canvas.Camera.CellToScreen(column + 0.5, row + 0.5);
        Canvas.PanBy(Canvas.Size / 2 - new Vector2((float)x, (float)y));
        (x, y) = Canvas.Camera.CellToScreen(column + 0.5, row + 0.5);
        await Click(Canvas.GlobalPosition + new Vector2((float)x, (float)y));
        Expect("the outlet is selected", (column, row), Canvas.Selected);
        GD.Print($"outlet={column},{row} river={outlet} inspector: "
            + _map.GetNode<Label>("%Values").Text.Replace("\n", " | "));
        View.TrySite(column, row, out SiteStockView? site);
        string stock = FormattableString.Invariant($"{site!.Now.FishGrams / 1_000m:0.###} of {site.Full.FishGrams / 1_000m:0.###} kg");
        Expect("its fish are shown if it has any", site.Full.FishGrams > 0,
            _map.GetNode<Label>("%Names").Text.Split('\n').Zip(_map.GetNode<Label>("%Values").Text.Split('\n')).Contains(("Fish", stock)));
        await Capture("outlet");
    }

    private async Task SaveWhileRunning(string slot)
    {
        _main.Host.TryStep();
        _main.Host.SetPaused(false);
        double zoom = Canvas.Camera!.PixelsPerCell;
        (int, int)? selected = Canvas.Selected;
        ulong tick = View.Tick;
        await Click("%Save");
        Expect("saving keeps the tick, pace and camera", (tick, false, zoom, selected),
            (View.Tick, _main.Host.IsPaused, Canvas.Camera.PixelsPerCell, Canvas.Selected));
        _main.Host.SetPaused(true);
        Expect("the saved tick is shown", true, Notice.Contains($"(tick {tick})"));
        await Capture("saved");
        StateDigests now = _main.Host.Digest();
        Expect("the file holds the shown world", now.Root, CanonicalState.Digest(new SaveSlot(slot).Read()).Root);
        GD.Print($"saved tick={now.Tick} root={now.Root}");
    }

    private async Task RefuseDamagedSave(string slot)
    {
        byte[] good = File.ReadAllBytes(slot);
        ulong backup = new SaveSlot(slot).BackupTick()!.Value;
        File.WriteAllBytes(slot, good[..^1]);
        StateDigests before = _main.Host.Digest();
        IWorldHost host = _main.Host;
        _main.Host.SetPaused(false);
        double zoom = Canvas.Camera!.PixelsPerCell;

        await Click("%Load");
        Expect("a refused load changes nothing", (host, false, zoom, before.Root),
            ((IWorldHost)_main.Host, _main.Host.IsPaused, Canvas.Camera.PixelsPerCell, _main.Host.Digest().Root));
        Expect("the failure is named", true, Notice.Contains(SaveErrors.CorruptSave));
        Expect("the backup is offered with its tick", (true, $"Load backup from tick {backup}"),
            (_map.GetNode<Button>("%LoadBackup").Visible, _map.GetNode<Button>("%LoadBackup").Text));
        await Capture("refused");

        byte[] wrongDigest = [.. good];
        wrongDigest[28] ^= 1;
        File.WriteAllBytes(slot, wrongDigest);
        await Click("%Load");
        await Capture("refused-digest");
        Expect("a long message stays clear of the buttons", true, _map.GetNode<Label>("%NoticeText").GetGlobalRect().End.X
            <= _map.GetNode<Button>("%LoadBackup").GetGlobalRect().Position.X);

        // Sound files that wait on a command this game does not have: first as the backup, then as the save.
        var other = WorldFixtures.CreateTinyWorld();
        other.TryEnqueue(new PendingCommand(9, 1, "unknown-command", default));
        string unplayable = Path.Combine(_output, "unplayable.society");
        new SaveSlot(unplayable).Write(other);
        byte[] playable = File.ReadAllBytes(slot + ".bak");
        File.Copy(unplayable, slot + ".bak", true);
        await Click("%Load");
        Expect("an unplayable backup is not offered", false, _map.GetNode<Button>("%LoadBackup").Visible);
        File.WriteAllBytes(slot + ".bak", playable);
        File.Copy(unplayable, slot, true);
        await Click("%Load");
        Expect("an unplayable save changes nothing", ((IWorldHost)host, before.Root), (_main.Host, _main.Host.Digest().Root));
        Expect("its command is named", true, Notice.Contains("unknown-command"));

        await Click("%LoadBackup");
        Expect("the backup is loaded, paused", (backup, true), (View.Tick, _main.Host.IsPaused));
        File.WriteAllBytes(slot, good);
    }

    private bool EndsAtSeaOrEdge(RiverSegment river) =>
        !View.TryCellAtCm(river.X2Cm, river.Y2Cm, out int column, out int row)
        || river.X2Cm % WorldScale.CmPerCell == 0 || river.Y2Cm % WorldScale.CmPerCell == 0
        || (View.TryCell(column, row, out CellView cell) && cell.BiomeKey == Biomes.Sea);

    private void Expect<T>(string name, T expected, T actual)
    {
        bool passed = Equals(expected, actual);
        _failures += passed ? 0 : 1;
        GD.Print(passed ? $"ok    {name}" : $"FAIL  {name}: expected {expected}, got {actual}");
    }

    private async Task<Image> Capture(string name)
    {
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Image image = GetViewport().GetTexture().GetImage();
        Expect($"save {name}.png", Error.Ok, image.SavePng(Path.Combine(_output, $"{name}.png")));
        return image;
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
