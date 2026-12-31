using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Draws the committed world and turns pointer input into camera moves and terrain selection.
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

    // Terrain, rivers, geometry and labels are separate so that each redraws as one canvas item.
    private readonly Control _terrain = Layer("Terrain");
    private readonly Node2D _rivers = new() { Name = "Rivers" };
    private readonly Control _geometry = Layer("Geometry");
    private readonly Control _labels = Layer("Labels");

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

    public (int Column, int Row)? Selected { get; private set; }

    public IReadOnlySet<string> BiomeKeys { get; private set; } = new HashSet<string>();

    /// <summary>The kinds of river in the whole world, whether or not this zoom shows them.</summary>
    public IReadOnlySet<RiverRegime> RiverRegimes => _network.Regimes;

    /// <summary>The river that starts in a cell of the drawn terrain, from a lookup built once per revision.</summary>
    public RiverSegment? RiverFrom(int column, int row) => _network.RiverFrom(column, row);

    public override void _Ready()
    {
        _terrain.TextureFilter = TextureFilterEnum.Nearest;
        _terrain.Draw += DrawTerrain;
        _rivers.Draw += DrawRivers;
        _geometry.Draw += DrawGeometry;
        _labels.Draw += DrawLabels;
        foreach (CanvasItem layer in new CanvasItem[] { _terrain, _rivers, _geometry, _labels })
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
        Selected = null;
        Camera = new MapCamera(host.Current.WidthCells, host.Current.HeightCells);
        Camera.Resize(Size.X, Size.Y);
        Refresh();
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

    public void ClearSelection()
    {
        Selected = null;
        _geometry.QueueRedraw();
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
    /// Terrain is the only selectable layer so far. Entities, buildings and infrastructure come before it
    /// when they exist. A click in the margin leaves the selection alone.
    /// </summary>
    private void SelectAt(Vector2 position)
    {
        if (_host is null || Camera is null)
        {
            return;
        }

        (long x, long y) = Camera.ScreenToCm(position.X, position.Y);
        if (_host.Current.TryCellAtCm(x, y, out int column, out int row))
        {
            Selected = (column, row);
            _geometry.QueueRedraw();
        }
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

    private void DrawGeometry()
    {
        if (_host is null || Camera is null)
        {
            return;
        }

        if (Selected is var (column, row))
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

        Font font = GetThemeDefaultFont();
        (int left, int top, int right, int bottom) = Camera.VisibleCells();
        for (int row = top; row < bottom; row++)
        {
            for (int column = left; column < right; column++)
            {
                if (!_host.Current.TryCell(column, row, out CellView cell))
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
                string text = CellReadout.Name(cell.BiomeKey);
                _labels.DrawStringOutline(
                    font, baseline, text, HorizontalAlignment.Center, rect.Size.X, LabelFontSize, 5, OutlineColour);
                _labels.DrawString(
                    font, baseline, text, HorizontalAlignment.Center, rect.Size.X, LabelFontSize, Colors.White);
            }
        }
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

    private void Redraw()
    {
        _terrain.QueueRedraw();
        _geometry.QueueRedraw();
        _labels.QueueRedraw();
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
