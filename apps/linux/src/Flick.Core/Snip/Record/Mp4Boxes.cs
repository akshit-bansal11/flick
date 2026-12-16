using System.Buffers.Binary;
using System.Text;

namespace Flick;

/// <summary>A top-level ISO BMFF (MP4) box scanner (<c>crates/snip/src/record/mp4.rs</c>): checks that a recording is fragmented, and so survives a crash up to its last fragment.</summary>
internal static class Mp4Boxes
{
    /// <summary>
    /// Top-level boxes in order, as (four-character type, size in bytes). Stops at the first box that is cut off or malformed, so a file
    /// truncated mid-write still lists every whole box before the cut.
    /// </summary>
    public static IReadOnlyList<(string Type, ulong Size)> Boxes(ReadOnlySpan<byte> data)
    {
        List<(string, ulong)> output = [];
        var at = 0L;
        while (at + 8 <= data.Length)
        {
            var head = data[(int)at..];
            var size32 = BinaryPrimitives.ReadUInt32BigEndian(head);
            var kind = Encoding.Latin1.GetString(head[4..8]);
            ulong size;
            if (size32 == 0)
            {
                size = (ulong)(data.Length - at);
            }
            else if (size32 == 1)
            {
                if (at + 16 > data.Length)
                {
                    break;
                }

                size = BinaryPrimitives.ReadUInt64BigEndian(head[8..]);
            }
            else
            {
                size = size32;
            }

            var header = size32 == 1 ? 16UL : 8UL;
            if (size < header || size > (ulong)(data.Length - at))
            {
                break;
            }

            output.Add((kind, size));
            at += (long)size;
        }

        return output;
    }

    /// <summary>Whether <paramref name="data"/> is a fragmented MP4: a <c>moov</c> plus at least one <c>moof</c>.</summary>
    public static bool IsFragmented(ReadOnlySpan<byte> data)
    {
        var boxes = Boxes(data);
        return boxes.Any(b => b.Type == "moov") && boxes.Any(b => b.Type == "moof");
    }
}
