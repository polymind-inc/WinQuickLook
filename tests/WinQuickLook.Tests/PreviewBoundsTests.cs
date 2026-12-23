using Windows.Graphics;

using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewBoundsTests
{
    [Theory]
    [InlineData(1920, 1040, 96, 1306, 790)]
    [InlineData(1366, 720, 96, 929, 568)]
    [InlineData(3840, 2080, 192, 2611, 1581)]
    [InlineData(3840, 2080, 144, 2160, 1536)]
    [InlineData(5120, 1040, 96, 1404, 790)]
    [InlineData(1080, 1880, 96, 950, 1024)]
    [InlineData(800, 560, 96, 704, 493)]
    public void SizesPreviewForWorkAreaAndScale(int width, int height, int dpi, int expectedWidth, int expectedHeight)
    {
        var size = PreviewBounds.InitialSize(new RectInt32(0, 0, width, height), (uint)dpi);

        Assert.Equal(expectedWidth, size.Width);
        Assert.Equal(expectedHeight, size.Height);
    }

    [Fact]
    public void CentersOnSecondaryMonitorAndConstrainsOversizedWindow()
    {
        var bounds = PreviewBounds.Center(new RectInt32(-1920, -120, 1920, 1040), new SizeInt32(1200, 1500));

        Assert.Equal(-1560, bounds.X);
        Assert.Equal(-120, bounds.Y);
        Assert.Equal(1200, bounds.Width);
        Assert.Equal(1040, bounds.Height);
    }
}
