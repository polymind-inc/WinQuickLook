using System;
using System.Buffers.Binary;

// GDI+ can return dimensions for an incomplete PNG. Check the original bytes
// before decoding, including the CRC over each chunk's type and data.
public static class StorePngIntegrity
{
    private static readonly uint[] CrcTable = CreateCrcTable();

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value >> 1) ^ ((value & 1) == 0 ? 0U : 0xedb88320U);
            }
            table[i] = value;
        }
        return table;
    }

    public static bool IsComplete(byte[] bytes)
    {
        ReadOnlySpan<byte> png = bytes;
        if (png.Length < 8 || BinaryPrimitives.ReadUInt64BigEndian(png) != 0x89504e470d0a1a0aUL)
            return false;

        bool hasData = false;
        for (int offset = 8; offset <= png.Length - 12;)
        {
            var chunk = png.Slice(offset);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(chunk);
            if (length > chunk.Length - 12)
                return false;

            int size = (int)length;
            uint crc = uint.MaxValue;
            foreach (byte value in chunk.Slice(4, size + 4))
                crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xff];
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(chunk.Slice(size + 8)))
                return false;

            uint type = BinaryPrimitives.ReadUInt32BigEndian(chunk.Slice(4));
            if ((offset == 8) != (type == 0x49484452)) // IHDR
                return false;
            if (type == 0x49444154 && size > 0) // IDAT
                hasData = true;
            if (type == 0x49454e44) // IEND
                return hasData && size == 0 && chunk.Length == 12;

            offset += size + 12;
        }
        return false;
    }
}
