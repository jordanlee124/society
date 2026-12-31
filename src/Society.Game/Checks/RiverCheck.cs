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
/// Draws the rivers of a generated world in the real map view, captures them at several zooms and measures the lines
/// at a confluence. Needs a window. Takes <c>--seed N</c>, <c>--out DIR</c> and, for one more capture,
/// <c>--at COLUMN,ROW</c> with <c>--zoom PIXELS_PER_CELL</c>. Exits with 1 on a failure.
/// </summary>
public partial class RiverCheck : Node
{
    private const int MapCells = 512;
    private const double MidZoom = 6;
    private const double CloseZoom = 48;
    private const int LargeTributaryLps = 50;

    private static readonly Vector2I WindowSize = new(1600, 1000);

    private MapView _map = null!;
    private IWorldHost _host = null!;
    private string? _output;
    private int _failures;

    private MapCanvas Canvas => _map.Canvas;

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

        GD.Print(_failures == 0 ? "River check passed." : $"River check failed: {_failures}.");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless")
        {
            throw new InvalidOperationException("The river check needs a window. Run without --headless.");
        }

        ulong seed = ulong.Parse(Option("--seed") ?? "42", CultureInfo.InvariantCulture);
        if (Option("--out") is { } folder)
        {
            _output = Directory.CreateDirectory(folder).FullName;
        }

        GetWindow().Size = WindowSize;
        _map = GD.Load<PackedScene>("res://Scenes/MapView.tscn").Instantiate<MapView>();
        AddChild(_map);
        _host = new WorldHost(new WorldSimulation(WorldState.Generate(seed, MapCells, MapCells, new TerrainSettings())));
        _map.Attach(_host);
        await Settle();

        IReadOnlyList<RiverSegment> rivers = _host.Current.Rivers;
        GD.Print($"seed={seed} godot={Engine.GetVersionInfo()["string"]} renderer={RenderingServer.GetVideoAdapterName()} "
            + $"window={GetWindow().Size} tick={_host.Current.Tick} fit={Canvas.Camera!.PixelsPerCell:0.###} px/cell");
        foreach (RiverRegime regime in Enum.GetValues<RiverRegime>())
        {
            RiverSegment[] kind = [.. rivers.Where(river => river.Regime == regime)];
            GD.Print($"{RiverStyle.Name(regime)}: {kind.Length} segments, "
                + $"{kind.Count(river => RiverStyle.IsVisible(river, Canvas.Camera.PixelsPerCell))} drawn at fit, "
                + $"largest flow {(kind.Length == 0 ? 0 : kind.Max(river => river.MeanFlowLps))} L/s");
        }

        (await Capture("fit")).Dispose();
        Junction[] junctions = [.. Junctions(rivers)];
        Junction? confluence = Largest(junctions.Where(j => j.Inflows.Count(IsLargePermanent) >= 2))
            ?? Largest(junctions.Where(j => j.Inflows.Count(IsPermanent) >= 2));
        RiverSegment centre = confluence?.Outflow ?? rivers.OrderByDescending(river => river.MeanFlowLps).FirstOrDefault();
        Frame(centre, MidZoom);
        (await Capture("mid")).Dispose();

        if (confluence is not null)
        {
            await CheckConfluence(confluence);
        }
        else
        {
            GD.Print("No confluence of two permanent rivers.");
        }

        Junction? turning = Largest(junctions.Where(j =>
            IsPermanent(j.Outflow) && j.Inflows.Any(river => river.Regime == RiverRegime.Seasonal)));
        if (turning is not null)
        {
            Describe("seasonal", turning);
            Frame(turning.Outflow, CloseZoom);
            using Image image = await Capture("seasonal");
            ExpectStyles(image, rivers);
        }
        else
        {
            GD.Print("No seasonal stream joins a permanent river.");
        }

