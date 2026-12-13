using System;
using System.IO;
using System.IO.Compression;

namespace NexusStudio.AppCore.Bridge;

/// <summary>A minimal PNG writer for RGBA pixels (screenshots): filter 0 rows, zlib, CRC.</summary>
public static class Png
{
    private static readonly uint[] Crc = MakeCrc();

    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            int row = width * 4;
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(rgba.Slice(y * row, row));
            }
        }

        using var png = new MemoryStream();
        png.Write(stackalloc byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A });
        Span<byte> header = stackalloc byte[13];
        BE(header, 0, (uint)width);
        BE(header, 4, (uint)height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.GetBuffer().AsSpan(0, (int)raw.Length));
        Chunk(png, "IEND", ReadOnlySpan<byte>.Empty);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> b4 = stackalloc byte[4];
        BE(b4, 0, (uint)data.Length);
        s.Write(b4);
        Span<byte> t = stackalloc byte[4] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
        s.Write(t);
        s.Write(data);
        uint c = 0xFFFFFFFF;
        foreach (byte x in t)
        {
            c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        }

        foreach (byte x in data)
        {
            c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        }

        BE(b4, 0, c ^ 0xFFFFFFFF);
        s.Write(b4);
    }

    private static void BE(Span<byte> b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static uint[] MakeCrc()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
