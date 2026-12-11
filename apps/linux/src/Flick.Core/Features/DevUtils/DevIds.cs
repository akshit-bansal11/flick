using System.Text;

namespace Flick;

/// <summary>UUID v4 and v7 (RFC 9562) and ULID (<c>devutils/ids.rs</c>). Callers pass the random bytes, so tests can pin them.</summary>
internal static class DevIds
{
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>UUID v4 from 16 random bytes: version 4, variant 10.</summary>
    public static string UuidV4(byte[] random)
    {
        var bytes = (byte[])random.Clone();
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return Format(bytes);
    }

    /// <summary>UUID v7: the low 48 bits of <paramref name="nowMs"/> big-endian, version 7, variant 10, then the random bytes.</summary>
    public static string UuidV7(ulong nowMs, byte[] random)
    {
        var bytes = (byte[])random.Clone();
        for (var index = 0; index < 6; index++)
        {
            bytes[index] = (byte)(nowMs >> (8 * (5 - index)));
        }

        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x70);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return Format(bytes);
    }

    /// <summary>ULID: 48-bit Unix ms then 80 random bits, as 26 Crockford base32 characters.</summary>
    public static string Ulid(ulong nowMs, byte[] random)
    {
        // 128 bits; read as the low bits of a 130-bit number whose top two bits are zero (26 * 5 = 130).
        var bits = new byte[16];
        for (var index = 0; index < 6; index++)
        {
            bits[index] = (byte)(nowMs >> (8 * (5 - index)));
        }

        random.AsSpan(0, Math.Min(10, random.Length)).CopyTo(bits.AsSpan(6));
        var text = new StringBuilder(26);
        for (var index = 0; index < 26; index++)
        {
            var start = (5 * index) - 2;
            var value = 0;
            for (var bit = Math.Max(start, 0); bit < start + 5; bit++)
            {
                value |= ((bits[bit / 8] >> (7 - (bit % 8))) & 1) << (start + 4 - bit);
            }

            text.Append(Crockford[value]);
        }

        return text.ToString();
    }

    private static string Format(byte[] bytes)
    {
        var hex = Convert.ToHexStringLower(bytes);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }
}

/// <summary>Random passwords (<c>devutils/password.rs</c>).</summary>
internal static class DevPassword
{
    /// <summary>Shortest password made.</summary>
    public const int MinLength = 4;

    /// <summary>Longest password made.</summary>
    public const int MaxLength = 128;

    /// <summary>Length when none is asked.</summary>
    public const int DefaultLength = 20;

    private static readonly string[] Sets =
        ["abcdefghijklmnopqrstuvwxyz", "ABCDEFGHIJKLMNOPQRSTUVWXYZ", "0123456789", "!@#$%^&*()-_=+[]{};:,.?"];

    private static readonly string All = string.Concat(Sets);

    /// <summary>
    /// <paramref name="length"/> characters (clamped to 4..128) with at least one lowercase, uppercase, digit and symbol;
    /// <paramref name="below"/>(k) returns a uniform number in <c>0..k-1</c>.
    /// </summary>
    public static string Make(int length, Func<int, int> below)
    {
        var count = Math.Clamp(length, MinLength, MaxLength);
        var chars = new List<char>(count);
        foreach (var set in Sets)
        {
            chars.Add(set[below(set.Length)]);
        }

        while (chars.Count < count)
        {
            chars.Add(All[below(All.Length)]);
        }

        // Fisher-Yates, so the guaranteed classes are not always first.
        for (var index = chars.Count - 1; index >= 1; index--)
        {
            var other = below(index + 1);
            (chars[index], chars[other]) = (chars[other], chars[index]);
        }

        return new string([.. chars]);
    }
}
