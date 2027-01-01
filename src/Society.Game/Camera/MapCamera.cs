using Society.Simulation;

namespace Society.Game;

/// <summary>
/// Maps world centimetres to logical pixels in the map viewport. Has no Godot types so that the
/// tests can compile it. Calculates in doubles to keep large maps aligned at close zoom.
/// </summary>
public sealed class MapCamera
{
    public const double MaxPixelsPerCell = 800;

    /// <summary>The scale from which people and paths are shown, if it is closer than the fitted map.</summary>
    public const double LocalPixelsPerCell = 12;

    private readonly double _widthCells;
    private readonly double _heightCells;
    private double _viewWidth = 1;
    private double _viewHeight = 1;

    // The world position at the middle of the viewport, in cells.
    private double _centreX;
    private double _centreY;

    public MapCamera(int widthCells, int heightCells)
    {
        WorldScale.ValidateDimensions(widthCells, heightCells);
        _widthCells = widthCells;
        _heightCells = heightCells;
        PixelsPerCell = FitPixelsPerCell;
        Clamp();
    }

    public double PixelsPerCell { get; private set; }

    /// <summary>The minimum zoom, which shows the whole world.</summary>
    public double FitPixelsPerCell => Math.Min(_viewWidth / _widthCells, _viewHeight / _heightCells);

    public bool IsLocal => PixelsPerCell >= LocalPixelsPerCell && PixelsPerCell > FitPixelsPerCell;

    public double MaximumPixelsPerCell => Math.Max(MaxPixelsPerCell, FitPixelsPerCell);

    /// <summary>Keeps a fitted world fitted, and otherwise keeps the scale and centre.</summary>
    public void Resize(double width, double height)
    {
        bool fitted = PixelsPerCell <= FitPixelsPerCell;
        _viewWidth = Math.Max(1, width);
        _viewHeight = Math.Max(1, height);
        PixelsPerCell = fitted
            ? FitPixelsPerCell
            : Math.Clamp(PixelsPerCell, FitPixelsPerCell, MaximumPixelsPerCell);
        Clamp();
    }

    /// <summary>Moves the world with the pointer by a distance in logical pixels.</summary>
    public void Pan(double deltaX, double deltaY)
    {
        _centreX -= deltaX / PixelsPerCell;
        _centreY -= deltaY / PixelsPerCell;
        Clamp();
    }

    /// <summary>Changes scale while keeping the world position under the cursor, except at a clamped edge.</summary>
    public void ZoomAt(double cursorX, double cursorY, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "Zoom must be a positive number.");
        }

        double cellX = CellX(cursorX);
        double cellY = CellY(cursorY);
        PixelsPerCell = Math.Clamp(PixelsPerCell * factor, FitPixelsPerCell, MaximumPixelsPerCell);
        _centreX = cellX - (cursorX - _viewWidth / 2) / PixelsPerCell;
        _centreY = cellY - (cursorY - _viewHeight / 2) / PixelsPerCell;
        Clamp();
    }

    /// <summary>Centres a position, given in cells, at a scale kept within the limits.</summary>
    public void LookAt(double cellX, double cellY, double pixelsPerCell)
    {
        PixelsPerCell = Math.Clamp(pixelsPerCell, FitPixelsPerCell, MaximumPixelsPerCell);
        _centreX = cellX;
        _centreY = cellY;
        Clamp();
    }

    public (double X, double Y) CellToScreen(double cellX, double cellY) =>
        ((cellX - _centreX) * PixelsPerCell + _viewWidth / 2, (cellY - _centreY) * PixelsPerCell + _viewHeight / 2);

    public (double X, double Y) CmToScreen(long xCm, long yCm) =>
        CellToScreen((double)xCm / WorldScale.CmPerCell, (double)yCm / WorldScale.CmPerCell);

    /// <summary>
    /// The centimetre under a pixel position. Rounds down, so a position in the left or top margin is
    /// negative and the world view rejects it.
    /// </summary>
    public (long X, long Y) ScreenToCm(double x, double y) =>
        ((long)Math.Floor(CellX(x) * WorldScale.CmPerCell), (long)Math.Floor(CellY(y) * WorldScale.CmPerCell));

    /// <summary>The cells at least partly in view, as an inclusive start and exclusive end.</summary>
    public (int Left, int Top, int Right, int Bottom) VisibleCells() => (
        (int)Math.Clamp(Math.Floor(CellX(0)), 0, _widthCells),
        (int)Math.Clamp(Math.Floor(CellY(0)), 0, _heightCells),
        (int)Math.Clamp(Math.Ceiling(CellX(_viewWidth)), 0, _widthCells),
        (int)Math.Clamp(Math.Ceiling(CellY(_viewHeight)), 0, _heightCells));

    private double CellX(double x) => _centreX + (x - _viewWidth / 2) / PixelsPerCell;

    private double CellY(double y) => _centreY + (y - _viewHeight / 2) / PixelsPerCell;

    private void Clamp()
    {
        _centreX = ClampCentre(_centreX, _widthCells, _viewWidth / PixelsPerCell);
        _centreY = ClampCentre(_centreY, _heightCells, _viewHeight / PixelsPerCell);
    }

    private static double ClampCentre(double centre, double world, double visible) =>
        visible >= world ? world / 2 : Math.Clamp(centre, visible / 2, world - visible / 2);
}
