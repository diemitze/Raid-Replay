using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace RaidReplay
{
    // Managed RGB PNG writer. No Unity calls or FFmpeg required on this path.
    // Reuse both the scanline and compressed storage across the sequence.
    internal sealed class FilmExportPng
    {
        static readonly uint[] crc = BuildCrcTable();
        readonly byte[] header = new byte[13];
        readonly byte[] row;
        readonly MemoryStream compressed = new();
        readonly int height;

        internal FilmExportPng(int width, int height)
        {
            this.height = height;
            row = new byte[1 + width * 3];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            header[8] = 8; // Eight bits per channel, no alpha or interlace.
            header[9] = 2;
        }

        internal void Write(Stream file, byte[] rgba)
        {
            file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
            Chunk(file, "IHDR"u8, header);
            Chunk(file, "sRGB"u8, [0]);
            compressed.SetLength(0);
            using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            {
                for (int y = height - 1; y >= 0; y--)
                {
                    // Unity's origin is bottom left. PNG starts at the top.
                    int src = y * (rgba.Length / height);
                    for (int x = 1; x < row.Length; x += 3, src += 4)
                    {
                        row[x] = rgba[src];
                        row[x+1] = rgba[src+1];
                        row[x+2] = rgba[src+2];
                    }
                    z.Write(row);
                }
            }
            Chunk(file, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
            Chunk(file, "IEND"u8, []);
        }

        static void Chunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            file.Write(word);
            file.Write(type);
            file.Write(data);
            uint value = uint.MaxValue;
            foreach (byte b in type) value = crc[(byte)(value ^ b)] ^ (value >> 8);
            foreach (byte b in data) value = crc[(byte)(value ^ b)] ^ (value >> 8);
            BinaryPrimitives.WriteUInt32BigEndian(word, ~value);
            file.Write(word);
        }

        static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint x = i;
                for (int j = 0; j < 8; j++) x = (x >> 1) ^ ((x & 1) == 1 ? 0xedb88320u : 0u);
                table[i] = x;
            }
            return table;
        }
    }
}
