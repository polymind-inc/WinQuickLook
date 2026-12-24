using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.SystemServices;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;

using WinQuickLook.Shell;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ShellPreviewSourceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReleasesStreamEvenWhenInitializationFails(bool fail)
    {
        await WithSourceAsync((source, path) =>
        {
            var handler = new StreamHandler(fail);
            void Initialize() => source.Initialize(path, source.Dispose, () => handler, TestContext.Current.CancellationToken);

            if (fail)
            {
                Assert.Throws<COMException>(Initialize);
            }
            else
            {
                Initialize();
            }

            Assert.True(handler.Read);
        });
    }

    [Fact]
    public async Task PassesFileSystemItemToItemInitializer()
    {
        await WithSourceAsync((source, path) =>
        {
            var handler = source.Initialize(path, source.Dispose, () => new ItemHandler(), TestContext.Current.CancellationToken);
            Assert.True(handler.IsFile);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PassesOriginalPathToFileInitializer(bool abortFirst)
    {
        await WithSourceAsync((source, path) =>
        {
            var activations = 0;
            FileHandler Activate() => new(++activations == 1 && abortFirst);
            var handler = source.Initialize(path, source.Dispose, Activate, TestContext.Current.CancellationToken);
            Assert.Equal(abortFirst ? 2 : 1, activations);
            Assert.Equal(path, handler.Path);
        });
    }

    private static async Task WithSourceAsync(Action<ShellPreviewSource, string> initialize)
    {
        await using var dispatcher = new ShellDispatcher();
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, [42]);
            await dispatcher.InvokeAsync(() =>
            {
                using var source = new ShellPreviewSource();
                initialize(source, path);
            });
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class StreamHandler(bool fail) : IInitializeWithStream
    {
        public bool Read { get; private set; }

        public HRESULT Initialize(IStream stream, uint mode)
        {
            Span<byte> buffer = stackalloc byte[1];
            stream.Read(buffer, out var count).ThrowOnFailure();
            Read = count == 1 && buffer[0] == 42 && mode == 0;
            return fail ? new HRESULT(unchecked((int)0x80004005)) : default;
        }
    }

    private sealed class ItemHandler : IInitializeWithItem
    {
        public bool IsFile { get; private set; }

        public HRESULT Initialize(IShellItem item, uint mode)
        {
            item.GetAttributes(SFGAO_FLAGS.SFGAO_FILESYSTEM, out var attributes).ThrowOnFailure();
            IsFile = attributes.HasFlag(SFGAO_FLAGS.SFGAO_FILESYSTEM) && mode == 0;
            return default;
        }
    }

    private sealed class FileHandler(bool abort) : IInitializeWithFile
    {
        public string? Path { get; private set; }

        public HRESULT Initialize(PCWSTR path, uint mode)
        {
            Path = path.ToString();
            return abort ? HRESULT.E_ABORT : default;
        }
    }
}
