using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class SvgPreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => !context.IsDirectory &&
        context.Extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        using var stream = File.Open(context.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = await Task.Run(() => ReadSize(stream), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Position = 0;
        using var input = stream.AsRandomAccessStream();
        var source = new SvgImageSource();
        var status = await source.SetSourceAsync(input).AsTask(cancellationToken);

        if (status != SvgImageSourceLoadStatus.Success)
        {
            throw new InvalidDataException(status.ToString());
        }

        return ImagePreview.Create(context, source, size);
    }

    internal static PreviewSize? ReadSize(Stream stream)
    {
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = 64 * 1024
            });
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "svg")
            {
                return null;
            }

            var width = Length(reader.GetAttribute("width"));
            var height = Length(reader.GetAttribute("height"));
            if (width > 0 && height > 0)
            {
                return new PreviewSize(width, height, PreviewSizeKind.Document);
            }

            var box = reader.GetAttribute("viewBox")?.Split([' ', ',', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (box is [var x, var y, var w, var h] && Number(x, out _) && Number(y, out _) &&
                Number(w, out var vw) && Number(h, out var vh) && vw > 0 && vh > 0)
            {
                if (width > 0 || height > 0)
                {
                    return new PreviewSize(width > 0 ? width : height * (vw / vh),
                        height > 0 ? height : width * (vh / vw), PreviewSizeKind.Document);
                }

                return new PreviewSize(vw, vh, PreviewSizeKind.AspectRatio);
            }
        }
        catch (XmlException)
        {
            // Leave malformed or unusually large headers to the native renderer.
        }

        return null;
    }

    private static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static double Length(string? attribute)
    {
        var text = attribute?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var unit = text.Length >= 2 ? text[^2..] : "";
        var scale = unit switch
        {
            "px" => 1,
            "in" => 96,
            "cm" => 96 / 2.54,
            "mm" => 96 / 25.4,
            "pt" => 96 / 72d,
            "pc" => 16,
            _ => 0
        };
        return Number(scale == 0 ? text : text[..^2], out var value) ? value * (scale == 0 ? 1 : scale) : 0;
    }
}
