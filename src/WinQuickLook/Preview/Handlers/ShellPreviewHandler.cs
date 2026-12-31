using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Xaml.Controls;

using Windows.Foundation;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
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
            return new PreviewSession(context, host.Render, host.CloseAsync)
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

    private sealed class ShellHost
    {
        // The HWND and XAML surface belong to the UI thread. All COM objects
        // stay on one dedicated dispatcher thread with its own message pump.
        private readonly ShellDispatcher _dispatcher = new();
        private readonly ShellPreviewSource _source = new();
        private readonly ElementRef<Grid> _surface = TypedElementRef.Create<Grid>();
        private NativeHandler? _handler;
        private HWND _child;
        private RECT _bounds;

        public Element Render() => Grid([GridSize.Star()], [GridSize.Star()]).Ref(_surface)
            .OnMountAdd(element => element.LayoutUpdated += UpdateBounds)
            .OnUnmountAdd(element => element.LayoutUpdated -= UpdateBounds);

        public async Task OpenAsync(string path, Guid clsid, CancellationToken token)
        {
            CreateChild();
            await OpenWithTimeoutAsync(workToken => _dispatcher.InvokeAsync(() => Open(path, clsid, workToken)),
                TimeSpan.FromSeconds(15), token);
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
            ShellInterfaces.CoCreateInstance(clsid, 0, CLSCTX.CLSCTX_LOCAL_SERVER,
                typeof(NativeHandler).GUID, out NativeHandler handler).ThrowOnFailure();
            _handler = handler;
            token.ThrowIfCancellationRequested();
            return handler;
        }

        private void Open(string path, Guid clsid, CancellationToken token)
        {
            var handler = _source.Initialize(path, Unload, () => Activate(clsid, token), token);

            token.ThrowIfCancellationRequested();
            handler.SetWindow(_child, new RECT { right = 640, bottom = 360 }).ThrowOnFailure();
            handler.DoPreview().ThrowOnFailure();
        }

        private void UpdateBounds(object? sender, object args)
        {
            if (_surface.Current is not { XamlRoot: { } root, ActualWidth: > 0, ActualHeight: > 0 } surface)
            {
                return;
            }

            var origin = surface.TransformToVisual(null).TransformPoint(new Point());
            var scale = root.RasterizationScale;
            var bounds = new RECT
            {
                left = (int)Math.Round(origin.X * scale),
                top = (int)Math.Round(origin.Y * scale),
                right = (int)Math.Round(surface.ActualWidth * scale),
                bottom = (int)Math.Round(surface.ActualHeight * scale)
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
            // Dispose in reverse order on the Shell STA, including on a retry.
            using var source = _source;
            var handler = _handler;
            _handler = null;
            using var handlerScope = new UniqueComScope(handler);
            handler?.Unload();
        }

        public async ValueTask CloseAsync()
        {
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
