using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml.Controls;

using Windows.Foundation;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;
using Windows.Win32.UI.WindowsAndMessaging;

using WinQuickLook.Shell;

using WinRT.Interop;

using static Microsoft.UI.Reactor.Factories;

using NativeHandler = Windows.Win32.UI.Shell.IPreviewHandler;

namespace WinQuickLook.Preview.Handlers;

internal sealed class ShellPreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => context.CanProbe && context.Extension.Length > 0 &&
        AssociationService.GetPreviewHandler(context.Extension) is not null;

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clsid = AssociationService.GetPreviewHandler(context.Extension) ?? throw new NotSupportedException();
        var host = new ShellHost();
        try
        {
            await host.OpenAsync(context.Path, clsid, cancellationToken);
            return new PreviewSession(context, () => XamlHost(() => host.Surface), host.CloseAsync)
            {
                Detail = context.Extension.TrimStart('.').ToUpperInvariant()
            };
        }
        catch
        {
            // An in-flight COM call cannot be interrupted. Queue cleanup behind it
            // without delaying cancellation or the next fallback handler.
            _ = host.CloseAsync().AsTask();
            throw;
        }
    }

    internal static async Task OpenWithTimeoutAsync(Func<CancellationToken, Task> open, TimeSpan timeout, CancellationToken token)
    {
        // A blocked COM call may return after fallback. Its next activation must see the same deadline as the wait.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        var workToken = deadline.Token;
        await open(workToken).WaitAsync(workToken);
    }

    internal static T InitializeFile<T>(T handler, Func<T, HRESULT> initialize, Action unload, Func<T> activate, CancellationToken token)
    {
        var result = initialize(handler);
        if (result == HRESULT.E_ABORT)
        {
            // Word can abort the first file initialization. Retry once with a fresh handler.
            token.ThrowIfCancellationRequested();
            unload();
            token.ThrowIfCancellationRequested();
            handler = activate();
            result = initialize(handler);
        }

        result.ThrowOnFailure();
        return handler;
    }

    private sealed class ShellHost
    {
        // The HWND and XAML surface belong to the UI thread. All COM objects
        // stay on one dedicated dispatcher thread with its own message pump.
        private readonly ShellDispatcher _dispatcher = new();
        private NativeHandler? _handler;
        private IStream? _stream;
        private HWND _child;
        private RECT _bounds;

        public Grid Surface { get; } = new();

        public async Task OpenAsync(string path, Guid clsid, CancellationToken token)
        {
            CreateChild();
            await OpenWithTimeoutAsync(workToken => _dispatcher.InvokeAsync(() => Open(path, clsid, workToken)),
                TimeSpan.FromSeconds(15), token);
            Surface.LayoutUpdated += UpdateBounds;
        }

        private unsafe void CreateChild()
        {
            var parent = WindowNative.GetWindowHandle(ReactorApp.Windows[0].NativeWindow);
            _child = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_LAYERED, "static", "", WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_CLIPCHILDREN,
                0, 0, 640, 360, new HWND(parent));

            if (_child.IsNull || !PInvoke.SetLayeredWindowAttributes(_child, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        private NativeHandler Activate(Guid clsid, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Only activate out-of-process handlers. The surrogate owns the preview UI.
            PInvoke.CoCreateInstance(clsid, null, CLSCTX.CLSCTX_LOCAL_SERVER, out NativeHandler handler).ThrowOnFailure();
            _handler = handler;
            token.ThrowIfCancellationRequested();
            return handler;
        }

        private unsafe void Open(string path, Guid clsid, CancellationToken token)
        {
            var handler = Activate(clsid, token);
            switch (handler)
            {
                case IInitializeWithStream initializer:
                    PInvoke.SHCreateStreamOnFileEx(path, (uint)(STGM.STGM_READ | STGM.STGM_SHARE_DENY_NONE),
                        0, false, null, out _stream).ThrowOnFailure();
                    initializer.Initialize(_stream, 0).ThrowOnFailure();
                    break;
                case IInitializeWithItem initializer:
                    PInvoke.SHCreateItemFromParsingName(path, null, out IShellItem item).ThrowOnFailure();
                    try
                    {
                        initializer.Initialize(item, 0).ThrowOnFailure();
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }

                    break;
                case IInitializeWithFile:
                    handler = InitializeFile(handler, h => ((IInitializeWithFile)h).Initialize(path, 0),
                        Unload, () => Activate(clsid, token), token);
                    break;
                default:
                    throw new NotSupportedException();
            }

            token.ThrowIfCancellationRequested();
            handler.SetWindow(_child, new RECT { right = 640, bottom = 360 }).ThrowOnFailure();
            handler.DoPreview().ThrowOnFailure();
        }

        private void UpdateBounds(object? sender, object args)
        {
            if (Surface.XamlRoot is not { } root || Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0)
            {
                return;
            }

            var origin = Surface.TransformToVisual(null).TransformPoint(new Point());
            var scale = root.RasterizationScale;
            var bounds = new RECT
            {
                left = (int)Math.Round(origin.X * scale),
                top = (int)Math.Round(origin.Y * scale),
                right = (int)Math.Round(Surface.ActualWidth * scale),
                bottom = (int)Math.Round(Surface.ActualHeight * scale)
            };

            if (_bounds.Equals(bounds))
            {
                return;
            }

            _bounds = bounds;
            PInvoke.SetWindowPos(_child, default, bounds.left, bounds.top, bounds.right, bounds.bottom,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
            _ = ResizeAsync(bounds);
        }

        private async Task ResizeAsync(RECT bounds)
        {
            try
            {
                await _dispatcher.InvokeAsync(() =>
                    _handler?.SetRect(new RECT { right = bounds.right, bottom = bounds.bottom }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }

        private void Unload()
        {
            try
            {
                _handler?.Unload();
            }
            finally
            {
                if (_handler is not null)
                {
                    Marshal.ReleaseComObject(_handler);
                    _handler = null;
                }

                if (_stream is not null)
                {
                    Marshal.ReleaseComObject(_stream);
                    _stream = null;
                }
            }
        }

        public async ValueTask CloseAsync()
        {
            Surface.LayoutUpdated -= UpdateBounds;
            if (!_child.IsNull)
            {
                PInvoke.SetWindowPos(_child, default, 0, 0, 0, 0,
                    SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW);
            }

            try
            {
                await _dispatcher.InvokeAsync(Unload);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            finally
            {
                if (!_child.IsNull)
                {
                    PInvoke.DestroyWindow(_child);
                }

                await _dispatcher.DisposeAsync();
            }
        }
    }
}
