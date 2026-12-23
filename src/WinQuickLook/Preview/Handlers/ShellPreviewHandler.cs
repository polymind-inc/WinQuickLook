using System;
using System.ComponentModel;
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
    public bool CanHandle(PreviewContext context) => !context.IsDirectory && context.Extension.Length > 0 &&
        context.Extension.ToLowerInvariant() is not (".exe" or ".dll" or ".lnk" or ".url" or ".html" or ".htm") &&
        AssociationService.GetPreviewHandler(context.Extension) is not null;

    public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clsid = AssociationService.GetPreviewHandler(context.Extension) ?? throw new NotSupportedException();
        // Only activate out-of-process handlers. The surrogate owns the preview UI.
        PInvoke.CoCreateInstance(clsid, null, CLSCTX.CLSCTX_LOCAL_SERVER, out NativeHandler handler).ThrowOnFailure();

        var host = new ShellHost(handler);
        try
        {
            host.Open(context.Path);
            return ValueTask.FromResult(new PreviewSession(context, () => XamlHost(() => host.Surface), host.CloseAsync)
            {
                Detail = context.Extension.TrimStart('.').ToUpperInvariant()
            });
        }
        catch
        {
            host.CloseAsync().GetAwaiter().GetResult();
            throw;
        }
    }

    private sealed class ShellHost(NativeHandler handler)
    {
        private IStream? _stream;
        private HWND _child;
        private RECT _bounds;

        public Grid Surface { get; } = new();

        public unsafe void Open(string path)
        {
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
                case IInitializeWithFile initializer:
                    initializer.Initialize(path, 0).ThrowOnFailure();
                    break;
                default:
                    throw new NotSupportedException();
            }

            var parent = WindowNative.GetWindowHandle(ReactorApp.Windows[0].NativeWindow);
            _child = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_LAYERED, "static", "", WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_CLIPCHILDREN,
                0, 0, 640, 360, new HWND(parent));

            if (_child.IsNull || !PInvoke.SetLayeredWindowAttributes(_child, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            handler.SetWindow(_child, new RECT { right = 640, bottom = 360 }).ThrowOnFailure();
            handler.DoPreview().ThrowOnFailure();
            Surface.LayoutUpdated += UpdateBounds;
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
            handler.SetRect(new RECT { right = bounds.right, bottom = bounds.bottom });
        }

        public ValueTask CloseAsync()
        {
            Surface.LayoutUpdated -= UpdateBounds;

            try
            {
                handler.Unload();
            }
            finally
            {
                if (!_child.IsNull)
                {
                    PInvoke.DestroyWindow(_child);
                }

                Marshal.ReleaseComObject(handler);
                if (_stream is not null)
                {
                    Marshal.ReleaseComObject(_stream);
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
