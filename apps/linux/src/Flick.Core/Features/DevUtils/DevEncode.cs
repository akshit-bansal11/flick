using System.Security.Cryptography;
using System.Text;

namespace Flick;

/// <summary>Base64, percent-encoding and SHA hashes (<c>devutils/encode.rs</c>, <c>hash.rs</c>).</summary>
internal static class DevEncode
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    /// <summary>UTF-8 that throws on invalid bytes instead of replacing them.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Standard base64 with padding.</summary>
    public static string Base64Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    /// <summary>Standard base64 to UTF-8 text, as strictly as the Rust <c>base64</c> crate: padding required, no stray bits.</summary>
    public static string Base64Decode(string text)
    {
        var symbols = text.Trim();
        if (symbols.Length % 4 != 0)
        {
            throw DevException.Base64();
        }

        var padding = symbols.Length - symbols.TrimEnd('=').Length;
        if (padding > 2)
        {
            throw DevException.Base64();
        }

        var values = new List<int>(symbols.Length);
        foreach (var symbol in symbols.AsSpan(0, symbols.Length - padding))
        {
            var value = Alphabet.IndexOf(symbol, StringComparison.Ordinal);
            if (value < 0)
            {
                throw DevException.Base64();
            }

            values.Add(value);
        }

        var bytes = new List<byte>(values.Count);
        var index = 0;
        for (; index + 4 <= values.Count; index += 4)
        {
            var chunk = (values[index] << 18) | (values[index + 1] << 12) | (values[index + 2] << 6) | values[index + 3];
            bytes.AddRange([(byte)(chunk >> 16), (byte)((chunk >> 8) & 0xff), (byte)(chunk & 0xff)]);
        }

        switch (values.Count - index)
        {
            case 0:
                break;
            case 2:
                var (a2, b2) = (values[index], values[index + 1]);
                if ((b2 & 0x0f) != 0)
                {
                    throw DevException.Base64();
                }

                bytes.Add((byte)((a2 << 2) | (b2 >> 4)));
                break;
            case 3:
                var (a3, b3, c3) = (values[index], values[index + 1], values[index + 2]);
                if ((c3 & 0x03) != 0)
                {
                    throw DevException.Base64();
                }

                bytes.AddRange([(byte)((a3 << 2) | (b3 >> 4)), (byte)(((b3 & 0x0f) << 4) | (c3 >> 2))]);
                break;
            default:
                throw DevException.Base64();
        }

        return Text([.. bytes]);
    }

    /// <summary>Percent-encodes every byte but the RFC 3986 unreserved characters, uppercase hex.</summary>
    public static string UrlEncode(string text) => Uri.EscapeDataString(text);

    /// <summary>Decodes <c>%XX</c> escapes (others stay as typed, <c>+</c> included) to UTF-8 text.</summary>
    public static string UrlDecode(string text)
    {
        var source = Encoding.UTF8.GetBytes(text);
        var bytes = new List<byte>(source.Length);
        for (var index = 0; index < source.Length;)
        {
            if (source[index] == '%' && index + 2 < source.Length && Hex(source[index + 1]) is { } high && Hex(source[index + 2]) is { } low)
            {
                bytes.Add((byte)((high << 4) | low));
                index += 3;
            }
            else
            {
                bytes.Add(source[index]);
                index++;
            }
        }

        return Text([.. bytes]);
    }

    /// <summary>SHA-256 of the UTF-8 bytes, lowercase hex.</summary>
    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>SHA-512 of the UTF-8 bytes, lowercase hex.</summary>
    public static string Sha512(string text) => Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(text)));

    private static int? Hex(byte value) => value switch
    {
        >= (byte)'0' and <= (byte)'9' => value - '0',
        >= (byte)'a' and <= (byte)'f' => value - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => value - 'A' + 10,
        _ => null,
    };

    private static string Text(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw DevException.NotText();
        }
    }
}
