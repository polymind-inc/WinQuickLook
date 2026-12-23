using Windows.Graphics;

using WinQuickLook.Preview;
using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewBoundsTests
{
    [Fact]
    public void RestoresManualSizeAfterLargeImageAndCompactSummary()
    {
        var normal = new SizeInt32(1306, 790);
        var manual = new SizeInt32(1000, 700);
        var image = new PreviewSize(1920, 1080, IsImage: true);
        normal = PreviewBounds.RememberNormalSize(normal, 96, image, manual);
        var summary = PreviewBounds.Fit(normal, 96, PreviewSize.Summary);
        normal = PreviewBounds.RememberNormalSize(normal, 96, PreviewSize.Summary, summary);
        Assert.Equal(manual, PreviewBounds.Fit(normal, 96, null));
    }

    [Theory]
    [InlineData(96, 16, 16, 420, 320)]
    [InlineData(96, 640, 480, 688, 576)]
    [InlineData(144, 640, 480, 712, 624)]
    [InlineData(96, 1920, 1080, 1306, 790)]
    public void FitsImagePixelsWithScaledWindowChrome(int dpi, int width, int height, int expectedWidth, int expectedHeight)
    {
        var size = PreviewBounds.Fit(new SizeInt32(1306, 790), (uint)dpi, new PreviewSize(width, height, IsImage: true));

        Assert.Equal(expectedWidth, size.Width);
        Assert.Equal(expectedHeight, size.Height);
    }

    [Fact]
    public void ScalesCompactWindowsAndLimitsThemToNormalSize()
    {
        var normal = new SizeInt32(1306, 790);
        Assert.Equal(new SizeInt32(780, 510), PreviewBounds.Fit(normal, 144, PreviewSize.Summary));
        Assert.Equal(new SizeInt32(520, 540), PreviewBounds.Fit(normal, 96, PreviewSize.Audio));
        Assert.Equal(new SizeInt32(780, 790), PreviewBounds.Fit(normal, 144, PreviewSize.Audio));
        Assert.Equal(normal, PreviewBounds.Fit(normal, 144, null));
    }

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
