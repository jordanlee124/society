using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// The map, time controls and inspector. Reads the committed view and sends only pause, step and watch
/// commands. The main scene supplies the host, advances it, and answers requests to save or load.
/// </summary>
public partial class MapView : CanvasLayer
{
    private const float KeyPanPixelsPerSecond = 600;
    private const double KeyZoom = 1.25;
    private const double NoticeSeconds = 6;

    private const int EventLimit = 6;

    // Fits the longest rows, so that no selection ever resizes the map or cuts off a value.
    private const float SidePanelWidth = 360;

    private readonly SpeedMeter _speed = new();
    private readonly IntervalClock _interval = new();
    private IWorldHost? _host;
    private Button _pause = null!;
    private Button _step = null!;
    private Label _clock = null!;
    private Label _achieved = null!;
    private Label _hint = null!;
    private Label _names = null!;
    private Label _values = null!;
    private Control _settlement = null!;
    private IWorldView? _foundingView;
    private (HistoryEvent? Event, IReadOnlyList<Household>? Households, int Residents)? _shownFounding;
    private (LinkKind, ulong)[] _shownLinks = [];
    private VBoxContainer _legend = null!;
    private Control _notice = null!;
    private Label _noticeText = null!;
    private Button _loadBackup = null!;
    private double _noticeLeft;
    private Label _title = null!;
    private VBoxContainer _links = null!;
    private Label _season = null!;
    private Button _watch = null!;
    private Button _replayButton = null!;
    private Label _watchNote = null!;
    private Control _replayBanner = null!;
    private Label _replayText = null!;
    private WalkReplay? _replay;
    private WatchStop? _shownStop;
    private ulong? _watched;
    private WeatherView? _shownWeather;
    private (IWorldView View, (int, int)? Cell, ulong? Person, ulong? Camp, ulong? Household)? _shownSelection;

    public event Action? SaveRequested;

    public event Action? LoadRequested;

    public event Action? BackupRequested;

    /// <summary>The replay in progress, or null while the map shows the world itself.</summary>
    public WalkReplay? Replay => _replay;

    /// <summary>The part of the last completed hour that the map shows, or null at committed positions.</summary>
    public double? ShownFraction => _interval.Fraction;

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
        _title = GetNode<Label>("%SelectionTitle");
        _links = GetNode<VBoxContainer>("%Links");
        _season = GetNode<Label>("%Season");
        _watch = GetNode<Button>("%Watch");
        _replayButton = GetNode<Button>("%Replay");
        _watchNote = GetNode<Label>("%WatchNote");
        _replayBanner = GetNode<Control>("%ReplayBanner");
        _replayText = GetNode<Label>("%ReplayText");
        FitSidePanel();
        _watch.Pressed += ToggleWatch;
        _replayButton.Pressed += ToggleReplay;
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
        _interval.Reset(host.Current.Tick);
        (_replay, _shownStop, _watched, _shownSelection) = (null, null, null, null);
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

        _interval.Sample(delta, _host.Current.Tick, _host.IsPaused);
        FollowWatch();
        AdvanceReplay(delta);

        Vector2 direction = HeldDirection();
        if (direction != Vector2.Zero)
        {
            Canvas.PanBy(-direction * KeyPanPixelsPerSecond * (float)delta);
        }

        if (Canvas.Refresh())
        {
            ShowLegend();
        }

        Canvas.Present(_interval.Fraction, _replay);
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
            // Holding the key must not run past the hour that a watch stops at.
            case Key.Period when !key.Echo || _host is { Watching: null, Stop: null }:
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

