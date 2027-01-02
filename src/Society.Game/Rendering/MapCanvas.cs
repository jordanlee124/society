using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Draws the committed world and turns pointer input into camera moves and selection of people, camps and terrain.
/// Interface controls outside this one receive their own clicks first.
/// </summary>
public partial class MapCanvas : Control
{
    private const double WheelZoom = 1.25;
    private const float DragThreshold = 4;
    private const double LabelPixelsPerCell = 96;
    private const int LabelFontSize = 15;

    private static readonly Color OutlineColour = Color.FromHtml("14181d");

    // Pixels beyond the viewport that rivers are built for, so that most pans only move the layer.
    private const float RiverMargin = 256;

    // The layers are separate so that each redraws as one canvas item. Only people redraw while someone walks.
    private readonly Control _terrain = Layer("Terrain");
    private readonly Control _land = Layer("Land");
    private readonly Node2D _rivers = new() { Name = "Rivers" };
    private readonly Control _paths = Layer("Paths");
    private readonly Control _geometry = Layer("Geometry");
    private readonly Control _labels = Layer("Labels");
    private readonly Control _camps = Layer("Camps");
    private readonly Control _people = Layer("People");

    private readonly LocalScene _scene = new();
    private readonly MapIcons _icons = new();
    private IReadOnlyList<Figure> _figures = [];
    private double? _fraction;
    private WalkReplay? _replay;
    private WalkView? _route;

    private IWorldHost? _host;
    private ImageTexture? _texture;
    private ulong _textureRevision;
    private Vector2? _press;
    private bool _dragging;
    private readonly Ribbon _ribbon = new();
    private RiverNetwork _network = new([]);

    // The camera that the river layer was last built for.
    private Rect2 _riversBuilt;
    private double _riversScale;
    private (double X, double Y) _riversOrigin;

    /// <summary>Null until a world is attached.</summary>
    public MapCamera? Camera { get; private set; }

    /// <summary>The selected cell. At most one of the cell, person, camp and household is selected.</summary>
    public (int Column, int Row)? Selected { get; private set; }

    public ulong? SelectedPerson { get; private set; }

    public ulong? SelectedCamp { get; private set; }

    /// <summary>A household has no place of its own. The map outlines its field, if it has one.</summary>
    public ulong? SelectedHousehold { get; private set; }

    /// <summary>The fields in view at local zoom, for checking the picture.</summary>
    public IReadOnlyList<FieldView> ShownFields => _scene.Fields;

    public IReadOnlyList<ThinWood> ShownThinWoods => _scene.ThinWoods;

    /// <summary>How often people, camps, paths, fields and woods were read from a view.</summary>
    public int SceneReads => _scene.Reads;

    public IReadOnlySet<string> BiomeKeys { get; private set; } = new HashSet<string>();

    /// <summary>The kinds of river in the whole world, whether or not this zoom shows them.</summary>
    public IReadOnlySet<RiverRegime> RiverRegimes => _network.Regimes;

    /// <summary>The river that starts in a cell of the drawn terrain, from a lookup built once per revision.</summary>
    public RiverSegment? RiverFrom(int column, int row) => _network.RiverFrom(column, row);

