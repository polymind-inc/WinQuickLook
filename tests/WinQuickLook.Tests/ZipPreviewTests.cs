using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ZipPreviewTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("WinQuickLook-");
    private string ArchivePath => Path.Combine(_folder.FullName, "sample.zip");

    [Theory]
    [InlineData("archive.ZiP", true)]
    [InlineData("book.epub", false)]
    [InlineData("sample.docx", false)]
    [InlineData("sample.xlsx", false)]
    [InlineData("sample.pptx", false)]
    [InlineData("archive.zip.txt", false)]
    public void OnlyHandlesZipFiles(string name, bool expected)
    {
        var handler = new ZipPreviewHandler();
        var context = new PreviewContext(name, 0, default, default);
        Assert.Equal(expected, handler.CanHandle(context));
        Assert.False(handler.CanHandle(context with { Size = null }));
    }

    [Fact]
    public async Task ReadsNestedNamesWithoutOpeningEntriesOrExtractingFiles()
    {
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("写真/");
            zip.CreateEntry("写真/旅行/日記.txt");
            using (var stream = zip.CreateEntry(@"backup\日記.txt").Open())
            {
                stream.Write(new byte[300]);
            }

            zip.CreateEntry("../outside.txt");
            zip.Comment = "PK\x05\x06" + new string('a', 32);
        }

        // Local headers are unnecessary for listing. Damage one so opening the entry would fail.
        using (var file = File.Open(ArchivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            file.WriteByte(0);
            file.Flush();
            var (entries, count) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
            Assert.Equal(4, count);
            Assert.Equal([("写真/", 0), ("写真/旅行/日記.txt", 0), ("backup/日記.txt", 300), ("../outside.txt", 0)], entries);
        }

        Assert.Single(_folder.GetFileSystemInfos());
        AssertReleased();
    }

    [Fact]
    public async Task UnflaggedNamesUseCp437EvenWhenTheBytesAreValidUtf8()
    {
        var cp437 = CodePagesEncodingProvider.Instance.GetEncoding(437)!;
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create, cp437))
        {
            zip.CreateEntry("café.txt");
            // C3 A9 is also the UTF-8 encoding of é.
            zip.CreateEntry("├⌐.txt");
        }

        var (entries, _) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
        Assert.Equal((string[])["café.txt", "├⌐.txt"], entries.Select(entry => entry.Path));
        AssertReleased();
    }

    [Fact]
    public async Task ReadsZip64SizeAfterAnUnrelatedExtraField()
    {
        const long size = (1L << 32) + 123;
        WriteZip64Entry([0x34, 0x12, 1, 0, 0xff, 1, 0, 8, 0, 123, 0, 0, 0, 1, 0, 0, 0]);
        var (entries, _) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
        Assert.Equal(size, Assert.Single(entries).Size);
        AssertReleased();
    }

    [Theory]
    [InlineData("")] // Missing
    [InlineData("0100080001")] // Declared size exceeds the extra field
    [InlineData("010001000100000000000000")] // Short field followed by unrelated data
    [InlineData("010008000000000000000080")] // Outside Int64
    public async Task RejectsInvalidZip64Sizes(string hex)
    {
        WriteZip64Entry(Convert.FromHexString(hex));
        await Assert.ThrowsAsync<InvalidDataException>(() => ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken));
        AssertReleased();
    }

    private void WriteZip64Entry(byte[] extra)
    {
        // Reserve space in the central directory without writing a multi-gigabyte file.
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("a").Comment = new string('x', extra.Length);
        }

        var bytes = File.ReadAllBytes(ArchivePath);
        var header = bytes.AsSpan(bytes.AsSpan().IndexOf("PK\x01\x02"u8));
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], uint.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(header[30..], (ushort)extra.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..], 0);
        extra.CopyTo(header[47..]);
        File.WriteAllBytes(ArchivePath, bytes);
    }

    [Fact]
    public async Task DistinguishesEmptyFromTruncated()
    {
        using (ZipFile.Open(ArchivePath, ZipArchiveMode.Create)) { }
        var (entries, count) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
        Assert.Empty(entries);
        Assert.Equal(0, count);

        using (var file = File.OpenWrite(ArchivePath))
        {
            file.SetLength(file.Length - 1);
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken));
        AssertReleased();
    }

    [Fact]
    public async Task LimitsDisplayedNamesInZip64Directory()
    {
        const int total = ushort.MaxValue + 1;
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            for (var i = 0; i < total; i++)
            {
                zip.CreateEntry($"{i}.txt");
            }
        }

        var (entries, count) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
        Assert.Equal(total, count);
        Assert.Equal(Enumerable.Range(0, ZipDirectory.MaxItems).Select(i => $"{i}.txt"), entries.Select(entry => entry.Path));
        AssertReleased();
    }

    [Fact]
    public async Task StopsAtTheLastCompleteRecordWithinTheByteLimit()
    {
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            for (var i = 0; i < 5; i++)
            {
                zip.CreateEntry($"{i}.txt").Comment = new string('x', ZipDirectory.MaxBytes / 4 - 1);
            }
        }

        var (entries, count) = await ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken);
        Assert.Equal(5, count);
        Assert.Equal((string[])["0.txt", "1.txt", "2.txt"], entries.Select(entry => entry.Path));
        AssertReleased();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(28)]
    [InlineData(34)]
    public async Task RejectsInvalidSignatureNameLengthOrDiskNumber(int field)
    {
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("a.txt");
        }

        var bytes = File.ReadAllBytes(ArchivePath);
        var index = bytes.AsSpan().IndexOf("PK\x01\x02"u8);
        bytes[index + field] = 0xff;
        File.WriteAllBytes(ArchivePath, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => ZipDirectory.ReadAsync(ArchivePath, TestContext.Current.CancellationToken));
        AssertReleased();
    }

    [Fact]
    public async Task FallsBackForMislabeledAndLockedFiles()
    {
        File.WriteAllText(ArchivePath, "This is text.");
        var service = new PreviewService(new ZipPreviewHandler(), new TextPreviewHandler(fallback: true), new FileSystemHandler());
        await service.ShowAsync(ArchivePath);
        Assert.Equal("UTF-8", service.Session?.Detail);
        await service.CloseAsync();

        using (File.Open(ArchivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await service.ShowAsync(ArchivePath);
            Assert.Equal(PreviewSize.Warning, service.Session?.PreferredSize);
            await service.CloseAsync();
        }

        AssertReleased();
    }

    [Fact]
    public async Task ZeroByteZipShowsAWarningBeforeTextFallback()
    {
        File.WriteAllBytes(ArchivePath, []);
        var service = new PreviewService(new ZipPreviewHandler(), new TextPreviewHandler(fallback: true));
        await service.ShowAsync(ArchivePath);
        Assert.Equal(PreviewSize.Warning, service.Session?.PreferredSize);
        await service.CloseAsync();
        AssertReleased();
    }

    [Theory]
    [InlineData("broken.ZIP", false, true)]
    [InlineData("directory.zip", true, false)]
    [InlineData("unknown.bin", false, false)]
    public async Task FileSystemFallbackWarnsOnlyForZipFiles(string name, bool folder, bool warning)
    {
        var context = new PreviewContext(name, folder ? null : 10, default, default);
        await using var session = await new FileSystemHandler().CreateAsync(context, TestContext.Current.CancellationToken);
        Assert.Equal(warning ? PreviewSize.Warning : PreviewSize.Summary, session.PreferredSize);
    }

    [Fact]
    public void GroupsArchivePathsIntoASortedTree()
    {
        (string, long?)[] entries =
        [
            ("b10.txt", 10), ("b2.txt", 2), ("src/", 0), ("src/app/", 0), ("src/app/views/main.cs", 5), ("src/app/views/a.cs", 4),
            ("docs/readme.md", 3), ("docs/images/", 0), ("../outside.txt", 1), ("huge.bin", null), ("//odd//name.txt", 6)
        ];

        Assert.Equal(
        [
            new ListingItem("..", "..", true, null),
            new ListingItem("outside.txt", "../outside.txt", false, 1, 1),
            new ListingItem("docs", "docs", true, null),
            new ListingItem("images", "docs/images", true, null, 1),
            new ListingItem("readme.md", "docs/readme.md", false, 3, 1),
            new ListingItem("odd", "odd", true, null),
            new ListingItem("name.txt", "odd/name.txt", false, 6, 1),
            // Folders that only contain another folder share a row.
            new ListingItem("src/app/views", "src/app/views", true, null),
            new ListingItem("a.cs", "src/app/views/a.cs", false, 4, 1),
            new ListingItem("main.cs", "src/app/views/main.cs", false, 5, 1),
            new ListingItem("b2.txt", "b2.txt", false, 2),
            new ListingItem("b10.txt", "b10.txt", false, 10),
            new ListingItem("huge.bin", "huge.bin", false, null)
        ], ListingItem.FromArchive(entries));
        Assert.Empty(ListingItem.FromArchive([]));
    }

    [Fact]
    public void PreservesFilesThatShareAPathWithAFolderOrAnotherFile()
    {
        (string, long?)[] entries = [("a", 1), ("a/", 0), ("a/b", 2), ("a/b", 3), ("a/b", 3)];
        Assert.Equal(
        [
            new ListingItem("a", "a", true, null),
            new ListingItem("b", "a/b", false, 2, 1),
            new ListingItem("b", "a/b", false, 3, 1),
            new ListingItem("b", "a/b", false, 3, 1),
            new ListingItem("a", "a", false, 1)
        ], ListingItem.FromArchive(entries));
    }

    [Fact]
    public void KeepsDeepArchivePathsInFewRows()
    {
        // A ZIP entry name can hold about 32,000 folders.
        var deep = string.Concat(Enumerable.Repeat("a/", 32000));
        var items = ListingItem.FromArchive(((string, long?)[])[(deep + "one.txt", 1), (deep + "two.txt", 2)]);
        Assert.Equal((int[])[0, 1, 1], items.Select(item => item.Depth));
        Assert.Equal(deep.TrimEnd('/'), items[0].Name);

        // Every other level also contains a file, so the tree is as deep as the listing allows.
        var nested = Enumerable.Range(1, ZipDirectory.MaxItems)
            .Select(i => (string.Concat(Enumerable.Repeat("a/", i)) + "file.txt", (long?)i));
        Assert.Equal(ZipDirectory.MaxItems, ListingItem.FromArchive(nested).Max(item => item.Depth));
    }

    [Theory]
    [InlineData("photo.JPG", "\uEB9F")]
    [InlineData("clip.mp4", "\uE714")]
    [InlineData("song.flac", "\uE8D6")]
    [InlineData("code.cs", "\uE943")]
    [InlineData("inner.zip", "\uF012")]
    [InlineData("LICENSE", "\uE7C3")]
    public void UsesTheSymbolOfTheMatchingPreview(string name, string glyph) => Assert.Equal(glyph, FileList.Glyph(name));

    [Fact]
    public async Task CancellationTakesPrecedenceOverOpeningALockedArchive()
    {
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("one.txt");
        }

        using var exclusive = File.Open(ArchivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ZipDirectory.ReadAsync(ArchivePath, new CancellationToken(true)));
    }

    private void AssertReleased()
    {
        using var exclusive = File.Open(ArchivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
