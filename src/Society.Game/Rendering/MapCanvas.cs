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

    private static readonly Color RiverColour = Color.FromHtml("1d4f80");
    private static readonly Color OutlineColour = Color.FromHtml("14181d");

    // Terrain, geometry and labels are separate so that each redraws as one canvas item.
    private readonly Control _terrain = Layer("Terrain");
    private readonly Control _geometry = Layer("Geometry");
    private readonly Control _labels = Layer("Labels");

    private IWorldHost? _host;
    private ImageTexture? _texture;
    private ulong _textureRevision;
    private Vector2? _press;
    private bool _dragging;

    /// <summary>Null until a world is attached.</summary>
    public MapCamera? Camera { get; private set; }

    public (int Column, int Row)? Selected { get; private set; }

    public IReadOnlySet<string> BiomeKeys { get; private set; } = new HashSet<string>();

    public override void _Ready()
    {
        _terrain.TextureFilter = TextureFilterEnum.Nearest;
        _terrain.Draw += DrawTerrain;
        _geometry.Draw += DrawGeometry;
        _labels.Draw += DrawLabels;
        foreach (Control layer in new[] { _terrain, _geometry, _labels })
        {
            AddChild(layer);
            layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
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

        DrawRivers(_host.Current.Rivers);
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

    private void DrawRivers(IReadOnlyList<RiverSegment> rivers)
    {
        float width = (float)Math.Clamp(Camera!.PixelsPerCell * 0.05, 1.5, 24);
        Rect2 visible = new Rect2(Vector2.Zero, Size).Grow(width);
        var points = new List<Vector2>();
        foreach (RiverSegment river in rivers)
        {
            Vector2 start = ScreenPoint(river.X1Cm, river.Y1Cm);
            Vector2 end = ScreenPoint(river.X2Cm, river.Y2Cm);
            var bounds = new Rect2(start, Vector2.Zero);
            if (visible.Intersects(bounds.Expand(end), true))
            {
                points.Add(start);
                points.Add(end);
            }
        }

        if (points.Count == 0)
        {
            return;
        }

        _geometry.DrawMultiline(points.ToArray(), RiverColour, width);
        if (width >= 3)
        {
            // Round the ends so that bends have no notch.
            foreach (Vector2 point in points.Distinct())
            {
                _geometry.DrawCircle(point, width / 2, RiverColour);
            }
        }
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
    }

    private static Control Layer(string name) => new() { Name = name, MouseFilter = MouseFilterEnum.Ignore };
}
