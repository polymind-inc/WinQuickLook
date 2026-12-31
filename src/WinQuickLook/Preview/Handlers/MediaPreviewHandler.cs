using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;

using WinQuickLook.Components;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Preview.Handlers;

internal sealed class MediaPreviewHandler : IPreviewHandler
{
    internal static bool IsAudio(string extension) => extension.ToLowerInvariant() is
        ".mp3" or ".m4a" or ".aac" or ".wav" or ".wma" or ".flac" or ".ogg" or ".opus";

    internal static bool IsVideo(string extension) => extension.ToLowerInvariant() is
        ".mp4" or ".mov" or ".avi" or ".wmv" or ".m4v" or ".mkv" or ".webm" or ".mpg" or ".mpeg";

    public bool CanHandle(PreviewContext context) => !context.IsDirectory &&
        (IsAudio(context.Extension) || IsVideo(context.Extension));

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var file = await StorageFile.GetFileFromPathAsync(context.Path).AsTask(cancellationToken);
        var audio = IsAudio(context.Extension);
        var metadata = audio ? await file.Properties.GetMusicPropertiesAsync().AsTask(cancellationToken) : null;
        var cover = audio ? await GetArtworkAsync(file.Path, cancellationToken) : null;
        cover ??= await GetCoverAsync(file, audio ? ThumbnailMode.MusicView : ThumbnailMode.VideosView, cancellationToken);
        var source = MediaSource.CreateFromStorageFile(file);
        var player = new MediaPlayer { AutoPlay = false };
        MediaPlayerElement? view = null;

        void Release()
        {
            try
            {
                view?.SetMediaPlayer(null);
            }
            finally
            {
                player.Dispose();
                source.Dispose();
            }
        }

        try
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Opened(MediaPlayer sender, object args) => ready.TrySetResult();
            void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
                ready.TrySetException(new InvalidDataException(args.ErrorMessage, args.ExtendedErrorCode));

            player.MediaOpened += Opened;
            player.MediaFailed += Failed;
            try
            {
                player.Source = source;
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            finally
            {
                player.MediaOpened -= Opened;
                player.MediaFailed -= Failed;
            }

            var album = metadata?.Album;
            var title = string.IsNullOrWhiteSpace(metadata?.Title) ? Path.GetFileNameWithoutExtension(file.Name) : metadata.Title;
            var subtitle = string.IsNullOrWhiteSpace(metadata?.Artist) ? file.DisplayType : metadata.Artist;
            var caption = string.Join(" · ", AudioSubtitles(subtitle, album));
            var playback = player.PlaybackSession;
            PreviewSize? video = !audio && playback.NaturalVideoWidth > 0 && playback.NaturalVideoHeight > 0
                ? new PreviewSize(playback.NaturalVideoWidth, playback.NaturalVideoHeight, PreviewSizeKind.Video)
                : null;

            Element Render()
            {
                var media = MediaPlayerElement().OnMountAdd(element =>
                {
                    view = (MediaPlayerElement)element;
                    view.TransportControls = audio ? new AudioTransportControls() : new MediaTransportControls();
                    view.PosterSource = audio ? null : cover;
                    view.SetMediaPlayer(player);
                });
                if (!audio)
                {
                    return media;
                }

                Element art = cover is null
                    ? Border(Icon(FontIcon("\uE8D6", fontSize: 80)).Center())
                        .Background(Theme.ControlFill).WithBorder(Theme.Ref("CardStrokeColorDefaultBrush")).CornerRadius(8)
                    : Border(PreviewImageElement.Image(cover).AccessibilityHidden()).CornerRadius(8);
                return FlexColumn(
                    PreviewHost.Center([
                        art.Size(256, 256).Flex(shrink: 1),
                        TextBlock(title).FontSize(20).SemiBold().MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis)
                            .ToolTip(title).Flex(shrink: 0),
                        TextBlock(caption).Foreground(Theme.SecondaryText)
                            .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(caption).Flex(shrink: 0)
                    ])
                        .Flex(grow: 1, basis: 0),
                    media.Height(100).Margin(12, 0, 12, 12).Flex(shrink: 0));
            }

            Action? SuspendPlayback()
            {
                if (player.PlaybackSession.PlaybackState is not (MediaPlaybackState.Playing or MediaPlaybackState.Buffering))
                {
                    return null;
                }

                player.Pause();
                return player.Play;
            }

            PreviewSession? session = null;
            void PlaybackChanged(MediaPlaybackSession sender, object args) => session?.CancelAutoPlay();

            session = new PreviewSession(context, Render, () =>
            {
                try
                {
                    playback.PlaybackStateChanged -= PlaybackChanged;
                }
                finally
                {
                    Release();
                }
                return ValueTask.CompletedTask;
            })
            {
                StartPlayback = player.Play,
                Glyph = audio ? "\uE8D6" : "\uE714",
                Detail = FormatDetail(context.Extension, video),
                PreferredSize = audio ? PreviewSize.Audio : video,
                SuspendPlayback = SuspendPlayback
            };
            playback.PlaybackStateChanged += PlaybackChanged;
            return session;
        }
        catch
        {
            Release();
            throw;
        }
    }

    internal static string FormatDetail(string extension, PreviewSize? video)
    {
        var format = extension.TrimStart('.').ToUpperInvariant();
        return video is { Width: > 0, Height: > 0 } size ? $"{size.Width} × {size.Height} · {format}" : format;
    }

    private static async Task<BitmapImage?> GetArtworkAsync(string path, CancellationToken token)
    {
        try
        {
            var data = await Task.Run(() => AlbumArtwork.Read(path, token), token);
            token.ThrowIfCancellationRequested();
            if (data.Count > 0)
            {
                using var stream = new MemoryStream(data.Array!, data.Offset, data.Count, writable: false);
                using var input = stream.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(input).AsTask(token);
                var bitmap = ImagePreviewHandler.CreateBitmap(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight, 512);
                input.Seek(0);
                await bitmap.SetSourceAsync(input).AsTask(token);
                return bitmap;
            }
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Unsupported tags or corrupt artwork can still have a Shell thumbnail.
        }

        return null;
    }

    internal static string[] AudioSubtitles(string subtitle, string? album) =>
        string.IsNullOrWhiteSpace(album) ? [subtitle] : [subtitle, album];

    private static async Task<BitmapImage?> GetCoverAsync(StorageFile file, ThumbnailMode mode, CancellationToken token)
    {
        try
        {
            using var thumbnail = await file.GetThumbnailAsync(mode, mode == ThumbnailMode.MusicView ? 512u : 768u).AsTask(token);

            if (thumbnail?.Type == ThumbnailType.Image)
            {
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumbnail).AsTask(token);
                return bitmap;
            }
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Playback is available even without a thumbnail.
        }

        return null;
    }
}