    public override void _Ready()
    {
        _terrain.TextureFilter = TextureFilterEnum.Nearest;
        _terrain.Draw += DrawTerrain;
        _land.Draw += DrawLand;
        _rivers.Draw += DrawRivers;
        _geometry.Draw += DrawGeometry;
        _labels.Draw += DrawLabels;
        _paths.Draw += DrawPaths;
        _camps.Draw += DrawCamps;
        _people.Draw += DrawPeople;
        foreach (CanvasItem layer in new CanvasItem[] { _terrain, _land, _rivers, _paths, _geometry, _labels, _camps, _people })
        {
            AddChild(layer);
            (layer as Control)?.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        Resized += () =>
        {
            Camera?.Resize(Size.X, Size.Y);
            Redraw();
        };
    }

    /// <summary>Shows a different world, fitted, with nothing selected or cached from the last one.</summary>
    public void Attach(IWorldHost host)
    {
        _host = host;
        _texture = null;
        _press = null;
        _dragging = false;
        (Selected, SelectedPerson, SelectedCamp, SelectedHousehold) = (null, null, null, null);
        _scene.Clear();
        (_figures, _fraction, _replay, _route) = ([], null, null, null);
        Camera = new MapCamera(host.Current.WidthCells, host.Current.HeightCells);
        Camera.Resize(Size.X, Size.Y);
        Refresh();
        Present(null, null);
    }

    /// <summary>Rebuilds the terrain image if the latest committed terrain differs from the one shown.</summary>
    public bool Refresh()
    {
        if (_host?.Current is not { } view || (_texture is not null && _textureRevision == view.TerrainRevision))
        {
            return false;
        }

        (byte[] rgba, BiomeKeys) = TerrainPalette.BuildImage(view);
        using var image = Image.CreateFromData(
            view.WidthCells, view.HeightCells, false, Image.Format.Rgba8, rgba);
        _texture = ImageTexture.CreateFromImage(image);
        _textureRevision = view.TerrainRevision;
        _network = new RiverNetwork(view.Rivers);
        _riversScale = 0;
        Redraw();
        return true;
    }

    /// <summary>Shows people at a part of the last completed hour, or at committed positions. Call once per frame.</summary>
    /// <param name="replay">One person's walk to show again instead, or null.</param>
    public void Present(double? fraction, WalkReplay? replay)
    {
        if (_host?.Current is not { } view || Camera is null)
        {
            return;
        }

        bool changed = ReadScene(view);
        bool wasMoving = _replay is not null || (_fraction is not null && _scene.HasWalks);
        (_fraction, _replay) = (fraction, replay);
        if (changed || wasMoving || replay is not null || (fraction is not null && _scene.HasWalks))
        {
            _figures = _scene.Figures(fraction, replay);
            _people.QueueRedraw();
        }

        if (!changed)
        {
            return;
        }

        if (SelectedPerson is { } person && !view.TryPerson(person, out _))
        {
            SelectedPerson = null;
        }

        ReadRoute(view);
        _geometry.QueueRedraw();
        RedrawScene();
    }

    /// <summary>The middle of the figure that shows a person, in the control's pixels, or null if none does.</summary>
    public Vector2? FigureCentre(ulong id) => Camera is { IsLocal: true }
        && _figures.FirstOrDefault(f => f.Ids.Contains(id)) is { } figure ? FigureRect(figure).GetCenter() : null;

    public void ClearSelection() => Select(null, null, null, null);

    public void SelectPerson(ulong id) => Select(null, id, null, null);

    public void SelectCamp(ulong id) => Select(null, null, id, null);

    public void SelectHousehold(ulong id) => Select(null, null, null, id);

    /// <summary>Brings a walk into view at local zoom, unless all of it can be seen already.</summary>
    /// <param name="at">Kept in view if the walk is too long to fit.</param>
    public void ShowWalk(IReadOnlyCollection<PointCm> points, PointCm at)
    {
        const float Margin = 48;
        const double LargestScale = 160;
        if (Camera is null)
        {
            return;
        }

        if (Camera.IsLocal && points.Append(at).All(p => new Rect2(Vector2.Zero, Size).Grow(-Margin).HasPoint(ScreenPoint(p.XCm, p.YCm))))
        {
            return;
        }

        long left = points.Append(at).Min(p => p.XCm);
        long right = points.Append(at).Max(p => p.XCm);
        long top = points.Append(at).Min(p => p.YCm);
        long bottom = points.Append(at).Max(p => p.YCm);
        double cells = (double)Math.Max(1, Math.Max(right - left, bottom - top)) / WorldScale.CmPerCell;
        double wanted = Math.Min(Size.X, Size.Y) / 2 / cells;
        bool fits = wanted >= MapCamera.LocalPixelsPerCell;
        Camera.LookAt(
            (fits ? (left + right) / 2.0 : at.XCm) / WorldScale.CmPerCell,
            (fits ? (top + bottom) / 2.0 : at.YCm) / WorldScale.CmPerCell,
            Math.Max(Math.Clamp(wanted, MapCamera.LocalPixelsPerCell, LargestScale), Camera.FitPixelsPerCell * 1.25));
        Redraw();
    }

    private void Select((int Column, int Row)? cell, ulong? person, ulong? camp, ulong? household)
    {
        (Selected, SelectedPerson, SelectedCamp, SelectedHousehold) = (cell, person, camp, household);
        if (_host is not null)
        {
            ReadRoute(_host.Current);
        }

        _geometry.QueueRedraw();
        RedrawScene();
    }

    private void ReadRoute(IWorldView view) =>
        _route = SelectedPerson is { } id && view.TryPerson(id, out PersonView? person) ? person.Walk : null;

    private bool ReadScene(IWorldView view)
    {
        (int left, int top, int right, int bottom) = Camera!.VisibleCells();
        return _scene.Update(
            view, Camera.IsLocal ? BoundsCm.OfCells(left, top, right, bottom)
                : BoundsCm.OfCells(0, 0, view.WidthCells, view.HeightCells), Camera.IsLocal);
    }

    public void PanBy(Vector2 pixels)
    {
        Camera?.Pan(pixels.X, pixels.Y);
        Redraw();
    }

    public void ZoomAt(Vector2 position, double factor)
    {
        Camera?.ZoomAt(position.X, position.Y, factor);
        Redraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true } wheel:
                ZoomAt(wheel.Position, Math.Pow(WheelZoom, wheel.Factor > 0 ? wheel.Factor : 1));
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true } wheel:
                ZoomAt(wheel.Position, Math.Pow(WheelZoom, wheel.Factor > 0 ? -wheel.Factor : -1));
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press:
                _press = press.Position;
                _dragging = false;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                if (_press is { } clicked && !_dragging)
                {
                    SelectAt(clicked);
                }

