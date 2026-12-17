using MapEditor.Core.Theming;
using static MapEditor.Core.Theming.WindowPlacement;

namespace MapEditor.Core.Tests;

public sealed class WindowPlacementTests
{
    private static readonly WindowPlacement.Monitor Primary = new(new Bounds(0, 0, 1920, 1040), 1);
    private static readonly WindowPlacement.Monitor Secondary = new(new Bounds(-1600, 40, 1600, 860), 1);
    private static readonly WindowPlacement.Monitor HighDpi = new(new Bounds(1920, 0, 2560, 1400), 1.5);

    [Theory]
    // Restores a window on the primary monitor.
    [InlineData(false, 120, 70, 1200, 700, 120, 70, 1200, 700)]
    // Restores a window at a negative desktop position.
    [InlineData(false, -1480, 90, 1200, 700, -1480, 90, 1200, 700)]
    // Shifts a partly off-screen window into the work area.
    [InlineData(false, -1700, 30, 1200, 700, -1600, 40, 1200, 700)]
    // Shrinks an oversized window to the secondary work area.
    [InlineData(false, -1480, 60, 2100, 1200, -1600, 40, 1600, 860)]
    // Scales size at the target DPI without scaling the desktop origin.
    [InlineData(true, 2100, 100, 1200, 700, 2100, 100, 1800, 1050)]
    // Fits the scaled window to the high-DPI monitor.
    [InlineData(true, 3500, 500, 1200, 700, 2680, 350, 1800, 1050)]
    // Uses the monitor with more of the title bar across a mixed-DPI boundary.
    [InlineData(true, 1750, 100, 1200, 700, 1920, 100, 1800, 1050)]
    public void RestoresWindowWithinTheTargetMonitorWorkArea(bool useHighDpiMonitor,
        double left, double top, double width, double height,
        double expectedLeft, double expectedTop, double expectedWidth, double expectedHeight)
    {
        Assert.Equal(new Bounds(expectedLeft, expectedTop, expectedWidth, expectedHeight),
            Restore(left, top, width, height, [Primary, useHighDpiMonitor ? HighDpi : Secondary]));
    }

    [Theory]
    // The saved monitor is gone.
    [InlineData(-1480, 90)]
    // Too little of the title bar is visible at the right edge.
    [InlineData(1870, 60)]
    // Too little of the title bar is visible at the top edge.
    [InlineData(100, -24)]
    public void UsesDefaultWhenTheSavedTitleBarIsNotSufficientlyVisible(double left, double top)
    {
        Assert.Null(Restore(left, top, 1200, 700, [Primary]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0.0, null)]
    [InlineData(null, 0.0)]
    public void UsesDefaultWhenNoPositionWasSaved(double? left, double? top)
    {
        Assert.Null(Restore(left, top, 1200, 700, [Primary, Secondary]));
    }
}
