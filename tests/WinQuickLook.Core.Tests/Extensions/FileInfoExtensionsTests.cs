using System.IO;

using WinQuickLook.Extensions;
using WinQuickLook.Interop;

using Xunit;

namespace WinQuickLook.Tests.Extensions;

public class FileInfoExtensionsTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public unsafe void OpenReadComStream_ReportsBytesReadAndSupportsSeeking(uint requested, uint expected)
    {
        var path = Path.GetTempFileName();

        try
        {
            File.WriteAllBytes(path, [1, 2]);
            var hr = new FileInfo(path).OpenReadComStream(out var stream);
            using var scope = new ComScope(stream);

            Assert.True(hr.Succeeded);
            Assert.NotNull(stream);

            byte* buffer = stackalloc byte[4];
            uint read;
            Assert.True(stream.Read(buffer, requested, &read).Succeeded);
            Assert.Equal(expected, read);

            ulong position;
            Assert.True(stream.Seek(0, SeekOrigin.Current, &position).Succeeded);
            Assert.Equal((ulong)expected, position);
            Assert.True(stream.Seek(0, SeekOrigin.Begin, null).Succeeded);
            Assert.True(stream.Read(buffer, 2, null).Succeeded);
            Assert.Equal(1, buffer[0]);
            Assert.Equal(2, buffer[1]);
            Assert.True(stream.Read(buffer, 1, &read).Succeeded);
            Assert.Equal(0u, read);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OpenReadComStream_MissingFile_DoesNotCreateFile()
    {
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));

        var hr = file.OpenReadComStream(out var stream);
        using var scope = new ComScope(stream);

        Assert.True(hr.Failed);
        Assert.Null(stream);
        Assert.False(file.Exists);
    }

    [Fact]
    public void OpenReadNoLock_AllowsRenameAndDeleteWhileReading()
    {
        var path = Path.GetTempFileName();
        var renamed = path + ".renamed";

        try
        {
            File.WriteAllBytes(path, [1, 2]);

            using var stream = new FileInfo(path).OpenReadNoLock();

            File.Move(path, renamed);
            File.Delete(renamed);

            Assert.Equal(1, stream.ReadByte());
            Assert.Equal(2, stream.ReadByte());
        }
        finally
        {
            File.Delete(path);
            File.Delete(renamed);
        }
    }
}