        if (Option("--at") is { } at)
        {
            int[] cell = [.. at.Split(',').Select(part => int.Parse(part, CultureInfo.InvariantCulture))];
            Frame(cell[0] + 0.5, cell[1] + 0.5, double.Parse(Option("--zoom") ?? "24", CultureInfo.InvariantCulture));
            (await Capture("at")).Dispose();
        }
    }

    private async Task CheckConfluence(Junction confluence)
    {
        Describe("confluence", confluence);
        foreach (double zoom in new[] { Canvas.Camera!.FitPixelsPerCell, MidZoom, CloseZoom })
        {
            double below = RiverStyle.WidthPixels(confluence.Outflow, zoom);
            Expect($"downstream line is the widest at {zoom:0.#} px/cell",
                confluence.Inflows.All(river => below >= RiverStyle.WidthPixels(river, zoom)));
        }

        Frame(confluence.Outflow, CloseZoom);
        using (Image image = await Capture("confluence"))
        {
            ExpectRiver("confluence", image, confluence);
        }

        await CheckInspector(confluence.Outflow, "inspected");
        GetWindow().Size = new Vector2I(1152, 648);
        await Settle();
        Frame(confluence.Outflow, CloseZoom);
        await CheckInspector(confluence.Outflow, "small");
        GetWindow().Size = WindowSize;
        await Settle();
        Frame(confluence.Outflow, CloseZoom);

        // A short pan moves the rivers already built instead of building them again.
        Canvas.PanBy(new Vector2(-131, 87));
        using (Image image = await Capture("panned", save: false))
        {
            ExpectRiver("after a pan", image, confluence);
        }
    }

    /// <summary>Clicks the framed cell, where the river starts. Its rows must not push the map aside.</summary>
    private async Task CheckInspector(RiverSegment river, string name)
    {
        Vector2 size = Canvas.Size;
        Vector2 middle = Canvas.GlobalPosition + size / 2;
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton
            {
                Position = middle,
                GlobalPosition = middle,
                ButtonIndex = MouseButton.Left,
                Pressed = pressed,
            });
        }

        (await Capture(name)).Dispose();
        string rows = _map.GetNode<Label>("%Values").Text;
        GD.Print($"{name}: {rows.Replace("\n", " | ")}");
        Expect($"{name}: inspector names the river", rows.Contains(RiverStyle.Name(river.Regime)));
        Expect($"{name}: the map keeps its size", Canvas.Size == size);
        Expect($"{name}: the map fits the window", Canvas.GetGlobalRect().End.Y <= GetWindow().Size.Y);
        Canvas.ClearSelection();
    }

    private async Task Settle() => await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);

    private void ExpectRiver(string name, Image image, Junction confluence)
    {
        foreach (RiverSegment river in confluence.Inflows.Append(confluence.Outflow))
        {
            (double x, double y) = Canvas.Camera!.CmToScreen((river.X1Cm + river.X2Cm) / 2, (river.Y1Cm + river.Y2Cm) / 2);
            Vector2 position = Canvas.GlobalPosition + new Vector2((float)x, (float)y);
            string actual = image.GetPixel((int)position.X, (int)position.Y).ToHtml(false);
            if (IsPermanent(river))
            {
                Expect($"{name}: colour in the middle of {Cell(river)} is {actual}",
                    actual == RiverStyle.Rgb(river.Regime).ToString("x6", CultureInfo.InvariantCulture));
                // Whole pixels are counted, and one crossed corner to corner is 1.41 px long.
                double drawn = DrawnWidth(image, position, river);
                double wanted = RiverStyle.WidthPixels(river, Canvas.Camera.PixelsPerCell);
                Expect($"{name}: {Cell(river)} is drawn {drawn:0.0} px wide, expected {wanted:0.0}", Math.Abs(drawn - wanted) <= Math.Sqrt(2));
            }
        }
    }

    /// <summary>Walks from the middle of a segment to both banks, square to its course.</summary>
    private static double DrawnWidth(Image image, Vector2 middle, RiverSegment river)
    {
        const float Step = 0.1f;
        Vector2 across = new Vector2(river.Y1Cm - river.Y2Cm, river.X2Cm - river.X1Cm).Normalized();
        return Bank(across) + Bank(-across);

        double Bank(Vector2 direction)
        {
            float distance = 0;
            while (distance < 100 && IsColour(image, middle + direction * (distance + Step), river.Regime))
            {
                distance += Step;
            }

            return distance;
        }
    }

    /// <summary>Permanent rivers run unbroken through every segment. Seasonal ones show dashes and gaps.</summary>
    private void ExpectStyles(Image image, IReadOnlyList<RiverSegment> rivers)
    {
        foreach (RiverRegime regime in new[] { RiverRegime.Permanent, RiverRegime.Seasonal })
        {
            Vector2[] middles = [.. rivers.Where(river => river.Regime == regime)
                .Select(river => Canvas.Camera!.CmToScreen((river.X1Cm + river.X2Cm) / 2, (river.Y1Cm + river.Y2Cm) / 2))
                .Select(at => new Vector2((float)at.X, (float)at.Y))
                .Where(at => new Rect2(Vector2.Zero, Canvas.Size).Grow(-4).HasPoint(at))];
            int drawn = middles.Count(at => IsColour(image, Canvas.GlobalPosition + at, regime));
            string result = $"seasonal: {drawn} of {middles.Length} {RiverStyle.Name(regime)} midpoints are coloured";
            if (regime == RiverRegime.Seasonal && middles.Length < 8)
            {
                GD.Print($"{result}, too few to judge the dashes.");
                continue;
            }

            Expect(result, regime == RiverRegime.Permanent ? drawn == middles.Length
                // Two thirds of the pattern is dash.
                : drawn >= middles.Length * 0.4 && drawn <= middles.Length * 0.9);
        }
    }

    /// <summary>Whether a pixel is at least about half covered by the line.</summary>
    private static bool IsColour(Image image, Vector2 at, RiverRegime regime)
    {
        Color actual = image.GetPixel((int)at.X, (int)at.Y);
        int rgb = RiverStyle.Rgb(regime);
        return Math.Abs(actual.R8 - (rgb >> 16)) + Math.Abs(actual.G8 - (rgb >> 8 & 255)) + Math.Abs(actual.B8 - (rgb & 255)) < 110;
    }

    private void Describe(string name, Junction junction)
    {
        foreach ((string role, RiverSegment river) in junction.Inflows.Select(river => ("inflow", river))
            .Append(("outflow", junction.Outflow)))
        {
            GD.Print($"{name} {role} {Cell(river)}: {RiverStyle.Name(river.Regime)}, "
                + $"mean {river.MeanFlowLps} L/s, dry {river.DryFlowLps} L/s, true width {river.WidthCm} cm, line "
                + string.Join(", ", new[] { Canvas.Camera!.FitPixelsPerCell, MidZoom, CloseZoom }.Select(zoom =>
                    $"{RiverStyle.WidthPixels(river, zoom):0.00} px at {zoom:0.#}")));
        }
    }

    private void Frame(RiverSegment river, double zoom) => Frame(
        (double)river.X1Cm / WorldScale.CmPerCell, (double)river.Y1Cm / WorldScale.CmPerCell, zoom);

    private void Frame(double cellX, double cellY, double zoom)
    {
        Canvas.ZoomAt(Canvas.Size / 2, zoom / Canvas.Camera!.PixelsPerCell);
        (double x, double y) = Canvas.Camera.CellToScreen(cellX, cellY);
        Canvas.PanBy(Canvas.Size / 2 - new Vector2((float)x, (float)y));
    }

    private async Task<Image> Capture(string name, bool save = true)
    {
        for (int i = 0; i < 2; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Image image = GetViewport().GetTexture().GetImage();
        if (save && _output is not null)
        {
            Expect($"save {name}.png", image.SavePng(Path.Combine(_output, $"{name}.png")) == Error.Ok);
        }

        return image;
    }

    private void Expect(string name, bool passed)
    {
        _failures += passed ? 0 : 1;
        GD.Print(passed ? $"ok    {name}" : $"FAIL  {name}");
    }

    private static IEnumerable<Junction> Junctions(IReadOnlyList<RiverSegment> rivers)
    {
        ILookup<(long, long), RiverSegment> byEnd = rivers.ToLookup(river => (river.X2Cm, river.Y2Cm));
        return rivers.Where(river => byEnd[(river.X1Cm, river.Y1Cm)].Any())
            .Select(river => new Junction(river, [.. byEnd[(river.X1Cm, river.Y1Cm)]]));
    }

    private static Junction? Largest(IEnumerable<Junction> junctions) => junctions.MaxBy(j => j.Outflow.MeanFlowLps);

    private static bool IsPermanent(RiverSegment river) => river.Regime == RiverRegime.Permanent;

    private static bool IsLargePermanent(RiverSegment river) => IsPermanent(river) && river.MeanFlowLps >= LargeTributaryLps;

    private static string Cell(RiverSegment river) =>
        $"{river.X1Cm / WorldScale.CmPerCell},{river.Y1Cm / WorldScale.CmPerCell}";

    private static string? Option(string name)
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private sealed record Junction(RiverSegment Outflow, RiverSegment[] Inflows);
}
