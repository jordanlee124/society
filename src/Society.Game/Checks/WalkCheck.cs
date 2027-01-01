using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Follows the day's walkers in the main scene: a watched walk with its replay, the way back, the first path that forms
/// by itself, and a save in the middle of an edge. Needs a window. Takes <c>--out DIR</c> and <c>--seed N</c>, 7 by
/// default, whose documented ticks are checked too. Exits with 1 on a failure.
/// </summary>
public partial class WalkCheck : Node
{
    private const ulong ReferenceSeed = 7;
    private const ulong MaxPathTicks = 24 * 60;

    private Main _main = null!;
    private MapView _map = null!;
    private string _output = null!;
    private string _slot = null!;
    private ulong _seed;
    private int _failures;

    private WorldHost Host => _main.Host;

    private IWorldView View => _main.Host.Current;

    private MapCanvas Canvas => _map.Canvas;

    private BoundsCm Everywhere => BoundsCm.OfCells(0, 0, View.WidthCells, View.HeightCells);

    private string Panel => string.Join('\n',
        Text("%SelectionTitle"), Text("%Hint"), Rows("%Names", "%Values"), Text("%WatchNote"));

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

        Engine.TimeScale = 1;
        GD.Print(_failures == 0 ? "Walk check passed." : $"Walk check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The walk check needs a window. Run without --headless.");
        }

        _output = Directory.CreateDirectory(Option("--out") ?? throw new ArgumentException("Pass --out DIR.")).FullName;
        _slot = Path.Combine(_output, "walk-check.society");
        _seed = ulong.Parse(Option("--seed") ?? "7", CultureInfo.InvariantCulture);
        GetWindow().Size = new Vector2I(1600, 1000);
        GD.Print($"godot={Engine.GetVersionInfo()["string"]} renderer={RenderingServer.GetVideoAdapterName()} "
            + $"window={GetWindow().Size} seed={_seed}");

        var settings = new TerrainSettings();
        await Open(WorldState.CreateFounders(_seed, TerrainGenerator.Generate(_seed, 512, 512, settings), settings));
        Vector2 mapSize = Canvas.Size;
        await CheckCamp(mapSize);
        await CheckWatch(mapSize);
        await CheckReturn();
        await CheckFirstPath();
        await CheckBothWalkers();
        await CheckMidEdge();
    }

    private async Task CheckCamp(Vector2 mapSize)
    {
        CampRow camp = View.CampsIn(Everywhere).Single();
        Expect("a new camp starts paused and fitted", (0UL, true, false), (View.Tick, Host.IsPaused, Canvas.Camera!.IsLocal));
        Expect("the fitted map shows no people", null, Canvas.FigureCentre(1));
        await Capture("01-camp-fit");

        await ClickMap(ScreenOf(camp));
        Expect("a click on the marker selects the camp", (camp.Id, null), (Canvas.SelectedCamp, Canvas.Selected));
        Expect("the camp panel leaves the map its size", mapSize, Canvas.Size);
        Expect("the camp panel has the residents", true, Panel.Contains($"Residents: {camp.Residents}"));
        int reads = Canvas.SceneReads;
        await Frames(20);
        Expect("frames alone read nothing from the view", reads, Canvas.SceneReads);

        Canvas.ShowWalk([], new PointCm(camp.XCm, camp.YCm));
        await Frames(2);
        Expect("the camera moves to local zoom", true, Canvas.Camera.IsLocal);
        await Capture("02-camp-local");
        await ClickMap(Canvas.FigureCentre(1)!.Value);
        Expect("a click on the group selects its lowest ID, before the camp", (1UL, null), (Canvas.SelectedPerson, Canvas.SelectedCamp));
        Expect("the person panel leaves the map its size", mapSize, Canvas.Size);

        (long x, long y) = Canvas.Camera.ScreenToCm(6, 6);
        View.TryCellAtCm(x, y, out int column, out int row);
        await ClickMap(new Vector2(6, 6));
        Expect("terrain is picked where nobody stands", ((int, int)?)(column, row), Canvas.Selected);
        await ClickMap(Canvas.FigureCentre(1)!.Value);
    }

    /// <summary>Arms a watch for person 1 at tick 6 and lets the main scene run into it.</summary>
    private async Task CheckWatch(Vector2 mapSize)
    {
        while (View.Tick < 6)
        {
            await Click("%Step");
        }

        await Click("%Watch");
        Expect("the watch is armed for the selected person", (ulong?)1, Host.Watching);
        await Click("%Watch");
        Expect("the same button cancels it", null, Host.Watching);
        await Click("%Watch");
        await RunToStop();
        if (_seed == ReferenceSeed)
        {
            Expect("the host paused at the documented tick", 8UL, View.Tick);
        }

        Expect("the walker is selected at local zoom, and the map kept its size", (1UL, true, mapSize),
            (Canvas.SelectedPerson, Canvas.Camera!.IsLocal, Canvas.Size));
        Vector2 committed = Canvas.FigureCentre(1)!.Value;
        await Capture("03-arrived");

        // The first bend of the recorded walk, or its middle if it is straight.
        WalkReplay replay = await ReplayTo(Corner(Host.Stop!.Walk));
        WalkSample middle = replay.Position;
        GD.Print($"replay second={replay.Second:0.0} position={middle.XCm:0},{middle.YCm:0}");
        Expect("the replay shows the walker away from the committed position", true,
            Canvas.FigureCentre(1)!.Value.DistanceTo(committed) > 8);
        Expect("the replay is labelled", (true, true), (_map.GetNode<Control>("%ReplayBanner").IsVisibleInTree(),
            Text("%ReplayText").EndsWith($"hour ending at tick {View.Tick}")));
        await Capture("04-replay-at-the-bend");
        await ReplayEnd(committed);
    }

    private async Task CheckReturn()
    {
        // The camp lists both walkers, and its list leads back to them.
        CampRow camp = View.CampsIn(Everywhere).Single();
        await ClickMap(ScreenOf(camp));
        var list = _map.GetNode<Control>("%Walkers");
        Expect("the camp says who was sent", (camp.Id, 2, true), (Canvas.SelectedCamp, list.GetChildCount(), Panel.Contains("sent today")));
        await Capture("05-camp-with-walkers");
        await ClickWindow(list.GetChild<Control>(0).GetGlobalRect().GetCenter());
        Expect("the list selects the walker", (1UL, null), (Canvas.SelectedPerson, Canvas.SelectedCamp));

        ulong tick = View.Tick;
        await Click("%Watch");
        await RunToStop();
        if (_seed == ReferenceSeed)
        {
            Expect("the way back is in the next hour", tick + 1, View.Tick);
        }

        Vector2 committed = Canvas.FigureCentre(1)!.Value;
        await ReplayTo(Corner(Host.Stop!.Walk));
        await Capture("06-replay-of-the-return");
        await Click("%Replay");
        Expect("the replay can be stopped", (null, true), (_map.Replay, Host.IsPaused));
        Expect("the selection is kept after the walker is home", (1UL, true),
            (Canvas.SelectedPerson, Canvas.FigureCentre(1)!.Value.IsEqualApprox(committed)));

        int reads = Canvas.SceneReads;
        Canvas.PanBy(new Vector2(0.4f, 0.4f));
        Canvas.PanBy(new Vector2(260, -140));
        await Frames(3);
        Expect("the selection is kept after a pan", (1UL, true),
            (Canvas.SelectedPerson, Canvas.FigureCentre(1)!.Value.DistanceTo(committed + new Vector2(260.4f, -139.6f)) < 1.5f));
        Expect("a pan reads the view once", reads + 1, Canvas.SceneReads);
        await Capture("07-home-after-a-pan");

        await ReplayTo(0.3);
        await Click("%Step");
        Expect("a step stops the replay", (null, tick + 2), (_map.Replay, View.Tick));
    }

    /// <summary>Ordinary days, one committed hour after another, until traffic alone has made a path.</summary>
    private async Task CheckFirstPath()
    {
        while (!View.WearIn(Everywhere).Any(wear => wear.IsPath) && View.Tick < MaxPathTicks)
        {
            Host.TryStep();
        }

        WearRow[] paths = [.. View.WearIn(Everywhere).Where(wear => wear.IsPath)];
        Expect("a path formed", true, paths.Length > 0);
        if (_seed == ReferenceSeed)
        {
            Expect("at the documented tick and wear", (106UL, 2, 12), (View.Tick, paths.Length, paths.Max(p => p.Passes)));
        }

        GD.Print("paths " + string.Join("; ", paths.Select(p => $"{p.From.XCm},{p.From.YCm}-{p.To.XCm},{p.To.YCm} passes={p.Passes}")));
        Canvas.ClearSelection();
        PointCm end = paths[0].To;
        foreach ((double scale, string name) in new[]
        {
            (12.0, "08-first-path-12px"), (48, "09-first-path-48px"), (200, "10-first-path-200px"), (110, "11-first-path"),
        })
        {
            Canvas.Camera!.LookAt((double)end.XCm / WorldScale.CmPerCell, (double)end.YCm / WorldScale.CmPerCell, scale);
            Canvas.PanBy(Vector2.Zero);
            await Capture(name);
        }

        await ClickMap(ScreenOf(end.XCm, end.YCm) - new Vector2(40, 40));
        View.TryCellAtCm(end.XCm, end.YCm, out int column, out int row);
        Expect("the cell inspector shows the path", (((int, int)?)(column, row), true), (Canvas.Selected, Panel.Contains("passes, path")));
        await Capture("12-worn-cell");
    }

    /// <summary>The next morning's two walkers in motion at once. Real time is slowed, the world is not touched.</summary>
    private async Task CheckBothWalkers()
    {
        while (View.Tick < 24 || View.Dispatch.WalkerIds.Length < 2 || !View.TryPerson(2, out PersonView? second)
            || second.Walk!.DepartTick != View.Tick)
        {
            Host.TryStep();
        }

        Canvas.ClearSelection();
        ulong departed = View.Tick;
        await Capture("13-second-departure");
        Engine.TimeScale = 0.05;
        await Click("%Pause");
        while (View.Tick == departed)
        {
            await Frames(1);
        }

        IReadOnlyList<WalkRow> walks = View.WalksThrough(Everywhere, 0, 10).Rows;
        Expect("both walk in the same hour", "1,2", string.Join(',', walks.Select(walk => walk.Id)));
        int out2 = WalkTrack.MovingPart(walks[1].Waypoints)!.Value.To;
        await Until(() => Second() > out2 * 0.3);
        Expect("the second is on the way while the first is still in the wood", (true, true),
            (Canvas.FigureCentre(1) is not null, Canvas.FigureCentre(2) is not null && Canvas.FigureCentre(1) != Canvas.FigureCentre(2)));
        await Capture("14-running-both-walkers");
        GD.Print($"running fraction second={Second():0}");
        int back1 = WalkTrack.MovingPart(walks[0].Waypoints)!.Value.From;
        await Until(() => Second() > back1 + out2 * 0.3);
        await Capture("15-running-first-returns");
        GD.Print($"running fraction second={Second():0}");
        await Click("%Pause");
        Engine.TimeScale = 1;
        Expect("still the same hour, now paused", (departed + 1, true), (View.Tick, Host.IsPaused));

        double Second() => _map.ShownFraction.GetValueOrDefault() * WalkTrack.SecondsPerTick;

        async Task Until(Func<bool> done)
        {
            while (!done() && View.Tick == departed + 1)
            {
                await Frames(1);
            }
        }
    }

    /// <summary>A camp far from its only wood has walkers between two centres at the end of an hour.</summary>
    private async Task CheckMidEdge()
    {
        await Open(WorldState.CreateFounders(1, FarWood(), null));
        Expect("the far wood has a camp", 1, View.CampsIn(Everywhere).Count);

        // Person 3 is a child, who is never sent, so that watch ends at the dispatch.
        Canvas.SelectPerson(3);
        await Frames(2);
        await Click("%Watch");
        while (View.Tick < 7)
        {
            Expect("the watch waits for the dispatch", (ulong?)3, Host.Watching);
            await Click("%Step");
        }

        Expect("the watch ends with a reason", (null, "The watch ended. Person 3 was not sent out today."),
            (Host.Watching, Text("%NoticeText")));
        PersonView? person = null;
        while (View.Tick < 24 && !(View.TryPerson(1, out person) && person.Activity is WalkStages.Outbound or WalkStages.Return
            && (person!.Person.XCm % 10_000, person.Person.YCm % 10_000) != (5_000, 5_000)))
        {
            Host.TryStep();
        }

        Expect("person 1 is between two centres", true, View.Tick < 24);
        Canvas.SelectPerson(1);
        Canvas.ShowWalk(person!.Walk!.Route, new PointCm(person.Person.XCm, person.Person.YCm));
        await Capture("16-mid-edge-before-saving");
        await Click("%Save");
        ulong tick = View.Tick;
        string saved = Host.Digest().Root;
        await Click("%Step");
        await Click("%Load");
        Expect("the saved hour is back, paused, fitted and with nothing selected", (tick, saved, true, false, null),
            (View.Tick, Host.Digest().Root, Host.IsPaused, Canvas.Camera!.IsLocal, Canvas.SelectedPerson));
        Expect("no walk or watch is invented", (0, null, null),
            (View.WalksThrough(Everywhere, 0, 10).Rows.Count, Host.Stop, _map.Replay));
        View.TryPerson(1, out PersonView? loaded);
        Canvas.SelectPerson(1);
        Canvas.ShowWalk(loaded!.Walk!.Route, new PointCm(loaded.Person.XCm, loaded.Person.YCm));
        await Frames(2);
        Vector2 at = Canvas.FigureCentre(1)!.Value;
        await Capture("17-mid-edge-loaded");
        Expect("the loaded walker stands at the saved position", (person.Person.XCm, person.Person.YCm, at),
            (loaded.Person.XCm, loaded.Person.YCm, Canvas.FigureCentre(1)!.Value));

        // The resumed trip starts from there.
        await Click("%Watch");
        await RunToStop();
        TimedWaypoint first = Host.Stop!.Walk.Waypoints[0];
        Expect("the resumed trip starts at the saved position", (loaded.Person.XCm, loaded.Person.YCm), (first.XCm, first.YCm));
        await ReplayTo(0.5);
        await Capture("18-resumed-trip");

        await ReplayTo(0.5);
        File.WriteAllBytes(_slot, File.ReadAllBytes(WriteTiny()));
        await Click("%Load");
        Expect("another world clears the replay, the selection and the camp", (null, null, 0, false),
            (_map.Replay, Canvas.SelectedPerson, View.CampsIn(Everywhere).Count, _map.GetNode<Control>("%ReplayBanner").Visible));
    }

    private string WriteTiny()
    {
        string file = Path.Combine(_output, "tiny.society");
        new SaveSlot(file).Write(WorldFixtures.CreateTinyWorld());
        return file;
    }

    /// <summary>Resumes, and waits for the main scene to run into the armed watch.</summary>
    private async Task RunToStop()
    {
        await Click("%Pause");
        for (ulong start = Time.GetTicksMsec(); Host.Stop is null && Time.GetTicksMsec() - start < 30_000;)
        {
            await Frames(1);
        }

        Expect("the watch paused the host", (true, true, null), (Host.Stop is not null, Host.IsPaused, Host.Watching));
        ulong tick = View.Tick;
        await Frames(30);
        Expect("no time passes after the stop", tick, View.Tick);
    }

    /// <summary>Starts the replay and waits until it has shown a part of the movement.</summary>
    private async Task<WalkReplay> ReplayTo(double part)
    {
        if (_map.Replay is null)
        {
            await Click("%Replay");
        }

        WalkReplay replay = _map.Replay ?? throw new InvalidOperationException("The replay did not start.");
        (int from, int to) = WalkTrack.MovingPart(replay.Stop.Walk.Waypoints)!.Value;
        while (_map.Replay == replay && replay.Second < from + (to - from) * part)
        {
            await Frames(1);
        }

        return replay;
    }

    private async Task ReplayEnd(Vector2 committed)
    {
        ulong tick = View.Tick;
        while (_map.Replay is not null)
        {
            await Frames(1);
        }

        await Frames(2);
        Expect("the replay ends at the committed position, still paused", (tick, true, true),
            (View.Tick, Host.IsPaused, Canvas.FigureCentre(1)!.Value.IsEqualApprox(committed)));
    }

    /// <summary>The part of the movement at which the first bend is reached, or a half without one.</summary>
    private static double Corner(WalkRow walk)
    {
        (int from, int to) = WalkTrack.MovingPart(walk.Waypoints)!.Value;
        int bend = walk.Waypoints.FirstOrDefault(w => w.Second > from && w.Second < to).Second;
        return bend == 0 ? 0.5 : (double)(bend - from) / (to - from);
    }

    /// <summary>Level ground by a lake in the west, rough hills, and one wood two kilometres away in the south-east.</summary>
    private static TerrainMap FarWood()
    {
        const int Width = 20;
        const int Height = 12;
        var cells = new List<CellView>();
        for (int row = 0; row < Height; row++)
        {
            for (int column = 0; column < Width; column++)
            {
                // Uneven enough that nobody can settle there, and slow to cross.
                int hill = 1_000 + ((column + row) % 2 == 0 ? 0 : 2_200);
                cells.Add(column == 0 ? new CellView(600, 120, 800, 0, Biomes.Lake, true)
                    : column <= 2 ? new CellView(1_000, 120, 800, 600_000, Biomes.Grass, false)
                    : new CellView(hill, 120, 800, 300_000,
                        column >= 15 && row >= 8 ? Biomes.Forest : column % 7 < 3 ? Biomes.Rock : Biomes.Grass, false));
            }
        }

        return TerrainMap.Create(Width, Height, cells);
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

    private Vector2 ScreenOf(CampRow camp) => ScreenOf(camp.XCm, camp.YCm);

    private Vector2 ScreenOf(long xCm, long yCm)
    {
        (double x, double y) = Canvas.Camera!.CmToScreen(xCm, yCm);
        return new Vector2((float)x, (float)y);
    }

    private string Text(string label) => _map.GetNode<Label>(label).Text;

    private string Rows(string names, string values) => string.Join('\n',
        Text(names).Split('\n').Zip(Text(values).Split('\n'), (name, value) => $"{name}: {value}"));

    private void Expect<T>(string name, T expected, T actual)
    {
        bool passed = Equals(expected, actual);
        _failures += passed ? 0 : 1;
        GD.Print(passed ? $"ok    {name}" : $"FAIL  {name}: expected {expected}, got {actual}");
    }

    /// <summary>Saves the picture, and prints what the runner's <c>--person</c> query says about the same tick.</summary>
    private async Task Capture(string name)
    {
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Image image = GetViewport().GetTexture().GetImage();
        Expect($"save {name}.png", Error.Ok, image.SavePng(Path.Combine(_output, $"{name}.png")));
        string people = string.Join(' ', new ulong[] { 1, 2 }.Select(id => View.TryPerson(id, out PersonView? person)
            ? $"person={id} activity={person.Activity} position={person.Person.XCm},{person.Person.YCm} used={person.Walk?.UsedSeconds ?? 0}"
            : $"person={id} absent"));
        GD.Print($"{name}: tick={View.Tick} pixelsPerCell={Canvas.Camera!.PixelsPerCell:0.##} {people} root={Host.Digest().Root}");
        GD.Print($"      panel: {Panel.Replace("\n", " | ")}");
    }

    private Task Click(string button) => ClickWindow(_map.GetNode<Control>(button).GetGlobalRect().GetCenter());

    private Task ClickMap(Vector2 position) => ClickWindow(Canvas.GlobalPosition + position);

    private async Task ClickWindow(Vector2 position)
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