    /// <summary>Scrolls the side panel in a short window, and never lets its rows change the size of the map.</summary>
    private void FitSidePanel()
    {
        var side = GetNode<Control>("Layout/Body/Side");
        side.CustomMinimumSize = new Vector2(SidePanelWidth, 0);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever };
        var column = side.GetNode<Control>("Column");
        side.AddChild(scroll);
        column.Reparent(scroll, false);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
    }

    private void TogglePause() => _host?.SetPaused(!_host.IsPaused);

    private void Step() => _host?.TryStep();

    private void ToggleWatch()
    {
        if (_host!.Watching is null)
        {
            _host.Watch(Canvas.SelectedPerson ?? 0);
        }
        else
        {
            _host.CancelWatch();
        }

        // Only a watch that ends by itself needs explaining.
        _watched = _host.Watching;
    }

    /// <summary>Shows the walk that a watch stopped at, or says why the watch ended without one.</summary>
    private void FollowWatch()
    {
        ulong? watched = _watched;
        _watched = _host!.Watching;
        if (_host.Stop is { } stop && !ReferenceEquals(stop, _shownStop))
        {
            Canvas.SelectPerson(stop.Walk.Id);
            ShowWalk(stop.Walk.Id);
        }
        else if (watched is { } person && _host is { Watching: null, Stop: null })
        {
            ShowNotice(person == 0 ? "The watch ended. Nobody was sent out today."
                : $"The watch ended. Person {person} was not sent out today.");
        }

        _shownStop = _host.Stop;
    }

    private void ShowWalk(ulong id)
    {
        if (_host!.Current.TryPerson(id, out PersonView? person))
        {
            Canvas.ShowWalk(
                [.. person.LastHour.Select(w => new PointCm(w.XCm, w.YCm)), .. person.Walk?.Route ?? []],
                new PointCm(person.Person.XCm, person.Person.YCm));
        }
    }

    private void ToggleReplay()
    {
        if (_replay is null && _host!.Stop is { } stop)
        {
            _replay = new WalkReplay(stop);
            ShowWalk(stop.Walk.Id);
        }
        else
        {
            _replay = null;
        }
    }

    /// <summary>A replay ends when it is over, and when time moves on or another watch starts.</summary>
    private void AdvanceReplay(double delta)
    {
        _replay?.Advance(delta);
        if (_replay is { } replay && (replay.IsOver || !_host!.IsPaused || !ReferenceEquals(_host.Stop, replay.Stop)))
        {
            _replay = null;
        }
    }

    private void ShowState()
    {
        IWorldView view = _host!.Current;
        _pause.Text = _host.IsPaused ? "Resume" : "Pause";
        _step.Disabled = !_host.IsPaused;
        _clock.Text = CellReadout.Clock(view.Tick);
        ShowSeason(view);
        _achieved.Text = _host.IsPaused ? "Paused"
            : _speed.HoursPerSecond is { } speed ? $"Running at {speed:0.0}×, 1× requested"
            : "Running, 1× requested";

        ShowSelection(view);
        ShowWatch(view);
        ShowFounding(view);
    }

    private void ShowSelection(IWorldView view)
    {
        var selection = (view, Canvas.Selected, Canvas.SelectedPerson, Canvas.SelectedCamp, Canvas.SelectedHousehold);
        if (Equals(selection, _shownSelection))
        {
            return;
        }

        _shownSelection = selection;
        InspectorText text = new("Selection", "", [], []);
        if (Canvas.Selected is var (column, row)
            && CellReadout.Describe(view, column, row, Canvas.RiverFrom(column, row)) is { } cell)
        {
            text = new InspectorText(
                "Selected cell", CellReadout.Explain(view, column, row), [.. cell, .. WalkReadout.Wear(view, column, row)], []);
        }
        else if (Canvas.SelectedPerson is { } id && view.TryPerson(id, out PersonView? person))
        {
            text = WalkReadout.Describe(person, view.Tick);
        }
        else if (Canvas.SelectedCamp is { } selected && Camps(view).FirstOrDefault(c => c.Id == selected) is { } camp)
        {
            text = WalkReadout.Describe(view, camp);
        }
        else if (Canvas.SelectedHousehold is { } home && view.TryHousehold(home, out HouseholdView? household))
        {
            text = HouseholdReadout.Describe(view, household);
        }

        bool isEmpty = text.Rows.Count == 0;
        _title.Text = text.Title;
        _hint.Text = isEmpty ? "Click the map to inspect a cell, a camp or a person." : text.Sentence;
        _hint.Visible = _hint.Text.Length > 0;
        ShowRows(_names, _values, text.Rows);
        ShowLinks(text.Links);
    }

    private void ShowLinks(IReadOnlyList<InspectorLink> links)
    {
        _links.Visible = links.Count > 0;
        if (links.Select(link => (link.Kind, link.Id)).SequenceEqual(_shownLinks))
        {
            // Keeping the buttons lets a click finish after the hour has changed.
            foreach ((Node child, InspectorLink link) in _links.GetChildren().Zip(links))
            {
                ((Button)child).Text = link.Label;
            }

            return;
        }

        _shownLinks = [.. links.Select(link => (link.Kind, link.Id))];
        foreach (Node child in _links.GetChildren())
        {
            _links.RemoveChild(child);
            child.QueueFree();
        }

        foreach (InspectorLink link in links)
        {
            var button = new Button
            {
                Text = link.Label, FocusMode = Control.FocusModeEnum.None, Alignment = HorizontalAlignment.Left,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            button.Pressed += () => Follow(link);
            _links.AddChild(button);
        }
    }

    private void Follow(InspectorLink link)
    {
        switch (link.Kind)
        {
            case LinkKind.Person:
                Canvas.SelectPerson(link.Id);
                ShowWalk(link.Id);
                break;
            case LinkKind.Household:
                Canvas.SelectHousehold(link.Id);
                break;
            case LinkKind.Camp:
                Canvas.SelectCamp(link.Id);
                break;
        }
    }

    private void ShowWatch(IWorldView view)
    {
        // Before the day's dispatch anyone may still be sent. After it only walkers can be watched.
        bool canWatch = Canvas.SelectedCamp is not null
            || (Canvas.SelectedPerson is { } person && (view.Dispatch.Tick is null || view.Dispatch.WalkerIds.Contains(person)));
        _watch.Visible = canWatch || _host!.Watching is not null;
        _watch.Text = _host!.Watching is null ? "Watch next trip" : "Cancel watch";
        _replayButton.Visible = _host.Stop is not null && _host.IsPaused;
        _replayButton.Text = _replay is null ? "Replay walk" : "Stop replay";
        _watchNote.Text = _host.Watching is { } watched
            ? $"Will pause after {(watched == 0 ? "the next walk" : $"the next walk of person {watched}")}."
                + (_host.IsPaused ? " Resume to start." : "")
            : _replayButton.Visible ? $"Paused after person {_host.Stop!.Walk.Id} walked in the hour ending at tick {_host.Stop.Tick}." : "";
        _watchNote.Visible = _watchNote.Text.Length > 0;
        _replayBanner.Visible = _replay is not null;
        if (_replay is { } replay)
        {
            _replayText.Text = $"Replay of person {replay.Stop.Walk.Id}, {(int)replay.Second / 60:00}:{(int)replay.Second % 60:00} "
                + $"into the hour ending at tick {replay.Stop.Tick}";
        }
    }

    private static IReadOnlyList<CampRow> Camps(IWorldView view) =>
        view.CampsIn(BoundsCm.OfCells(0, 0, view.WidthCells, view.HeightCells));

    // Reads the view once a tick, and the household stocks only after one of them changes. People are counted by the
    // camp, so that their daily walks cost nothing here.
    private void ShowFounding(IWorldView view)
    {
        if (ReferenceEquals(view, _foundingView))
        {
            return;
        }

        _foundingView = view;
        ShowEvents(view);
        FoundingView? founding = view.Founding;
        var shown = (founding?.Event, founding?.Households, Camps(view).Sum(camp => camp.Residents));
        if (Equals(shown, _shownFounding))
        {
            return;
        }

        _shownFounding = shown;
        _settlement.Visible = founding is not null;
        if (founding is null)
        {
            return;
        }

        FoundingText text = FoundingReadout.Describe(founding, shown.Item3);
        GetNode<Label>("%FoundingOutcome").Text = text.Outcome;
        ShowRows(GetNode<Label>("%FoundingNames"), GetNode<Label>("%FoundingValues"), text.Facts);
        GetNode<Label>("%EvidenceTitle").Text = text.EvidenceTitle;
        ShowRows(GetNode<Label>("%EvidenceNames"), GetNode<Label>("%EvidenceValues"), text.Evidence);
    }

    private void ShowSeason(IWorldView view)
    {
        WeatherView weather = view.Weather;
        if (weather != _shownWeather)
        {
            _shownWeather = weather;
            _season.Text = CellReadout.Season(weather);
            _season.TooltipText = _season.Text;
        }
    }

    // Each household event belongs to the only settlement there is.
    private void ShowEvents(IWorldView view)
    {
        string text = string.Join('\n', EventReadout.Describe(view.RecentEvents(EventLimit)));
        GetNode<Label>("%Events").Text = text;
        GetNode<Control>("%RecentEvents").Visible = text.Length > 0;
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

        if (Camps(_host!.Current).Count > 0)
        {
            var swatch = new ColorRect { Color = Rgb(TerrainPalette.RgbOf(Biomes.Grass)) };
            swatch.Draw += () => MapCanvas.DrawPathSwatch(swatch);
            AddLegendRow(swatch, "Trodden path, seen close up");
            foreach ((FieldLook look, string name, _, _) in FieldPicture.Entries)
            {
                var field = new ColorRect { Color = Rgb(TerrainPalette.RgbOf(Biomes.Grass)) };
                field.Draw += () => LandPainter.DrawFieldSwatch(field, look);
                AddLegendRow(field, name);
            }

            var wood = new ColorRect { Color = Rgb(TerrainPalette.RgbOf(Biomes.Forest)) };
            wood.Draw += () => LandPainter.DrawThinWoodSwatch(wood);
            AddLegendRow(wood, "Forest with felled trees");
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
