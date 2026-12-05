using System.Text;

namespace Flick;

/// <summary>One dispatched server-sent event.</summary>
/// <param name="Event">The <c>event:</c> field, if any.</param>
/// <param name="Data">The <c>data:</c> lines joined with a newline.</param>
internal sealed record SseEvent(string? Event, string Data);

/// <summary>
/// Incremental server-sent events parser, a port of <c>crates/providers/src/sse.rs</c> pinned by <c>vectors/sse.txt</c>: bytes arrive
/// in any split; CR, LF and CRLF end a line; a leading BOM is dropped; comments and unknown fields are ignored; a blank line dispatches
/// the event when it has data. A line or event over 1 MiB is a decode error, and the parser must not be reused after one.
/// </summary>
internal sealed class SseParser
{
    /// <summary>Longest accepted line, in bytes.</summary>
    public const int MaxLineBytes = 1 << 20;

    /// <summary>Largest accepted event data, in bytes of UTF-8 as Rust counts them.</summary>
    public const int MaxEventBytes = 1 << 20;

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly List<byte> line = [];
    private bool skipLf;
    private bool started;
    private string? eventName;
    private StringBuilder? data;
    private int dataBytes;

    /// <summary>Feeds <paramref name="chunk"/> and returns the events it completed.</summary>
    public List<SseEvent> Push(ReadOnlySpan<byte> chunk)
    {
        List<SseEvent> output = [];
        foreach (var b in chunk)
        {
            var lf = b == (byte)'\n';
            var skip = skipLf;
            skipLf = false;
            if (skip && lf)
            {
                continue;
            }

            if (b is (byte)'\r' or (byte)'\n')
            {
                skipLf = b == (byte)'\r';
                var raw = line.ToArray();
                line.Clear();
                EndLine(raw, output);
            }
            else
            {
                if (line.Count >= MaxLineBytes)
                {
                    throw ProviderException.Decode("sse line too long");
                }

                line.Add(b);
            }
        }

        return output;
    }

    private void EndLine(ReadOnlySpan<byte> raw, List<SseEvent> output)
    {
        if (!started)
        {
            started = true;
            if (raw.StartsWith(Bom))
            {
                raw = raw[Bom.Length..];
            }
        }

        if (raw.IsEmpty)
        {
            if (data is not null)
            {
                output.Add(new SseEvent(eventName, data.ToString()));
                data = null;
                dataBytes = 0;
            }

            eventName = null;
            return;
        }

        if (raw[0] == (byte)':')
        {
            return;
        }

        var text = Encoding.UTF8.GetString(raw);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var field = colon < 0 ? text : text[..colon];
        var value = colon < 0 ? string.Empty : text[(colon + 1)..];
        if (value.StartsWith(' '))
        {
            value = value[1..];
        }

        switch (field)
        {
            case "event":
                eventName = value;
                break;
            case "data":
                var size = Encoding.UTF8.GetByteCount(value);
                if (data is null)
                {
                    data = new StringBuilder(value);
                    dataBytes = size;
                }
                else
                {
                    if (dataBytes + 1 + size > MaxEventBytes)
                    {
                        throw ProviderException.Decode("sse event too large");
                    }

                    data.Append('\n').Append(value);
                    dataBytes += 1 + size;
                }

                break;
        }
    }
}
