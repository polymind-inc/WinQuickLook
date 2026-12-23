using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinQuickLook.Preview;

// Read common ID3v2 covers directly. Other layouts use the Windows music thumbnail.
internal static class AlbumArtwork
{
    private const int MaxTagBytes = 8 * 1024 * 1024;

    public static ArraySegment<byte> Read(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[12];
        var end = file.Length;
        if (end < 12)
        {
            return default;
        }

        file.ReadExactly(header);
        if (header.StartsWith("RIFF"u8) && header[8..].SequenceEqual("WAVE"u8))
        {
            // Some writers append an ID3 chunk without updating the RIFF length.
            if (!FindWaveTag(file, ref end, token))
            {
                return default;
            }

            file.ReadExactly(header[..10]);
        }
        else
        {
            file.Position = 10;
        }

        if (!header.StartsWith("ID3"u8) || header[3] is not (3 or 4) || (header[5] & 0xc0) != 0)
        {
            return default;
        }

        var length = Synchsafe(header[6..10]);
        if (length is < 10 or > MaxTagBytes || length > end - file.Position)
        {
            return default;
        }

        token.ThrowIfCancellationRequested();
        var tag = new byte[length];
        for (var offset = 0; offset < length; offset += 65536)
        {
            token.ThrowIfCancellationRequested();
            file.ReadExactly(tag.AsSpan(offset, Math.Min(65536, length - offset)));
        }

        return FindPicture(tag, header[3], token);
    }

    private static bool FindWaveTag(Stream file, ref long end, CancellationToken token)
    {
        Span<byte> chunk = stackalloc byte[8];
        for (var i = 0; i < 128 && file.Position + 8 <= end; i++)
        {
            token.ThrowIfCancellationRequested();
            file.ReadExactly(chunk);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (file.Position + length > end)
            {
                return false;
            }

            if (chunk.StartsWith("id3 "u8) || chunk.StartsWith("ID3 "u8))
            {
                end = file.Position + length;
                return length >= 10;
            }

            file.Position += (long)length + (length & 1);
        }

        return false;
    }

    private static int Synchsafe(ReadOnlySpan<byte> bytes) =>
        (BinaryPrimitives.ReadUInt32BigEndian(bytes) & 0x80808080) != 0
            ? -1
            : bytes[0] << 21 | bytes[1] << 14 | bytes[2] << 7 | bytes[3];

    private static ArraySegment<byte> FindPicture(byte[] tag, byte version, CancellationToken token)
    {
        ArraySegment<byte> fallback = default;
        var offset = 0;
        while (offset <= tag.Length - 10)
        {
            token.ThrowIfCancellationRequested();
            var frame = tag.AsSpan(offset, 10);
            var size = version == 4 ? Synchsafe(frame[4..]) : BinaryPrimitives.ReadInt32BigEndian(frame[4..]);
            offset += 10;
            if (size <= 0 || size > tag.Length - offset)
            {
                break;
            }

            var body = tag.AsSpan(offset, size);
            offset += size;
            if (!frame.StartsWith("APIC"u8) || frame[9] != 0 || body[0] > 3)
            {
                continue;
            }

            // APIC stores encoding, terminated MIME type, picture type, terminated description, then image bytes.
            var mimeEnd = body[1..].IndexOf((byte)0) + 1;
            if (mimeEnd <= 1 || mimeEnd + 2 >= size)
            {
                continue;
            }

            var description = body[(mimeEnd + 2)..];
            var skip = body[0] is 1 or 2
                ? (MemoryMarshal.Cast<byte, ushort>(description).IndexOf((ushort)0) + 1) * 2
                : description.IndexOf((byte)0) + 1;
            if (skip == 0 || skip >= description.Length)
            {
                continue;
            }

            var count = description.Length - skip;
            var image = new ArraySegment<byte>(tag, offset - count, count);
            if (body[mimeEnd + 1] == 3)
            {
                return image;
            }

            if (fallback.Count == 0)
            {
                fallback = image;
            }
        }

        return fallback;
    }
}
