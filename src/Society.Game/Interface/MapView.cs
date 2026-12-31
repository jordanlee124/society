using System.Collections.Generic;
using System.Linq;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// The map, time controls and cell inspector. Reads the committed view and sends only pause and step
/// commands. The main scene supplies the host and advances it.
/// </summary>
public partial class MapView : CanvasLayer
{
    private const float KeyPanPixelsPerSecond = 600;
    private const double KeyZoom = 1.25;

    private readonly SpeedMeter _speed = new();
    private IWorldHost? _host;
    private Button _pause = null!;
    private Button _step = null!;
    private Label _clock = null!;
    private Label _achieved = null!;
    private Label _hint = null!;
    private Label _names = null!;
    private Label _values = null!;
    private VBoxContainer _legend = null!;

    public MapCanvas Canvas { get; private set; } = null!;

    public override void _Ready()
    {
        Canvas = GetNode<MapCanvas>("%Canvas");
        _pause = GetNode<Button>("%Pause");
        _step = GetNode<Button>("%Step");
        _clock = GetNode<Label>("%Clock");
        _achieved = GetNode<Label>("%Speed");
        _hint = GetNode<Label>("%Hint");
        _names = GetNode<Label>("%Names");
        _values = GetNode<Label>("%Values");
        _legend = GetNode<VBoxContainer>("%Legend");
        _pause.Pressed += TogglePause;
        _step.Pressed += Step;
    }

    /// <summary>Shows a world. Call again with a new host when the world is replaced.</summary>
    public void Attach(IWorldHost host)
    {
        _host = host;
        _speed.Reset(host.Current.Tick);
        Canvas.Attach(host);
        ShowLegend();
        ShowState();
    }

    // The parent advances the host first, so this frame shows the tick it just committed.
    public override void _Process(double delta)
    {
        if (_host is null)
        {
            return;
        }

        if (_host.IsPaused)
        {
            _speed.Reset(_host.Current.Tick);
        }
        else
        {
            _speed.Sample(delta, _host.Current.Tick);
        }

        Vector2 direction = HeldDirection();
        if (direction != Vector2.Zero)
        {
            Canvas.PanBy(-direction * KeyPanPixelsPerSecond * (float)delta);
        }

        if (Canvas.Refresh())
        {
            ShowLegend();
        }

        ShowState();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true } key)
        {
            return;
        }

        switch (key.Keycode)
        {
            case Key.Space when !key.Echo:
                TogglePause();
                break;
            case Key.Period:
                Step();
                break;
            case Key.Equal or Key.Plus or Key.KpAdd:
                Canvas.ZoomAt(Canvas.Size / 2, KeyZoom);
                break;
            case Key.Minus or Key.KpSubtract:
                Canvas.ZoomAt(Canvas.Size / 2, 1 / KeyZoom);
                break;
            case Key.Escape:
                Canvas.ClearSelection();
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    private void TogglePause() => _host?.SetPaused(!_host.IsPaused);

    private void Step() => _host?.TryStep();

    private void ShowState()
    {
        IWorldView view = _host!.Current;
        _pause.Text = _host.IsPaused ? "Resume" : "Pause";
        _step.Disabled = !_host.IsPaused;
        _clock.Text = CellReadout.Clock(view.Tick);
        _achieved.Text = _host.IsPaused ? "Paused"
            : _speed.HoursPerSecond is { } speed ? $"Running at {speed:0.0}×, 1× requested"
            : "Running, 1× requested";

        IReadOnlyList<(string Label, string Value)>? rows =
            Canvas.Selected is var (column, row) ? CellReadout.Describe(view, column, row) : null;
        _hint.Visible = rows is null;
        _names.Text = string.Join('\n', rows?.Select(item => item.Label) ?? []);
        _values.Text = string.Join('\n', rows?.Select(item => item.Value) ?? []);
    }

    private void ShowLegend()
    {
        foreach (Node child in _legend.GetChildren())
        {
            _legend.RemoveChild(child);
            child.QueueFree();
        }

        foreach ((string key, int rgb) in TerrainPalette.Entries.Where(entry => Canvas.BiomeKeys.Contains(entry.BiomeKey)))
        {
            var row = new HBoxContainer();
            row.AddChild(new ColorRect
            {
                Color = Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF)),
                CustomMinimumSize = new Vector2(18, 18),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            });
            row.AddChild(new Label { Text = CellReadout.Name(key) });
            _legend.AddChild(row);
        }
    }

    private static Vector2 HeldDirection()
    {
        static float Axis(Key negative, Key negativeAlternative, Key positive, Key positiveAlternative) =>
            (Input.IsKeyPressed(positive) || Input.IsPhysicalKeyPressed(positiveAlternative) ? 1 : 0)
            - (Input.IsKeyPressed(negative) || Input.IsPhysicalKeyPressed(negativeAlternative) ? 1 : 0);

        return new Vector2(Axis(Key.Left, Key.A, Key.Right, Key.D), Axis(Key.Up, Key.W, Key.Down, Key.S));
    }
}