                _press = null;
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Middle) != 0:
                PanBy(motion.Relative);
                break;
            case InputEventMouseMotion motion when _press is { } start && (motion.ButtonMask & MouseButtonMask.Left) != 0:
                if (_dragging)
                {
                    PanBy(motion.Relative);
                }
                else if (motion.Position.DistanceTo(start) > DragThreshold)
                {
                    _dragging = true;
                    PanBy(motion.Position - start);
                }

                break;
            case InputEventMagnifyGesture magnify when magnify.Factor > 0:
                ZoomAt(magnify.Position, magnify.Factor);
                break;
            default:
                return;
        }

        AcceptEvent();
    }

    /// <summary>
    /// People come before camps, and camps before terrain. Controls above the map took their own clicks already. A
    /// click in the margin leaves the selection alone.
    /// </summary>
    private void SelectAt(Vector2 position)
    {
        if (_host is null || Camera is null)
        {
            return;
        }

        if (ReadScene(_host.Current))
        {
            _figures = _scene.Figures(_fraction, _replay);
        }

        if (Picking.Nearest(_figures.Select(f => Box(f.Ids[0], FigureRect(f))), position.X, position.Y) is { } person)
        {
            SelectPerson(person);
            return;
        }

        if (Picking.Nearest(_scene.Camps.Select(c => Box(c.Id, CampRect(c))), position.X, position.Y) is { } camp)
        {
            SelectCamp(camp);
            return;
        }

        (long x, long y) = Camera.ScreenToCm(position.X, position.Y);
        if (_host.Current.TryCellAtCm(x, y, out int column, out int row))
        {
            Select((column, row), null, null, null);
        }

        static HitBox Box(ulong id, Rect2 rect) =>
            new(id, rect.GetCenter().X, rect.GetCenter().Y, rect.Size.X + 4, rect.Size.Y + 4);
    }

    private void DrawTerrain()
    {
        if (_texture is null || Camera is null)
        {
            return;
        }

        // Only the visible texels are drawn, which keeps coordinates small on a large map at close zoom.
        (int left, int top, int right, int bottom) = Camera.VisibleCells();
        _terrain.DrawTextureRectRegion(
            _texture, ScreenRect(left, top, right, bottom), new Rect2(left, top, right - left, bottom - top));
    }

    private void DrawLand()
    {
        if (_host is null || Camera is not { IsLocal: true })
        {
            return;
        }

        foreach (ThinWood wood in _scene.ThinWoods)
        {
            LandPainter.DrawThinWood(
                _land, ScreenRect(wood.Column, wood.Row, wood.Column + 1, wood.Row + 1),
                wood.Row * _host.Current.WidthCells + wood.Column, wood.Lost);
        }

        foreach (FieldView field in _scene.Fields)
        {
            LandPainter.DrawField(_land, ScreenRect(field.Column, field.Row, field.Column + 1, field.Row + 1), field.Field);
        }
    }

    private void DrawGeometry()
    {
        if (_host is null || Camera is null)
        {
            return;
        }

        if (SelectedHousehold is { } household && _scene.Fields.FirstOrDefault(f => f.Field.HouseholdId == household) is { } owned)
        {
            Outline(owned.Column, owned.Row);
        }

        if (Selected is var (column, row))
        {
            Outline(column, row);
        }

        void Outline(int column, int row)
        {
            // Drawn inside the cell so that a cell on the map edge keeps its whole outline.
            Rect2 cell = ScreenRect(column, row, column + 1, row + 1);
            float width = Mathf.Clamp(cell.Size.X / 8, 1, 3);
            _geometry.DrawRect(cell.Grow(-width / 2), Colors.White, false, width);
            if (cell.Size.X >= 16)
            {
                _geometry.DrawRect(cell.Grow(-width * 1.5f), OutlineColour, false, width);
            }
        }
    }

    /// <summary>
    /// Draws every visible river as one triangle list: dry beds, then seasonal streams, then permanent rivers.
    /// </summary>
    private void DrawRivers()
    {
        if (Camera is null)
        {
            return;
        }

        _rivers.Position = Vector2.Zero;
        _riversBuilt = new Rect2(Vector2.Zero, Size).Grow(RiverMargin);
        _riversScale = Camera.PixelsPerCell;
        _riversOrigin = Camera.CellToScreen(0, 0);

        _ribbon.Clear();
        foreach (RiverRegime regime in new[] { RiverRegime.DryBed, RiverRegime.Seasonal, RiverRegime.Permanent })
        {
            _ribbon.Begin(Color.Color8(
                (byte)(RiverStyle.Rgb(regime) >> 16), (byte)(RiverStyle.Rgb(regime) >> 8 & 0xFF),
                (byte)(RiverStyle.Rgb(regime) & 0xFF)), RiverStyle.Pattern(regime, _riversScale));
            foreach (int index in _network.OfRegime(regime))
            {
                AddReach(index);
            }
        }

        _ribbon.DrawOn(_rivers.GetCanvasItem());
    }

    /// <summary>
    /// Curves the river through the middle of each segment, bending inside the cell between them. The curve stays in
    /// the cells that the river really crosses. A tributary bends into the river it joins.
    /// </summary>
    private void AddReach(int index)
    {
        RiverNetwork.Reach reach = _network.Reaches[index];
        Vector2 start = ScreenPoint(reach.River.X1Cm, reach.River.Y1Cm);
        Vector2 end = ScreenPoint(reach.River.X2Cm, reach.River.Y2Cm);
        // A curve reaches at most half a segment beyond its own, and no river is a cell wide.
        if (!_riversBuilt.Grow((float)Math.Max(2 * _riversScale, 16)).Intersects(new Rect2(start, Vector2.Zero).Expand(end), true)
            || !RiverStyle.IsVisible(reach.River, _riversScale))
        {
            return;
        }

        double width = RiverStyle.WidthPixels(reach.River, _riversScale);
        Vector2 middle = (start + end) / 2;
        double mouth = reach.ToMouthCells * _riversScale;
        double half = RiverNetwork.LengthCells(reach.River) * _riversScale / 2;
        if (reach.Main != RiverNetwork.None)
        {
            RiverSegment above = _network.Reaches[reach.Main].River;
            double joint = (width + RiverStyle.WidthPixels(above, _riversScale)) / 2;
            _ribbon.Add(Middle(above), start, middle, 0.5, 1, joint, width, mouth + 2 * half, mouth + half,
                capStart: !Continues(above, reach.River));
        }
        else
        {
            _ribbon.Add(start, middle, middle, 0, 1, width, width, mouth + 2 * half, mouth + half, capStart: true);
        }

        if (reach.Downstream == RiverNetwork.None)
        {
            _ribbon.Add(middle, middle, end, 0, 1, width, width, mouth + half, mouth, capEnd: true);
            return;
        }

        RiverNetwork.Reach below = _network.Reaches[reach.Downstream];
        if (below.Main == index)
        {
            double joint = (width + RiverStyle.WidthPixels(below.River, _riversScale)) / 2;
            _ribbon.Add(middle, end, Middle(below.River), 0, 0.5, width, joint, mouth + half, mouth,
                capEnd: !Continues(below.River, reach.River));
        }
        else
        {
            double onward = RiverNetwork.LengthCells(below.River) * _riversScale / 2;
            _ribbon.Add(middle, end, Middle(below.River), 0, 0.5, width, width, mouth + half, mouth);
            _ribbon.Add(middle, end, Middle(below.River), 0.5, 1, width, width, mouth, mouth - onward, capEnd: true);
        }

        Vector2 Middle(RiverSegment river) =>
            (ScreenPoint(river.X1Cm, river.Y1Cm) + ScreenPoint(river.X2Cm, river.Y2Cm)) / 2;

        bool Continues(RiverSegment other, RiverSegment river) =>
            other.Regime == river.Regime && RiverStyle.IsVisible(other, _riversScale);
    }

    private void DrawLabels()
    {
        if (_host is null || Camera is null || Camera.PixelsPerCell < LabelPixelsPerCell)
        {
            return;
        }

        // Camps with the label below them, paths and the selected route need the room.
        Dictionary<(int, int), ulong> owners = _scene.Fields.ToDictionary(f => (f.Column, f.Row), f => f.Field.HouseholdId);
        HashSet<(long Column, long Row)> used =
        [
            .. _scene.Camps.SelectMany(camp => new[] { ((long)camp.Column, (long)camp.Row), (camp.Column, camp.Row + 1L) }),
            .. _scene.Paths.SelectMany(path => new[] { path.From, path.To }).Concat(_route?.Route ?? [])
                .Select(point => (point.XCm / WorldScale.CmPerCell, point.YCm / WorldScale.CmPerCell)),
        ];
        Font font = GetThemeDefaultFont();
        (int left, int top, int right, int bottom) = Camera.VisibleCells();
        for (int row = top; row < bottom; row++)
        {
            for (int column = left; column < right; column++)
            {
                if (used.Contains((column, row)) || !_host.Current.TryCell(column, row, out CellView cell))
                {
                    continue;
                }

                // Above the middle, where rivers cross between cell centres, but always in the visible part.
                Rect2 whole = ScreenRect(column, row, column + 1, row + 1);
                Rect2 rect = whole.Intersection(new Rect2(Vector2.Zero, Size));
                if (rect.Size.X < LabelPixelsPerCell || rect.Size.Y < 2 * LabelFontSize)
                {
                    continue;
                }

                float y = Mathf.Clamp(
                    whole.Position.Y + whole.Size.Y * 0.25f, rect.Position.Y + 1.5f * LabelFontSize, rect.End.Y - 8);
                var baseline = new Vector2(rect.Position.X, y);
                string text = owners.TryGetValue((column, row), out ulong owner) ? $"Field {owner}" : CellReadout.Name(cell.BiomeKey);
                _labels.DrawStringOutline(
                    font, baseline, text, HorizontalAlignment.Center, rect.Size.X, LabelFontSize, 5, OutlineColour);
                _labels.DrawString(
                    font, baseline, text, HorizontalAlignment.Center, rect.Size.X, LabelFontSize, Colors.White);
            }
        }
    }

    /// <summary>
    /// Draws trodden earth between cell centres. It wanders a little, and the same way every time, but its ends stay on
    /// the centres so that edges join.
    /// </summary>
    private void DrawPaths()
    {
        const int Steps = 14;
        if (Camera is null || _scene.Paths.Count == 0)
        {
            return;
        }

        float width = (float)Math.Clamp(Camera.PixelsPerCell * 0.085, 4, 20);
        List<Vector2[]> lines = [.. _scene.Paths.Select(Line)];
        foreach ((Color colour, float thickness) in PathStrokes(width))
        {
            DrawAll(colour, thickness);
        }

        // Footprints show from close up.
        if (width < 7)
        {
            return;
        }

        foreach (Vector2[] line in lines)
        {
            for (int i = 1; i < line.Length; i++)
            {
                Vector2 along = (line[i] - line[i - 1]).Normalized();
                Vector2 side = along.Orthogonal() * width * (i % 2 == 0 ? 0.2f : -0.2f);
                _paths.DrawCircle((line[i] + line[i - 1]) / 2 + side, width * 0.09f, Color.FromHtml("6b4826"), true, -1, true);
            }
        }

        void DrawAll(Color colour, float thickness)
        {
            foreach (Vector2[] line in lines)
            {
                _paths.DrawPolyline(line, colour, thickness, true);
                _paths.DrawCircle(line[0], thickness / 2, colour, true, -1, true);
                _paths.DrawCircle(line[^1], thickness / 2, colour, true, -1, true);
            }
        }

        Vector2[] Line(WearRow wear)
        {
            Vector2 from = ScreenPoint(wear.From.XCm, wear.From.YCm);
            Vector2 to = ScreenPoint(wear.To.XCm, wear.To.YCm);
            Vector2 across = (to - from).Normalized().Orthogonal() * width * 0.3f;
            float phase = (wear.LowCell * 31L + wear.HighCell * 17L) % 628 / 100f;
            return [.. Enumerable.Range(0, Steps + 1).Select(i =>
            {
                float part = (float)i / Steps;
                float sway = Mathf.Sin(part * 9 + phase) * Mathf.Sin(part * Mathf.Pi);
                return from.Lerp(to, part) + across * sway;
            })];
        }
    }

    public static void DrawPathSwatch(Control swatch)
    {
        foreach ((Color colour, float thickness) in PathStrokes(6))
        {
            swatch.DrawRect(new Rect2(0, (swatch.Size.Y - thickness) / 2, swatch.Size.X, thickness), colour);
        }
    }

    /// <summary>A dark edge, bare earth and a paler worn middle, from below.</summary>
    private static (Color Colour, float Width)[] PathStrokes(float width) =>
    [
        (Color.FromHtml("6a4826"), width + Mathf.Clamp(width * 0.2f, 1.5f, 3)),
        (Color.FromHtml("a87a45"), width),
        (Color.FromHtml("c79d66"), width * 0.5f),
    ];

    private void DrawCamps()
    {
        if (Camera is null)
        {
            return;
        }

        foreach (CampRow camp in _scene.Camps)
        {
            Rect2 rect = CampRect(camp);
            if (!rect.Intersects(new Rect2(Vector2.Zero, Size)))
            {
                continue;
            }

            if (camp.Id == SelectedCamp)
            {
                DrawRing(_camps, rect.GetCenter() + new Vector2(0, rect.Size.Y * 0.18f), rect.Size * new Vector2(0.56f, 0.44f));
            }

            DrawIcon(_camps, MapIcons.Camp, rect);
            string text = $"Camp, {camp.Residents} {(camp.Residents == 1 ? "person" : "people")}";
            float y = Camera.IsLocal ? rect.GetCenter().Y + ResidentsBelow + LabelFontSize + 10
                : rect.Position.Y > 1.5f * LabelFontSize ? rect.Position.Y - 5 : rect.End.Y + LabelFontSize;
            DrawText(_camps, text, new Vector2(rect.GetCenter().X, y));
        }
    }

    private void DrawPeople()
    {
        if (Camera is not { IsLocal: true })
        {
            return;
        }

        DrawRoute();
        foreach (Figure figure in _figures.OrderBy(f => f.YCm))
        {
            Rect2 rect = FigureRect(figure);
            if (!rect.Intersects(new Rect2(Vector2.Zero, Size)))
            {
                continue;
            }

            bool isSelected = SelectedPerson is { } person && figure.Ids.Contains(person);
            if (isSelected)
            {
                DrawRing(_people, new Vector2(rect.GetCenter().X, rect.End.Y - rect.Size.Y * 0.09f),
                    new Vector2(rect.Size.X * 0.5f + 4, rect.Size.Y * 0.2f + 2));
            }

            DrawIcon(_people, IconOf(figure), rect);
            if (figure.Ids.Count > 1)
            {
                DrawBadge(figure.Ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), rect);
            }

            if (isSelected)
            {
                // Below the camp's own label, if they are in camp.
                int line = figure.CampId is null ? 1 : 2;
                DrawText(_people, $"Person {SelectedPerson}", new Vector2(rect.GetCenter().X, rect.End.Y + line * (LabelFontSize + 6)));
            }
        }
    }

    /// <summary>The selected walker's whole route, with a ring at its far end.</summary>
    private void DrawRoute()
    {
        if (_route is not { } walk)
        {
            return;
        }

        // A finished trip stays as a fainter trace until midnight.
        float strength = walk.Remaining.IsEmpty ? 0.7f : 1;
        Color light = Color.FromHtml("fff3a8") with { A = strength };
        Color dark = OutlineColour with { A = 0.7f * strength };
        for (int i = 1; i < walk.Route.Length; i++)
        {
            Vector2 from = ScreenPoint(walk.Route[i - 1].XCm, walk.Route[i - 1].YCm);
            Vector2 to = ScreenPoint(walk.Route[i].XCm, walk.Route[i].YCm);
            if (new Rect2(Vector2.Zero, Size).Grow(16).Intersects(new Rect2(from, Vector2.Zero).Expand(to), true))
            {
                _people.DrawDashedLine(from, to, dark, 5, 8, true, true);
                _people.DrawDashedLine(from, to, light, 2.5f, 8, true, true);
            }
        }

        Vector2 end = ScreenPoint(walk.Route[^1].XCm, walk.Route[^1].YCm);
        float radius = (float)Math.Clamp(Camera!.PixelsPerCell * 0.12, 6, 22);
        _people.DrawArc(end, radius, 0, Mathf.Tau, 40, dark, 5, true);
        _people.DrawArc(end, radius, 0, Mathf.Tau, 40, light, 2.5f, true);
    }

    private static MapIcon IconOf(Figure figure) =>
        figure.Ids.Count > 1 ? MapIcons.Group : figure.CampId is null ? MapIcons.Walker : MapIcons.Person;

    /// <summary>Feet on the position, except that people in a camp stand in front of its tents.</summary>
    private Rect2 FigureRect(Figure figure)
    {
        float height = FigureHeight;
        MapIcon icon = IconOf(figure);
        var size = new Vector2(Mathf.Round(height * icon.Width / icon.Height), height);
        (double x, double y) = Camera!.CellToScreen(figure.XCm / WorldScale.CmPerCell, figure.YCm / WorldScale.CmPerCell);
        var feet = new Vector2((float)x, (float)y);
        if (figure.CampId is not null)
        {
            feet.Y += ResidentsBelow;
        }

        return new Rect2(feet - new Vector2(size.X / 2, size.Y * 0.91f), size);
    }

    private float FigureHeight => Mathf.Round((float)Math.Clamp(18 + Camera!.PixelsPerCell * 0.11, 19, 44));

    /// <summary>How far below a camp's centre its residents stand.</summary>
    private float ResidentsBelow => CampSize.Y * 0.42f + FigureHeight;

    private Rect2 CampRect(CampRow camp) => new(ScreenPoint(camp.XCm, camp.YCm) - CampSize / 2, CampSize);

    private Vector2 CampSize
    {
        get
        {
            // A symbol on the fitted map. Close up it must not hide the cells around it.
            float width = Camera!.IsLocal ? Mathf.Round((float)Math.Clamp(Camera.PixelsPerCell * 0.55, 26, 150)) : 38;
            return new Vector2(width, Mathf.Round(width * MapIcons.Camp.Height / MapIcons.Camp.Width));
        }
    }

    private void DrawIcon(Control layer, MapIcon icon, Rect2 rect)
    {
        int width = Mathf.Max(1, Mathf.RoundToInt(rect.Size.X * GetWindow().ContentScaleFactor));
        layer.DrawTextureRect(_icons.Texture(icon, width), new Rect2(rect.Position.Round(), rect.Size), false);
    }

    private static void DrawRing(Control layer, Vector2 centre, Vector2 radii)
    {
        Vector2[] ring = [.. Enumerable.Range(0, 49).Select(i => centre + Vector2.Right.Rotated(Mathf.Tau * i / 48) * radii)];
        layer.DrawPolyline(ring, OutlineColour, 5, true);
        layer.DrawPolyline(ring, Color.FromHtml("fff3a8"), 2.5f, true);
    }

    /// <summary>A count at the right of a group.</summary>
    private void DrawBadge(string text, Rect2 rect)
    {
        const int FontSize = 13;
        Font font = GetThemeDefaultFont();
        float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X + 10;
        var badge = new Rect2(new Vector2(rect.End.X - 2, rect.GetCenter().Y - 9).Round(), new Vector2(width, 18));
        _people.DrawStyleBox(new StyleBoxFlat
        {
            BgColor = OutlineColour, BorderColor = Color.FromHtml("fbf3dc"), CornerRadiusTopLeft = 9, CornerRadiusTopRight = 9,
            CornerRadiusBottomLeft = 9, CornerRadiusBottomRight = 9, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1,
            BorderWidthBottom = 1,
        }, badge);
        _people.DrawString(font, badge.Position + new Vector2(5, 14), text, HorizontalAlignment.Left, -1, FontSize, Colors.White);
    }

    private void DrawText(Control layer, string text, Vector2 baselineCentre)
    {
        Font font = GetThemeDefaultFont();
        float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, LabelFontSize).X;
        Vector2 at = (baselineCentre - new Vector2(width / 2, 0)).Round();
        layer.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, LabelFontSize, 5, OutlineColour);
        layer.DrawString(font, at, text, HorizontalAlignment.Left, -1, LabelFontSize, Colors.White);
    }

    private Vector2 ScreenPoint(long xCm, long yCm)
    {
        (double x, double y) = Camera!.CmToScreen(xCm, yCm);
        return new Vector2((float)x, (float)y);
    }

    private Rect2 ScreenRect(int left, int top, int right, int bottom)
    {
        (double x1, double y1) = Camera!.CellToScreen(left, top);
        (double x2, double y2) = Camera.CellToScreen(right, bottom);
        return new Rect2((float)x1, (float)y1, (float)(x2 - x1), (float)(y2 - y1));
    }

    private void RedrawScene()
    {
        _land.QueueRedraw();
        _labels.QueueRedraw();
        _paths.QueueRedraw();
        _camps.QueueRedraw();
        _people.QueueRedraw();
    }

    private void Redraw()
    {
        _terrain.QueueRedraw();
        _geometry.QueueRedraw();
        RedrawScene();
        if (Camera is not null && Camera.PixelsPerCell == _riversScale)
        {
            (double x, double y) = Camera.CellToScreen(0, 0);
            var moved = new Vector2((float)(x - _riversOrigin.X), (float)(y - _riversOrigin.Y));
            if (_riversBuilt.Encloses(new Rect2(-moved, Size)))
            {
                _rivers.Position = moved;
                return;
            }
        }

        _rivers.QueueRedraw();
    }

    private static Control Layer(string name) => new() { Name = name, MouseFilter = MouseFilterEnum.Ignore };

    /// <summary>Collects tapering curved lines with soft edges, solid or broken, for one draw call.</summary>
    private sealed class Ribbon
    {
        private readonly List<Vector2> _points = [];
        private readonly List<Color> _colours = [];
        private readonly List<int> _indices = [];
        private Color _colour;
        private double _dash;
        private double _period;

        public void Clear()
        {
            _points.Clear();
            _colours.Clear();
            _indices.Clear();
        }

        public void Begin(Color colour, (double Dash, double Gap) pattern)
        {
            _colour = colour;
            _dash = pattern.Dash;
            _period = pattern.Gap > 0 ? pattern.Dash + pattern.Gap : 0;
        }

        /// <summary>
        /// Adds the quadratic curve from a to c with control point b, between two curve parameters. Widths and
        /// distances to the river mouth are given at those parameters, in pixels. Broken lines have no caps.
        /// </summary>
        public void Add(
            Vector2 a, Vector2 b, Vector2 c, double from, double to, double widthFrom, double widthTo,
            double distanceFrom, double distanceTo, bool capStart = false, bool capEnd = false)
        {
            var curve = new Curve(a, b, c, from, to, widthFrom, widthTo);
            if (_period == 0)
            {
                Strip(curve, 0, 1);
                if (capStart)
                {
                    Cap(curve, 0, -1);
                }

                if (capEnd)
                {
                    Cap(curve, 1, 1);
                }

                return;
            }

            double length = distanceFrom - distanceTo;
            for (double dash = Math.Floor(distanceTo / _period) * _period; length > 0 && dash < distanceFrom; dash += _period)
            {
                double first = Math.Max((distanceFrom - dash - _dash) / length, 0);
                double last = Math.Min((distanceFrom - dash) / length, 1);
                if (last > first)
                {
                    Strip(curve, first, last);
                }
            }
        }

        public void DrawOn(Rid item)
        {
            if (_indices.Count > 0)
            {
                RenderingServer.CanvasItemAddTriangleArray(item, _indices.ToArray(), _points.ToArray(), _colours.ToArray());
            }
        }

        private void Strip(Curve curve, double first, double last)
        {
            // Enough steps that a bend stays round when it is large on screen. A straight part needs one.
            float bend = (curve.A - 2 * curve.B + curve.C).Length();
            int steps = bend < 0.5f ? 1 : Math.Clamp((int)Math.Ceiling(Math.Sqrt(bend) * (last - first)), 1, 16);
            for (int i = 0; i <= steps; i++)
            {
                (Vector2 point, Vector2 along, double width) = curve.At(first + (last - first) * i / steps);
                Vector2 across = along.Orthogonal();
                float inner = (float)Math.Max(width / 2 - 0.5, 0);
                float outer = (float)width / 2 + 0.5f;
                Color solid = _colour with { A = (float)Math.Min(width, 1) };
                Color clear = _colour with { A = 0 };
                int at = _points.Count;
                Point(point - across * outer, clear);
                Point(point - across * inner, solid);
                Point(point + across * inner, solid);
                Point(point + across * outer, clear);
                for (int side = 0; i < steps && side < 3; side++)
                {
                    int corner = at + side;
                    Triangle(corner, corner + 1, corner + 4);
                    Triangle(corner + 1, corner + 5, corner + 4);
                }
            }
        }

        private void Cap(Curve curve, double t, float direction)
        {
            (Vector2 point, Vector2 along, double width) = curve.At(t);
            if (width < 2)
            {
                return;
            }

            float inner = (float)width / 2 - 0.5f;
            Color clear = _colour with { A = 0 };
            int steps = Math.Clamp((int)width, 4, 24);
            int centre = _points.Count;
            Point(point, _colour);
            for (int i = 0; i <= steps; i++)
            {
                Vector2 outward = (along * direction).Rotated(Mathf.Pi * ((float)i / steps - 0.5f));
                int at = _points.Count;
                Point(point + outward * inner, _colour);
                Point(point + outward * (inner + 1), clear);
                if (i < steps)
                {
                    Triangle(centre, at, at + 2);
                    Triangle(at, at + 1, at + 2);
                    Triangle(at + 1, at + 3, at + 2);
                }
            }
        }

        private void Point(Vector2 position, Color colour)
        {
            _points.Add(position);
            _colours.Add(colour);
        }

        private void Triangle(int first, int second, int third)
        {
            _indices.Add(first);
            _indices.Add(second);
            _indices.Add(third);
        }

        private readonly record struct Curve(
            Vector2 A, Vector2 B, Vector2 C, double From, double To, double WidthFrom, double WidthTo)
        {
            /// <summary>The position, unit direction and width at a fraction of the part drawn.</summary>
            public (Vector2 Point, Vector2 Along, double Width) At(double fraction)
            {
                float t = (float)(From + (To - From) * fraction);
                Vector2 first = A.Lerp(B, t);
                Vector2 second = B.Lerp(C, t);
                Vector2 along = first == second ? C - A : second - first;
                return (first.Lerp(second, t), along.Normalized(), WidthFrom + (WidthTo - WidthFrom) * fraction);
            }
        }
    }
}
