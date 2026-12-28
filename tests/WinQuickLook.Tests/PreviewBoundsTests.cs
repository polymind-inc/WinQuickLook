using System.IO;
using System.Linq;
using System.Text;

using Windows.Graphics;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;
using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewBoundsTests
{
    [Theory]
    [InlineData(1920, 1080, 96, 1310, 784)]
    [InlineData(1080, 1920, 96, 426, 784)]
    [InlineData(1080, 1920, 144, 638, 1176)]
    [InlineData(640, 480, 144, 664, 564)]
    public void FitsDisplayedVideoInsideScaledFrame(int width, int height, int dpi, int w, int h)
    {
        var normal = new SizeInt32(1440 * dpi / 96, 784 * dpi / 96);
        var video = new PreviewSize(width, height, PreviewSizeKind.Video);
        Assert.Equal(new SizeInt32(w, h), PreviewBounds.Fit(normal, (uint)dpi, video));
    }

    [Fact]
    public void RemembersManualSizeWhenSwitchingBetweenPagesOfDifferentOrientations()
    {
        var normal = new SizeInt32(1250, 864);
        var page = new PreviewSize(3, 4, PreviewSizeKind.AspectRatio);
        var fitted = PreviewBounds.Fit(normal, 96, page);
        Assert.Equal(new SizeInt32(622, 864), fitted);
        Assert.Equal(normal, PreviewBounds.RememberNormalSize(normal, 96, page, fitted));
        var manual = new SizeInt32(1100, 814);
        Assert.Equal(manual, PreviewBounds.RememberNormalSize(normal, 96, page, manual));
        Assert.Equal(new SizeInt32(1027, 814), PreviewBounds.Fit(manual, 96, new PreviewSize(4, 3, PreviewSizeKind.AspectRatio)));
    }

    [Theory]
    [InlineData("width='600px' height='320' viewBox='0 0 1 2'", 924, 564)]
    [InlineData("width='6.25in' height='240pt'", 924, 564)]
    [InlineData("width='600' viewBox='0 0 15 8'", 924, 564)]
    [InlineData("width='100%' viewBox='-1,-2,3,4'", 708, 996)]
    [InlineData("viewBox='0 0 0 32'", 1440, 996)]
    [InlineData("width='NaN' height='Infinity'", 1440, 996)]
    [InlineData("", 1440, 996)]
    public void SizesSvgFromBoundedHeader(string attributes, int width, int height)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"<svg {attributes}/>"));
        var size = SvgPreviewHandler.ReadSize(stream);
        Assert.Equal(new SizeInt32(width, height), PreviewBounds.Fit(new SizeInt32(1440, 996), 144, size));
    }

    [Fact]
    public void RestoresManualSizeAfterLargeImageAndCompactSummary()
    {
        var normal = new SizeInt32(1306, 790);
        var manual = new SizeInt32(1000, 700);
        var image = new PreviewSize(1920, 1080, PreviewSizeKind.Image);
        normal = PreviewBounds.RememberNormalSize(normal, 96, image, manual);
        var summary = PreviewBounds.Fit(normal, 96, PreviewSize.Summary);
        normal = PreviewBounds.RememberNormalSize(normal, 96, PreviewSize.Summary, summary);
        Assert.Equal(manual, PreviewBounds.Fit(normal, 96, null));
    }

    [Theory]
    [InlineData(96, 16, 16, 480, 320)]
    [InlineData(96, 640, 480, 688, 576)]
    [InlineData(144, 640, 480, 720, 624)]
    // Large images give the window their shape within the normal size.
    [InlineData(96, 1920, 1080, 1306, 782)]
    [InlineData(96, 1300, 200, 1306, 320)]
    [InlineData(96, 2400, 300, 1306, 320)]
    [InlineData(96, 300, 2000, 480, 790)]
    [InlineData(144, 4000, 3000, 965, 790)]
    public void FitsImagePixelsWithScaledWindowChrome(int dpi, int width, int height, int expectedWidth, int expectedHeight)
    {
        var size = PreviewBounds.Fit(new SizeInt32(1306, 790), (uint)dpi, new PreviewSize(width, height, PreviewSizeKind.Image));

        Assert.Equal(expectedWidth, size.Width);
        Assert.Equal(expectedHeight, size.Height);
    }

    [Fact]
    public void FitsTablesToTheirMeasuredSizeAndCapsEachAxisIndependently()
    {
        var normal = new SizeInt32(1440, 1024);
        SizeInt32 Fit(double width, double height, uint dpi = 96) =>
            PreviewBounds.Fit(normal, dpi, TablePreview.Fit(width, height));

        Assert.Equal(new SizeInt32(740, 491), Fit(689.5, 399.5));
        Assert.Equal(new SizeInt32(1110, 736), Fit(690, 400, 144));
        Assert.Equal(new SizeInt32(740, 1024), Fit(690, 1384));
        Assert.Equal(new SizeInt32(1440, 491), Fit(2400, 400));
        Assert.Equal(new SizeInt32(420, 320), Fit(72, 40));
    }

    [Fact]
    public void ShrinksForShortTextOnly()
    {
        var normal = new SizeInt32(1440, 1024);
        SizeInt32 Fit(string text, bool wrap = true) => PreviewBounds.Fit(normal, 96, TextPreviewHandler.FitText(text, wrap));

        Assert.Equal(new SizeInt32(800, 340), Fit("one\r\ntwo\r\n"));
        Assert.Equal(normal, Fit(string.Join('\n', new string[33]) + "x"));
        // Blank lines at the end take up space too.
        Assert.Equal(new SizeInt32(800, 21 * 22 + 112), Fit("one" + new string('\n', 20), wrap: false));
        Assert.Equal(new SizeInt32(800, 21 * 22 + 112), Fit("one" + new string('\n', 20)));
        // Wrapped text grows taller and full-width characters wrap earlier. Code grows wider.
        Assert.Equal(new SizeInt32(800, 24 * 22 + 112), Fit(new string('a', 88 * 24)));
        Assert.Equal(new SizeInt32(800, 24 * 22 + 112), Fit(new string('日', 44 * 24)));
        // Words that do not fit side by side take a row each.
        Assert.Equal(new SizeInt32(800, 30 * 22 + 112), Fit(string.Join(' ', Enumerable.Repeat(new string('a', 50), 30))));
        // Accented letters, punctuation and box drawing are narrow. An emoji is one wide character.
        Assert.Equal(new SizeInt32(800, 22 * 22 + 112), Fit(new string('ế', 88 * 11) + new string('─', 88 * 11)));
        Assert.Equal(new SizeInt32(800, 24 * 22 + 112), Fit(string.Concat(Enumerable.Repeat("😀", 44 * 24))));
        // The height is only valid at the width used for wrapping.
        var narrow = new SizeInt32(700, 1024);
        Assert.Equal(narrow, PreviewBounds.Fit(narrow, 96, TextPreviewHandler.FitText("one", wrap: true)));
        Assert.Equal(narrow, PreviewBounds.Fit(narrow, 96, WebPreview.FitMarkdown("400")));
        Assert.Equal(new SizeInt32(700, 340), PreviewBounds.Fit(narrow, 96, TextPreviewHandler.FitText("one", wrap: false)));
        Assert.Equal(new SizeInt32(1056, 340), Fit(new string('a', 120), wrap: false));
        Assert.Equal(new SizeInt32(1440, 340), Fit(new string('a', 5000), wrap: false));
        // A tab after text only fills up the rest of its four columns.
        Assert.Equal(new SizeInt32(1056, 340), Fit(string.Concat(Enumerable.Repeat("abc\t", 30)), wrap: false));
        Assert.Equal(new SizeInt32(1056, 340), Fit(new string('\t', 30), wrap: false));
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
