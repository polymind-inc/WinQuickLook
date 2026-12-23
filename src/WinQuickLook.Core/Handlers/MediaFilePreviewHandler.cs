using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows;

using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;

using WinQuickLook.Controls;
using WinQuickLook.Extensions;
using WinQuickLook.Interop;

namespace WinQuickLook.Handlers;

public class MediaFilePreviewHandler : FilePreviewHandler
{
    public override HandlerPriorityClass PriorityClass => HandlerPriorityClass.Normal;

    protected override bool TryCreateViewer(FileInfo fileInfo, out HandlerResult? handlerResult)
    {
        var hr = PInvoke.MFCreateSourceReaderFromURL(fileInfo.FullName, null, out var sourceReader);

        using var readerScope = new ComScope(sourceReader);

        if (hr.Failed || sourceReader is null)
        {
            handlerResult = default;

            return false;
        }

        const uint videoStream = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_FIRST_VIDEO_STREAM);
        const uint audioStream = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_FIRST_AUDIO_STREAM);

        if (sourceReader.GetCurrentMediaType(videoStream, out var videoMediaType).Succeeded)
        {
            using var videoScope = new ComScope(videoMediaType);

            return TryCreateVideoViewer(fileInfo, videoMediaType, out handlerResult);
        }

        if (sourceReader.GetCurrentMediaType(audioStream, out var audioMediaType).Succeeded)
        {
            using var audioScope = new ComScope(audioMediaType);

            return TryCreateAudioViewer(fileInfo, audioMediaType, out handlerResult);
        }

        handlerResult = default;

        return false;
    }

    private static bool TryCreateVideoViewer(FileInfo fileInfo, IMFAttributes videoMediaType, [NotNullWhen(true)] out HandlerResult? handlerResult)
    {
        if (!TryGetVideoSize(videoMediaType, out var videoSize))
        {
            handlerResult = null;

            return false;
        }

        var requestSize = videoSize.FitTo(1200);

        var videoFileControl = new VideoFileControl();

        using (videoFileControl.Initialize())
        {
            videoFileControl.Open(fileInfo);
        }

        handlerResult = new HandlerResult { Content = videoFileControl, RequestSize = requestSize };

        return true;
    }

    private static bool TryCreateAudioViewer(FileInfo fileInfo, IMFAttributes audioMediaType, [NotNullWhen(true)] out HandlerResult? handlerResult)
    {
        if (!TryGetAudioChannels(audioMediaType))
        {
            handlerResult = null;

            return false;
        }

        var musicFileControl = new AudioFileControl();

        var requestSize = new Size(700, 400);

        using (musicFileControl.Initialize())
        {
            musicFileControl.Open(fileInfo);
        }

        handlerResult = new HandlerResult { Content = musicFileControl, RequestSize = requestSize };

        return true;
    }

    private static bool TryGetVideoSize(IMFAttributes videoMediaType, out Size size)
    {
        if (PInvoke.MFGetAttributeSize(videoMediaType, PInvoke.MF_MT_FRAME_SIZE, out var width, out var height).Failed)
        {
            size = default;

            return false;
        }

        size = new Size(width, height);

        return true;
    }

    private static bool TryGetAudioChannels(IMFAttributes audioMediaType)
    {
        return !audioMediaType.GetUINT32(PInvoke.MF_MT_AUDIO_NUM_CHANNELS, out var channels).Failed && channels != 0;
    }
}
