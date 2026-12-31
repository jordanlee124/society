using Society.Game;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

public class MapCameraTests
{
    [Theory]
    [InlineData(2, 2, 900, 600, 300)] // Limited by height.
    [InlineData(4, 1, 800, 600, 200)] // Limited by width.
    [InlineData(2, 2, 4000, 3000, 1500)] // The fit scale can exceed 800.
    [InlineData(4096, 4096, 512, 512, 0.125)]
    public void MinimumZoomFitsAndCentresTheWorld(int columns, int rows, double width, double height, double fit)
    {
        MapCamera camera = Create(columns, rows, width, height);
        camera.ZoomAt(1, 1, 0.001);

        Assert.Equal(fit, camera.PixelsPerCell, 9);
        AssertNear((width / 2, height / 2), camera.CellToScreen(columns / 2.0, rows / 2.0));
    }

    [Fact]
    public void MaximumZoomIsTheLargerOf800PixelsAndTheFitScale()
    {
        MapCamera ordinary = Create(512, 512, 900, 600);
        MapCamera large = Create(2, 2, 4000, 3000);
        ordinary.ZoomAt(450, 300, 1e9);
        large.ZoomAt(450, 300, 1e9);

        Assert.Equal(800, ordinary.PixelsPerCell);
        Assert.Equal(1500, large.PixelsPerCell);
    }

    [Theory]
    [InlineData(450, 300)]
    [InlineData(123.5, 456.25)]
    [InlineData(899, 1)]
    public void ZoomKeepsThePositionUnderTheCursor(double x, double y)
    {
        MapCamera camera = Create(512, 512, 900, 600);
        camera.ZoomAt(450, 300, 40);
        (long X, long Y) before = camera.ScreenToCm(x, y);

        camera.ZoomAt(x, y, 1.25);
        camera.ZoomAt(x, y, 1.25);

        (long X, long Y) after = camera.ScreenToCm(x, y);
        Assert.InRange(after.X - before.X, -1, 1);
        Assert.InRange(after.Y - before.Y, -1, 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidZoomIsRejected(double factor) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(2, 2, 900, 600).ZoomAt(0, 0, factor));

    [Fact]
    public void CornerClicksSelectCornerCellsAndMarginClicksSelectNothing()
    {
        // The 600 px world sits between 150 px margins.
        MapCamera camera = Create(2, 2, 900, 600);

        Assert.Equal((0, 0), Pick(camera, 150, 0));
        Assert.Equal((1, 0), Pick(camera, 749.9, 0));
        Assert.Equal((0, 1), Pick(camera, 150, 599.9));
        Assert.Equal((1, 1), Pick(camera, 749.9, 599.9));
        Assert.Equal((0, 0), Pick(camera, 449.9, 299.9));
        Assert.Equal((1, 1), Pick(camera, 450, 300));
        Assert.Null(Pick(camera, 149.9, 0));
        Assert.Null(Pick(camera, 750, 0));
        Assert.Null(Pick(camera, 450, -0.1));
        Assert.Null(Pick(camera, 450, 600));
    }

    [Fact]
    public void PanFollowsThePointerAndStopsAtTheWorldEdge()
    {
        MapCamera camera = Create(10, 10, 600, 600);
        camera.ZoomAt(300, 300, 4);
        (double x, double y) = camera.CellToScreen(5, 5);

        camera.Pan(30, -20);
        AssertNear((x + 30, y - 20), camera.CellToScreen(5, 5));

        camera.Pan(1e6, 1e6);
        AssertNear((0, 0), camera.CellToScreen(0, 0));
        camera.Pan(-1e6, -1e6);
        AssertNear((600, 600), camera.CellToScreen(10, 10));
    }

    [Fact]
    public void ADimensionSmallerThanTheViewportStaysCentred()
    {
        MapCamera camera = Create(10, 2, 600, 600);
        camera.ZoomAt(300, 300, 2);
        camera.Pan(50, 50);

        // 120 px per cell: the width pans and the 240 px height does not.
        AssertNear((-250, 180), camera.CellToScreen(0, 0));
    }

    [Fact]
    public void ResizeKeepsAFittedWorldFittedAndOtherwiseKeepsTheCentre()
    {
        MapCamera fitted = Create(2, 2, 900, 600);
        fitted.Resize(500, 800);
        Assert.Equal(250, fitted.PixelsPerCell);

        MapCamera zoomed = Create(100, 100, 600, 600);
        zoomed.ZoomAt(200, 300, 10);
        (long X, long Y) centre = zoomed.ScreenToCm(300, 300);
        zoomed.Resize(800, 400);
        Assert.Equal(60, zoomed.PixelsPerCell, 9);
        Assert.Equal(centre, zoomed.ScreenToCm(400, 200));
    }

    [Fact]
    public void VisibleCellsAreClippedToTheWorld()
    {
        MapCamera camera = Create(100, 100, 600, 600);
        Assert.Equal((0, 0, 100, 100), camera.VisibleCells());

        camera.ZoomAt(300, 300, 100);
        Assert.Equal((49, 49, 51, 51), camera.VisibleCells());
    }

    [Fact]
    public void PositionsRoundTripAtCloseZoomOnTheLargestMap()
    {
        MapCamera camera = Create(4096, 4096, 900, 600);
        camera.ZoomAt(0, 600, 1e9);
        camera.Pan(-1e9, -1e9);

        (double x, double y) = camera.CmToScreen(40_955_000, 40_955_000);
        (long xCm, long yCm) = camera.ScreenToCm(x, y);
        Assert.InRange(xCm - 40_955_000, -1, 1);
        Assert.InRange(yCm - 40_955_000, -1, 1);
    }

    private static MapCamera Create(int columns, int rows, double width, double height)
    {
        var camera = new MapCamera(columns, rows);
        camera.Resize(width, height);
        return camera;
    }

    private static (int, int)? Pick(MapCamera camera, double x, double y)
    {
        (long xCm, long yCm) = camera.ScreenToCm(x, y);
        return WorldFixtures.CreateTiny().Current.TryCellAtCm(xCm, yCm, out int column, out int row)
            ? (column, row)
            : null;
    }

    private static void AssertNear((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, 6);
        Assert.Equal(expected.Y, actual.Y, 6);
    }
}
