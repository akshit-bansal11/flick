using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Flick;

/// <summary>
/// The PNG reading and writing the snip needs, on the standard library's zlib (<c>imaging.rs</c> <c>to_png</c>, <c>fit_long_edge</c>):
/// writes 8-bit RGBA, reads the 8-bit RGB and RGBA files the screenshot portal writes. Pure, so it runs off the UI thread and in tests;
/// no image library is added.
/// </summary>
internal static class SnipPng
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = MakeCrcTable();

    /// <summary>Encodes <paramref name="rgba"/> (4 bytes a pixel) as an 8-bit RGBA PNG, every alpha set to 255 (<c>make_opaque</c>).</summary>
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var line = new byte[(width * 4) + 1];
            for (var y = 0; y < height; y++)
            {
                // Filter type 0 (none) for every line: screenshots compress well enough, and encoding stays fast.
                line[0] = 0;
                rgba.Slice(y * width * 4, width * 4).CopyTo(line.AsSpan(1));
                for (var x = 4; x < line.Length; x += 4)
                {
                    line[x] = 255;
                }

                zlib.Write(line);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        using var png = new MemoryStream();
        png.Write(Signature);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>
    /// Decodes an 8-bit, non-interlaced RGB or RGBA PNG into RGBA bytes. Throws <see cref="InvalidDataException"/> for anything else or a
    /// damaged file.
    /// </summary>
    public static (byte[] Rgba, int Width, int Height) Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < Signature.Length || !png[..Signature.Length].SequenceEqual(Signature))
        {
            throw new InvalidDataException("not a PNG file");
        }

        int width = 0, height = 0, channels = 0;
        using var compressed = new MemoryStream();
        var at = Signature.Length;
        while (at + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            if (length < 0 || at + 12 + length > png.Length)
            {
                throw new InvalidDataException("a PNG chunk is cut short");
            }

            var type = Encoding.ASCII.GetString(png.Slice(at + 4, 4));
            var data = png.Slice(at + 8, length);
            at += 12 + length;
            if (type == "IHDR")
            {
                if (length < 13)
                {
                    throw new InvalidDataException("the PNG header is cut short");
                }

                (width, height) = (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data[4..]));
                channels = data[9] switch
                {
                    2 => 3,
                    6 => 4,
                    _ => 0,
                };
                if (data[8] != 8 || channels == 0 || data[12] != 0 || width <= 0 || height <= 0 || (long)width * height > 1L << 28)
                {
                    throw new InvalidDataException("only 8-bit, non-interlaced RGB and RGBA PNG files are read");
                }
            }
            else if (type == "IDAT")
            {
                compressed.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }
        }

        if (channels == 0)
        {
            throw new InvalidDataException("the PNG has no header");
        }

        var stride = width * channels;
        var lines = new byte[(stride + 1) * height];
        compressed.Position = 0;
        try
        {
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            zlib.ReadExactly(lines);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("the PNG image data is cut short");
        }

        var rgba = new byte[width * height * 4];
        var previous = new byte[stride];
        var current = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var filter = lines[y * (stride + 1)];
            lines.AsSpan((y * (stride + 1)) + 1, stride).CopyTo(current);
            Unfilter(filter, current, previous, channels);
            for (var x = 0; x < width; x++)
            {
                var (source, target) = (x * channels, ((y * width) + x) * 4);
                rgba[target] = current[source];
                rgba[target + 1] = current[source + 1];
                rgba[target + 2] = current[source + 2];
                rgba[target + 3] = channels == 4 ? current[source + 3] : (byte)255;
            }

            (previous, current) = (current, previous);
        }

        return (rgba, width, height);
    }

    /// <summary>
    /// <paramref name="rgba"/> scaled so its long edge fits <paramref name="maxEdge"/> (<see cref="SnipPixels.FitLongEdge"/>), each output
    /// pixel the average of the source pixels it covers; unchanged when it already fits.
    /// </summary>
    public static (byte[] Rgba, int Width, int Height) FitLongEdge(byte[] rgba, int width, int height, int maxEdge)
    {
        var (w, h) = SnipPixels.FitLongEdge(width, height, maxEdge);
        if (w == width && h == height)
        {
            return (rgba, width, height);
        }

        // The source span [from, to) that output cell `i` of `cells` covers out of `size`, at least one pixel wide.
        static (int From, int To) Covered(int i, int cells, int size)
        {
            var from = (int)((long)i * size / cells);
            return (from, Math.Max((int)((long)(i + 1) * size / cells), from + 1));
        }

        var output = new byte[w * h * 4];
        Span<long> sum = stackalloc long[4];
        for (var y = 0; y < h; y++)
        {
            var (y0, y1) = Covered(y, h, height);
            for (var x = 0; x < w; x++)
            {
                var (x0, x1) = Covered(x, w, width);
                sum.Clear();
                for (var sy = y0; sy < y1; sy++)
                {
                    for (var sx = x0; sx < x1; sx++)
                    {
                        for (var c = 0; c < 4; c++)
                        {
                            sum[c] += rgba[(((sy * width) + sx) * 4) + c];
                        }
                    }
                }

                var count = (long)(y1 - y0) * (x1 - x0);
                for (var c = 0; c < 4; c++)
                {
                    output[(((y * w) + x) * 4) + c] = (byte)(sum[c] / count);
                }
            }
        }

        return (output, w, h);
    }

    private static void Unfilter(byte filter, byte[] line, byte[] above, int bpp)
    {
        for (var i = 0; i < line.Length; i++)
        {
            int left = i >= bpp ? line[i - bpp] : 0, up = above[i], corner = i >= bpp ? above[i - bpp] : 0;
            line[i] = filter switch
            {
                0 => line[i],
                1 => (byte)(line[i] + left),
                2 => (byte)(line[i] + up),
                3 => (byte)(line[i] + ((left + up) / 2)),
                4 => (byte)(line[i] + Paeth(left, up, corner)),
                _ => throw new InvalidDataException("unknown PNG filter"),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var (pa, pb, pc) = (Math.Abs(p - a), Math.Abs(p - b), Math.Abs(p - c));
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void Chunk(MemoryStream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var name = Encoding.ASCII.GetBytes(type);
        png.Write(name);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(Crc(0xFFFFFFFFu, name), data) ^ 0xFFFFFFFFu);
        png.Write(number);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
