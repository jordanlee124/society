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
/// Compares what the window shows of stores, work, fields and shortages with the view, in the main scene. Needs a window.
/// Takes <c>--out DIR</c> and <c>--seed N</c>, 7 by default, or <c>--load FILE</c> with a save of the runner, since a crop
/// takes months. Scenes that the world does not have are listed as not seen. <c>--need sown,ripe,shortage</c> makes
/// missing ones a failure. Exits with 1 on a failure.
/// </summary>
public partial class SubsistenceCheck : Node
{
    /// <summary>How far to step for somebody at work. Anything slower belongs in a save.</summary>
    private const int MaxHours = 48;

    private readonly List<string> _seen = [];
    private Main _main = null!;
    private MapView _map = null!;
    private string _output = null!;
    private int _failures;

    private WorldHost Host => _main.Host;

    private IWorldView View => _main.Host.Current;

    private MapCanvas Canvas => _map.Canvas;

    private BoundsCm Everywhere => BoundsCm.OfCells(0, 0, View.WidthCells, View.HeightCells);

    private CampRow Camp => View.CampsIn(Everywhere)[0];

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

        GD.Print(_failures == 0 ? "Subsistence check passed." : $"Subsistence check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The subsistence check needs a window. Run without --headless.");
        }

        _output = Directory.CreateDirectory(Option("--out") ?? throw new ArgumentException("Pass --out DIR.")).FullName;
        ulong seed = ulong.Parse(Option("--seed") ?? "7", CultureInfo.InvariantCulture);
        GetWindow().Size = new Vector2I(1600, 1000);
        var settings = new TerrainSettings();
        _main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        _main.StartingWorld = Option("--load") is { } file ? new SaveSlot(file).Read()
            : WorldState.CreateFounders(seed, TerrainGenerator.Generate(seed, 512, 512, settings), settings);
        _main.SavePath = Path.Combine(_output, "subsistence-check.society");
        AddChild(_main);
        _map = _main.GetNode<MapView>("MapView");
        await Frames(3);
        GD.Print($"godot={Engine.GetVersionInfo()["string"]} window={GetWindow().Size} tick={View.Tick} "
            + $"camps={View.CampsIn(Everywhere).Count} root={Host.Digest().Root}");

        Vector2 mapSize = Canvas.Size;
        await CheckCamp();
        await CheckHousehold();
        await CheckShortage();
        await CheckField("sown", field => field is { SownM2: > 0, SpringRainPercent: null });
        await CheckField("ripe", field => field.SpringRainPercent is not null);
        await CheckEvents();
        await CheckWorker();
        await CheckThinWood();
        Expect("no panel changed the size of the map", mapSize, Canvas.Size);

        string[] scenes = ["worker", "sown", "ripe", "shortage", "thin-wood", "events"];
        GD.Print($"seen: {string.Join(", ", _seen)}. Not in this world: {string.Join(", ", scenes.Except(_seen))}.");
        string[] needed = Option("--need")?.Split(',') ?? [];
        Expect("the needed scenes were there", "", string.Join(',', needed.Except(_seen)));
    }

    private async Task CheckCamp()
    {
        WeatherView weather = View.Weather;
        Expect("the season is shown", $"{weather.Season}, rain {weather.RainPercent}% of normal", Text("%Season"));
        await ClickWindow(Canvas.GlobalPosition + ScreenOf(Camp.XCm, Camp.YCm));
        Expect("a click selects the camp", (ulong?)Camp.Id, Canvas.SelectedCamp);
        IReadOnlyList<HouseholdView> households = Households();
        ExpectRows("camp", ExpectedRows.Camp(View, Camp, households));
        Expect("the camp lists its households", string.Join('\n', households.Select(h =>
            FormattableString.Invariant($"Household {h.Household.Id}: food {h.FoodTenthDays / 10m:0.#}, fuel {h.FuelTenthDays / 10m:0.#} ")
            + (h.FuelTenthDays == 10 ? "day" : "days"))), string.Join('\n', Links().Select(b => b.Text)));
        foreach ((string need, Func<Household, Gap?> gap) in new (string, Func<Household, Gap?>)[] { ("food", h => h.FoodGap), ("fuel", h => h.FuelGap) })
        {
            ulong[] shortOf = [.. households.Where(h => gap(h.Household) is not null).Select(h => h.Household.Id)];
            string? line = Text("%Hint").Split('\n').FirstOrDefault(l => l.StartsWith($"Short of {need}"));
            string shown = new([.. (line ?? "").Select(c => char.IsAsciiDigit(c) ? c : ' ')]);
            Expect($"the households short of {need}", string.Join(',', shortOf),
                string.Join(',', shown.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
        }

        await Capture("01-camp");
    }

    private async Task CheckHousehold()
    {
        ulong id = Households().MinBy(h => (h.FuelTenthDays, h.Household.Id))!.Household.Id;
        await SelectHousehold(id);
        ExpectHousehold(id);
        await Capture("02-household");
        ulong tick = View.Tick;
        await Click(_map.GetNode<Control>("%Step"));
        Expect("the household stays selected after an hour", (tick + 1, (ulong?)id), (View.Tick, Canvas.SelectedHousehold));
        ExpectHousehold(id);
    }

    private async Task CheckShortage()
    {
        if (Households().FirstOrDefault(h => h.Household.FoodGap is not null || h.Household.FuelGap is not null) is not { } household)
        {
            return;
        }

        _seen.Add("shortage");
        await SelectHousehold(household.Household.Id);
        ExpectHousehold(household.Household.Id);
        await Capture("03-shortage");
    }

    private async Task CheckField(string name, Func<Field, bool> wanted)
    {
        if (View.FieldsIn(Everywhere).Where(f => wanted(f.Field)).MaxBy(f => f.Field.CutM2 + f.Field.TendedM2) is not { } field)
        {
            return;
        }

        _seen.Add(name);
        foreach (double scale in new[] { 24.0, 220 })
        {
            LookAt(field.Column + 0.5, field.Row + 0.5, scale);
            await SelectHousehold(field.Field.HouseholdId);
            ExpectHousehold(field.Field.HouseholdId);
            using Image image = await Capture($"04-{name}-household-{scale}px");
            foreach (FieldPart part in FieldPicture.Parts(field.Field))
            {
                // Just inside the left edge, before the first row of plants.
                Vector2 inside = Canvas.GlobalPosition + ScreenOfCell(field.Column + part.X, field.Row + part.Y + part.Height / 2) + new Vector2(1, 0);
                // On a small cell the selection frame covers that place.
                if (part.Width * scale > 30)
                {
                    Expect($"{part.Look} ground at {scale} px", FieldPicture.Entries[(int)part.Look].Ground.ToString("x6"),
                        image.GetPixelv((Vector2I)inside).ToHtml(false));
                }
            }

            Expect("the drawn parts cover the sown share of the cell", true, Math.Abs(
                FieldPicture.Parts(field.Field).Sum(p => p.Width * p.Height) - field.Field.SownM2 / 10_000.0) < 1e-9);
        }

        await SelectCell(field.Column, field.Row);
        await Capture($"05-{name}-cell");
    }

    private async Task CheckEvents()
    {
        HistoryEvent[] events = [.. View.RecentEvents(6).Where(e => SubsistenceEvents.IsReserved(e.Kind)).Reverse()];
        string[] lines = Text("%Events").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Expect("the recent events are listed", events.Length, lines.Length);
        foreach ((HistoryEvent entry, string line) in events.Zip(lines))
        {
            Expect($"event {entry.Id} names its household", true, line.Contains($": household {entry.Subject.Id} "));
            GD.Print($"      {entry.Kind} {entry.Reason} tick={entry.Tick}: {line}");
        }

        if (events.Length > 0)
        {
            _seen.Add("events");
            await Show(_map.GetNode<Control>("%Events"));
            await Capture("06-events");
        }
    }

    private async Task CheckWorker()
    {
        PersonView? worker = null;
        for (int hour = 0; hour < MaxHours && worker is null; hour++)
        {
            Host.TryStep();
            worker = Walkers().FirstOrDefault(p => p is { Stage: WalkStages.Work, Walk.DoneUnits: > 0 });
        }

        if (worker is null)
        {
            return;
        }

        _seen.Add("worker");
        Canvas.SelectCamp(Camp.Id);
        await Frames(2);
        PersonView[] walkers = [.. Walkers()];
        foreach (IGrouping<string, PersonView> job in walkers.Where(p => p.Stage != WalkStages.Done).GroupBy(p => p.Walk!.Activity))
        {
            Expect($"the camp counts those out on {job.Key}", true, Text("%Hint").Contains($"{job.Count()} "));
        }

        Expect("the camp counts everybody out", true,
            Text("%Hint").StartsWith($"{walkers.Count(p => p.Stage != WalkStages.Done)} "));
        ExpectRows("camp at work", ExpectedRows.Camp(View, Camp, Households()));
        await Capture("07-camp-at-work");
        await SelectHousehold(worker.Person.HouseholdId);
        ExpectHousehold(worker.Person.HouseholdId);
        await Click(Links().First(b => b.Text.StartsWith($"Person {worker.Person.Id}:")));
        Expect("the household's list selects its member", (ulong?)worker.Person.Id, Canvas.SelectedPerson);
        ExpectRows("worker", ExpectedRows.Person(View, worker));
        Expect("the worker is on the map", true, Canvas.FigureCentre(worker.Person.Id) is not null);
        await Capture("08-worker");
        await SelectCell(worker.Walk!.DestinationColumn, worker.Walk.DestinationRow);
        await Capture("09-place-of-work");
    }

    private async Task CheckThinWood()
    {
        LookAt(Camp.Column + 0.5, Camp.Row + 0.5, 24);
        await Frames(2);
        if (Canvas.ShownThinWoods.Count == 0)
        {
            return;
        }

        _seen.Add("thin-wood");
        ThinWood wood = Canvas.ShownThinWoods.MaxBy(w => w.Lost);
        foreach (double scale in new[] { 24.0, 160 })
        {
            LookAt(wood.Column + 0.5, wood.Row + 0.5, scale);
            await Capture($"10-thin-wood-{scale}px");
        }

        View.TrySite(wood.Column, wood.Row, out SiteStockView? site);
        Expect("the wood is thinned by its loss", 1 - (double)site!.Now.TimberGrams / site.Full.TimberGrams, wood.Lost);
        await SelectCell(wood.Column, wood.Row);
        int reads = Canvas.SceneReads;
        await Frames(20);
        Expect("frames alone read nothing from the view", reads, Canvas.SceneReads);
        GD.Print($"wood {wood}");
    }

    private IEnumerable<PersonView> Walkers()
    {
        foreach (ulong id in View.Dispatch.WalkerIds)
        {
            if (View.TryPerson(id, out PersonView? person))
            {
                yield return person;
            }
        }
    }

    private List<HouseholdView> Households()
    {
        // Small pages, so that the panel's own paging is not what is compared.
        var households = new List<HouseholdView>();
        for (ulong? after = 0; after is { } cursor;)
        {
            QueryPage<HouseholdView> page = View.HouseholdsOf(Camp.Id, cursor, 5);
            households.AddRange(page.Rows);
            after = page.Next;
        }

        return households;
    }

    /// <summary>Goes through the camp's list, as a player would.</summary>
    private async Task SelectHousehold(ulong id)
    {
        Canvas.SelectCamp(Camp.Id);
        await Frames(2);
        await Click(Links().First(b => b.Text.StartsWith($"Household {id}:")));
        Expect($"the list selects household {id}", (ulong?)id, Canvas.SelectedHousehold);
    }

    private void ExpectHousehold(ulong id)
    {
        View.TryHousehold(id, out HouseholdView? household);
        ExpectRows($"household {id}", ExpectedRows.Household(View, household!));
        string[] open =
        [
            .. household!.Household.FoodGap is { } food ? [ExpectedRows.Shortage("food", food)] : Array.Empty<string>(),
            .. household.Household.FuelGap is { } fuel ? [ExpectedRows.Shortage("fuel", fuel)] : Array.Empty<string>(),
        ];
        Expect($"household {id}'s shortages", open.Length == 0 ? "No open shortage of food or fuel." : string.Join('\n', open), Text("%Hint"));
        Expect($"household {id}'s members are listed", string.Join(',', household.Members),
            string.Join(',', Links().SkipLast(1).Select(b => b.Text.Split(' ', ':')[1])));
    }

    private async Task SelectCell(int column, int row)
    {
        LookAt(column + 0.5, row + 0.5, 220);
        await Frames(2);
        await ClickWindow(Canvas.GlobalPosition + ScreenOfCell(column + 0.1, row + 0.1));
        Expect("the cell is selected", ((int, int)?)(column, row), Canvas.Selected);
        View.TryCell(column, row, out CellView cell);
        View.TrySite(column, row, out SiteStockView? site);
        string[] shown = Panel().Split('\n');
        IReadOnlyList<string> expected = ExpectedRows.Land(View, cell, site!);
        Expect($"land rows of {column}, {row}", string.Join('\n', expected), string.Join('\n', shown.Where(expected.Contains)));
        Expect("no zero capacity is shown", false, shown.Any(line => line.EndsWith(" of 0 kg")));
        ExpectFits("cell");
    }

    private void ExpectRows(string name, string expected)
    {
        Expect($"every row of the {name}", expected, Panel());
        ExpectFits(name);
    }

    /// <summary>Values do not wrap, so a long one would run under the scroll bar.</summary>
    private void ExpectFits(string name)
    {
        var scroll = _map.GetNode<ScrollContainer>("%Values/../../..");
        Expect($"the {name} rows fit the panel", true, _map.GetNode<Label>("%Values").GetGlobalRect().End.X
            <= scroll.GetGlobalRect().End.X - scroll.GetVScrollBar().Size.X);
    }

    private string Panel() => string.Join('\n',
        Text("%Names").Split('\n').Zip(Text("%Values").Split('\n'), (name, value) => $"{name}: {value}"));

    private IEnumerable<Button> Links() => _map.GetNode<Control>("%Links").GetChildren().Cast<Button>();

    private string Text(string label) => _map.GetNode<Label>(label).Text;

    private void LookAt(double cellX, double cellY, double scale)
    {
        Canvas.Camera!.LookAt(cellX, cellY, scale);
        Canvas.PanBy(Vector2.Zero);
    }

    private Vector2 ScreenOf(long xCm, long yCm) => ScreenOfCell((double)xCm / WorldScale.CmPerCell, (double)yCm / WorldScale.CmPerCell);

    private Vector2 ScreenOfCell(double cellX, double cellY)
    {
        (double x, double y) = Canvas.Camera!.CellToScreen(cellX, cellY);
        return new Vector2((float)x, (float)y);
    }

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
        GD.Print($"{name}: tick={View.Tick} panel: {Text("%SelectionTitle")} | {Text("%Hint").Replace("\n", " | ")} | {Panel().Replace("\n", " | ")}");
        return image;
    }

    private async Task Click(Control control)
    {
        await Show(control);
        await ClickWindow(control.GetGlobalRect().GetCenter());
    }

    /// <summary>Scrolls the side panel to a control in it.</summary>
    private async Task Show(Control control)
    {
        for (Node? parent = control.GetParent(); parent is not null; parent = parent.GetParent())
        {
            if (parent is ScrollContainer scroll)
            {
                scroll.EnsureControlVisible(control);
            }
        }

        await Frames(2);
    }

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
