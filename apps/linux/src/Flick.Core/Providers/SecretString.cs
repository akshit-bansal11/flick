using System.Text;

namespace Flick;

/// <summary>
/// A secret in memory (ADR-011 rule 5): the characters live in an array that <see cref="Dispose"/> zeroes, and <see cref="ToString"/>
/// prints <c>[REDACTED]</c>, so a secret never reaches a log or an exception message by accident. Dispose it as soon as the request
/// is built. The string <see cref="Reveal"/> makes for a header cannot be zeroed; ADR-011 accepts that copy, as it does reqwest's
/// <c>HeaderValue</c> on Windows.
/// </summary>
internal sealed class SecretString : IDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly char[] value;
    private bool disposed;

    /// <summary>A copy of <paramref name="text"/>; the caller clears its own buffer.</summary>
    public SecretString(ReadOnlySpan<char> text) => value = text.ToArray();

    /// <summary>Number of characters.</summary>
    public int Length => Chars.Length;

    /// <summary>The characters, until disposed.</summary>
    public ReadOnlySpan<char> Chars
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return value;
        }
    }

    /// <summary>The secret held in UTF-8 <paramref name="bytes"/>; null when they are not valid UTF-8. The caller clears <paramref name="bytes"/>.</summary>
    public static SecretString? FromUtf8(ReadOnlySpan<byte> bytes)
    {
        char[] chars;
        try
        {
            chars = new char[StrictUtf8.GetCharCount(bytes)];
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        StrictUtf8.GetChars(bytes, chars);
        var secret = new SecretString(chars);
        Array.Clear(chars);
        return secret;
    }

    /// <summary>The value as UTF-8 bytes, for the keyring call. The caller clears the array right after.</summary>
    public byte[] ToUtf8()
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(Chars)];
        Encoding.UTF8.GetBytes(Chars, bytes);
        return bytes;
    }

    /// <summary>The value as a string, only to build a request header or URL. Never log it, store it or hand it to the UI.</summary>
    public string Reveal() => new(Chars);

    /// <summary>Zeroes the characters. Safe to call twice.</summary>
    public void Dispose()
    {
        Array.Clear(value);
        disposed = true;
    }

    /// <summary>Always <c>[REDACTED]</c>.</summary>
    public override string ToString() => Redactor.Mask;
}
