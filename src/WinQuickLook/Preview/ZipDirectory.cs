using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using static System.Buffers.Binary.BinaryPrimitives;

namespace WinQuickLook.Preview;

// ZipArchive.Entries materializes the entire central directory before returning the first name.
// Read only a prefix of single-volume ZIP directories, without following local header offsets.
internal static class ZipDirectory
{
    internal const int MaxItems = 64;
    internal const int MaxBytes = 256 * 1024;
    private const int EndSize = 22;
    private const int HeaderSize = 46;
    private const int Zip64EndSize = 56;
    private const int LocatorSize = 20;
    private static readonly Encoding s_utf8 = new UTF8Encoding(false, true);

    public static async Task<((string Path, long? Size)[] Entries, long Count)> ReadAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            1, FileOptions.Asynchronous | FileOptions.RandomAccess);
        var length = file.Length;
        var tail = new byte[Math.Min(length, EndSize + ushort.MaxValue + LocatorSize + Zip64EndSize)];
        var tailStart = length - tail.Length;
        file.Position = tailStart;
        await file.ReadExactlyAsync(tail, token);
        var (offset, size, count) = FindDirectory(tail, tailStart);
        if (offset < 0 || size < 0 || count < 0 || count > size / (HeaderSize + 1) || (count == 0 && size != 0))
        {
            throw new InvalidDataException();
        }

        if (offset >= tailStart)
        {
            return (ReadEntries(tail.AsSpan((int)(offset - tailStart), (int)size), size, count, token), count);
        }

        var directory = new byte[Math.Min(size, MaxBytes)];
        file.Position = offset;
        await file.ReadExactlyAsync(directory, token);
        return (ReadEntries(directory, size, count, token), count);
    }

    private static (long Offset, long Size, long Count) FindDirectory(ReadOnlySpan<byte> tail, long start)
    {
        // A variable-length comment follows the end record and can itself contain a signature.
        for (var i = tail.Length - EndSize; i >= 0; i--)
        {
            var end = tail[i..];
            if (!end.StartsWith("PK\x05\x06"u8) || ReadUInt16LittleEndian(end[20..]) != end.Length - EndSize ||
                ReadUInt32LittleEndian(end[4..]) != 0 || ReadUInt16LittleEndian(end[8..]) != ReadUInt16LittleEndian(end[10..]))
            {
                continue;
            }

            var offset = ReadUInt32LittleEndian(end[16..]);
            var size = ReadUInt32LittleEndian(end[12..]);
            if ((long)offset + size == start + i)
            {
                return (offset, size, ReadUInt16LittleEndian(end[10..]));
            }

            // Support the fixed-size ZIP64 end record immediately before its locator.
            var position = i - LocatorSize - Zip64EndSize;
            if (position < 0)
            {
                continue;
            }

            var record = tail[position..];
            var locator = record[Zip64EndSize..];
            if (locator.StartsWith("PK\x06\x07"u8) && ReadUInt32LittleEndian(locator[4..]) == 0 &&
                ReadInt64LittleEndian(locator[8..]) == start + position && ReadUInt32LittleEndian(locator[16..]) == 1 &&
                record.StartsWith("PK\x06\x06"u8) && ReadInt64LittleEndian(record[4..]) == Zip64EndSize - 12 &&
                ReadInt64LittleEndian(record[16..]) == 0 && ReadInt64LittleEndian(record[24..]) == ReadInt64LittleEndian(record[32..]))
            {
                var offset64 = ReadInt64LittleEndian(record[48..]);
                var size64 = ReadInt64LittleEndian(record[40..]);
                if (offset64 == start + position - size64)
                {
                    return (offset64, size64, ReadInt64LittleEndian(record[32..]));
                }
            }
        }

        throw new InvalidDataException();
    }

    private static (string Path, long? Size)[] ReadEntries(ReadOnlySpan<byte> data, long size, long count, CancellationToken token)
    {
        var entries = new List<(string, long?)>();
        while (entries.Count < count && entries.Count < MaxItems)
        {
            token.ThrowIfCancellationRequested();
            if (data.Length < HeaderSize)
            {
                break;
            }

            if (!data.StartsWith("PK\x01\x02"u8) || ReadUInt16LittleEndian(data[34..]) != 0)
            {
                throw new InvalidDataException();
            }

            var nameLength = ReadUInt16LittleEndian(data[28..]);
            var entrySize = HeaderSize + nameLength + ReadUInt16LittleEndian(data[30..]) + ReadUInt16LittleEndian(data[32..]);
            if (nameLength == 0 || entrySize > size)
            {
                throw new InvalidDataException();
            }

            if (entrySize > data.Length)
            {
                break;
            }

            var bytes = data.Slice(HeaderSize, nameLength);
            var utf8 = (ReadUInt16LittleEndian(data[8..]) & 0x800) != 0;
            var name = DecodeName(bytes, utf8).Replace('\\', '/');
            if (name.AsSpan().TrimEnd('/').IsEmpty || name.AsSpan().ContainsAnyInRange('\0', '\x1f'))
            {
                throw new InvalidDataException();
            }

            // ZIP64 keeps a size that does not fit here in an extra field.
            var length = ReadUInt32LittleEndian(data[24..]);
            entries.Add((name, length == uint.MaxValue ? null : length));
            data = data[entrySize..];
            size -= entrySize;
        }

        // Only the preview limits may stop a listing early. Reject inconsistent lengths or counts.
        if ((entries.Count == count && size != 0) || size / (HeaderSize + 1) < count - entries.Count)
        {
            throw new InvalidDataException();
        }

        return entries.ToArray();
    }

    private static string DecodeName(ReadOnlySpan<byte> bytes, bool utf8)
    {
        try
        {
            return s_utf8.GetString(bytes);
        }
        catch (DecoderFallbackException) when (!utf8)
        {
            // Older Windows archivers often use the current ANSI code page without a UTF-8 flag.
            return (CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.UTF8).GetString(bytes);
        }
    }
}
