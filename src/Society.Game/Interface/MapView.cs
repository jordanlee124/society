using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// The map, time controls and cell inspector. Reads the committed view and sends only pause and step
/// commands. The main scene supplies the host, advances it, and answers requests to save or load.
/// </summary>
public partial class MapView : CanvasLayer
{
    private const float KeyPanPixelsPerSecond = 600;
    private const double KeyZoom = 1.25;
    private const double NoticeSeconds = 6;

    // Fits the longest river rows, so that selecting a river cell never resizes the map.
    private const float SidePanelWidth = 300;

    private readonly SpeedMeter _speed = new();
    private IWorldHost? _host;
    private Button _pause = null!;
    private Button _step = null!;
    private Label _clock = null!;
    private Label _achieved = null!;
    private Label _hint = null!;
    private Label _names = null!;
    private Label _values = null!;
    private Control _settlement = null!;
    private FoundingView? _shownFounding;
    private VBoxContainer _legend = null!;
    private Control _notice = null!;
    private Label _noticeText = null!;
    private Button _loadBackup = null!;
    private double _noticeLeft;

    public event Action? SaveRequested;

    public event Action? LoadRequested;

    public event Action? BackupRequested;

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
        _settlement = GetNode<Control>("%Settlement");
        _legend = GetNode<VBoxContainer>("%Legend");
        _notice = GetNode<Control>("%Notice");
        _noticeText = GetNode<Label>("%NoticeText");
        _loadBackup = GetNode<Button>("%LoadBackup");
        FitSidePanel();
        GetNode<Button>("%Save").Pressed += () => SaveRequested?.Invoke();
        GetNode<Button>("%Load").Pressed += () => LoadRequested?.Invoke();
        GetNode<Button>("%Dismiss").Pressed += _notice.Hide;
        _loadBackup.Pressed += () => BackupRequested?.Invoke();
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

    /// <summary>Shows a message over the map for a few seconds.</summary>
    public void ShowNotice(string text) => ShowMessage(text, NoticeSeconds, null);

    /// <summary>Shows a message until it is closed, with a button for the backup if there is one.</summary>
    public void ShowFailure(string text, ulong? backupTick = null) =>
        ShowMessage(text, double.PositiveInfinity, backupTick);

    private void ShowMessage(string text, double seconds, ulong? backupTick)
    {
        _noticeText.Text = text;
        _noticeLeft = seconds;
        _loadBackup.Visible = backupTick is not null;
        _loadBackup.Text = $"Load backup from tick {backupTick}";
        _notice.Show();
    }

    // The parent advances the host first, so this frame shows the tick it just committed.
    public override void _Process(double delta)
    {
        if (_host is null)
        {
            return;
        }

        _noticeLeft -= delta;
        if (_noticeLeft <= 0)
        {
            _notice.Hide();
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
            case Key.F5 when !key.Echo:
                SaveRequested?.Invoke();
                break;
            case Key.F9 when !key.Echo:
                LoadRequested?.Invoke();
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

    /// <summary>Scrolls the side panel in a short window, so that its rows never change the size of the map.</summary>
    private void FitSidePanel()
    {
        var side = GetNode<Control>("Layout/Body/Side");
        side.CustomMinimumSize = new Vector2(SidePanelWidth, 0);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var column = side.GetNode<Control>("Column");
        side.AddChild(scroll);
        column.Reparent(scroll, false);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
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
            Canvas.Selected is var (column, row)
                ? CellReadout.Describe(view, column, row, Canvas.RiverFrom(column, row)) : null;
        _hint.Visible = rows is null;
        ShowRows(_names, _values, rows ?? []);
        ShowFounding(view.Founding);
    }

    // A view is new every tick, but equal to the last while it holds the same event and lists. That comparison
    // does not read the lists, so the sums over them run only after a change.
    private void ShowFounding(FoundingView? founding)
    {
        if (Equals(founding, _shownFounding))
        {
            return;
        }

        _shownFounding = founding;
        _settlement.Visible = founding is not null;
        if (founding is null)
        {
            return;
        }

        FoundingText text = FoundingReadout.Describe(founding);
        GetNode<Label>("%FoundingOutcome").Text = text.Outcome;
        ShowRows(GetNode<Label>("%FoundingNames"), GetNode<Label>("%FoundingValues"), text.Facts);
        GetNode<Label>("%EvidenceTitle").Text = text.EvidenceTitle;
        ShowRows(GetNode<Label>("%EvidenceNames"), GetNode<Label>("%EvidenceValues"), text.Evidence);
    }

    private static void ShowRows(Label names, Label values, IReadOnlyList<(string Label, string Value)> rows)
    {
        names.Text = string.Join('\n', rows.Select(item => item.Label));
        values.Text = string.Join('\n', rows.Select(item => item.Value));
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
            AddLegendRow(new ColorRect { Color = Rgb(rgb) }, CellReadout.Name(key));
        }

        foreach (RiverRegime regime in new[] { RiverRegime.Permanent, RiverRegime.Seasonal, RiverRegime.DryBed }
            .Where(Canvas.RiverRegimes.Contains))
        {
            // Shown on grass, as river colours are chosen for land rather than for the dark panel.
            var swatch = new ColorRect { Color = Rgb(TerrainPalette.RgbOf(Biomes.Grass)) };
            swatch.Draw += () => DrawSwatch(swatch, regime);
            AddLegendRow(swatch, RiverStyle.Name(regime));
        }
    }

    private void AddLegendRow(ColorRect swatch, string text)
    {
        swatch.CustomMinimumSize = new Vector2(30, 18);
        swatch.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        var row = new HBoxContainer();
        row.AddChild(swatch);
        row.AddChild(new Label { Text = text });
        _legend.AddChild(row);
    }

    private static void DrawSwatch(ColorRect swatch, RiverRegime regime)
    {
        const float Width = 3;
        const double PixelsPerCell = 6;
        (double dash, double gap) = RiverStyle.Pattern(regime, PixelsPerCell);
        dash = gap > 0 ? dash : swatch.Size.X;
        for (double x = 0; x < swatch.Size.X; x += dash + gap)
        {
            swatch.DrawRect(
                new Rect2((float)x, (swatch.Size.Y - Width) / 2, (float)Mathf.Min(dash, swatch.Size.X - x), Width),
                Rgb(RiverStyle.Rgb(regime)));
        }
    }

    private static Color Rgb(int rgb) => Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF));

    private static Vector2 HeldDirection()
    {
        static float Axis(Key negative, Key negativeAlternative, Key positive, Key positiveAlternative) =>
            (Input.IsKeyPressed(positive) || Input.IsPhysicalKeyPressed(positiveAlternative) ? 1 : 0)
            - (Input.IsKeyPressed(negative) || Input.IsPhysicalKeyPressed(negativeAlternative) ? 1 : 0);

        return new Vector2(Axis(Key.Left, Key.A, Key.Right, Key.D), Axis(Key.Up, Key.W, Key.Down, Key.S));
    }
}
