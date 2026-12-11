using System.Globalization;

namespace Flick;

/// <summary>Why a developer utility gave no value; the message is the row's title (<c>DevError</c> of <c>devutils/mod.rs</c>).</summary>
internal sealed class DevException(string message) : Exception(message)
{
    /// <summary>Base64 input that is not strict standard base64.</summary>
    public static DevException Base64() => new("not valid base64");

    /// <summary>Decoded bytes that are not UTF-8.</summary>
    public static DevException NotText() => new("result is not UTF-8 text");

    /// <summary>Neither a timestamp nor a date.</summary>
    public static DevException Time() => new("not a timestamp or date");
}

/// <summary>Which developer utility a command runs.</summary>
internal enum DevOp
{
    /// <summary>UUID v4.</summary>
    UuidV4,

    /// <summary>UUID v7.</summary>
    UuidV7,

    /// <summary>ULID.</summary>
    Ulid,

    /// <summary>Random password of <see cref="DevCommand.Length"/> characters.</summary>
    Password,

    /// <summary>Base64 encode.</summary>
    Base64Encode,

    /// <summary>Base64 decode.</summary>
    Base64Decode,

    /// <summary>Percent-encode.</summary>
    UrlEncode,

    /// <summary>Percent-decode.</summary>
    UrlDecode,

    /// <summary>SHA-256.</summary>
    Sha256,

    /// <summary>SHA-512.</summary>
    Sha512,

    /// <summary>Now, or the timestamp or date in <see cref="DevCommand.Argument"/>.</summary>
    Timestamp,

    /// <summary>Pretty JSON.</summary>
    Json,
}

/// <summary>A parsed developer-utility command.</summary>
/// <param name="Op">What to run.</param>
/// <param name="Argument">The text it runs on; null for none.</param>
/// <param name="Length">Password length asked for.</param>
internal sealed record DevCommand(DevOp Op, string? Argument = null, int Length = 0)
{
    /// <summary>Reads "uuid v7", "pw 32", "b64 enc text", "url dec text", "sha256 text", "ts [arg]", "json text"; null for anything else.</summary>
    public static DevCommand? Parse(string text)
    {
        var (word, rest) = Split(text.Trim());
        var argument = rest.Length == 0 ? null : rest;
        var lower = word.ToLowerInvariant();
        switch (lower)
        {
            case "uuid":
                return rest.ToLowerInvariant() switch
                {
                    "" or "v4" => new(DevOp.UuidV4),
                    "v7" => new(DevOp.UuidV7),
                    _ => null,
                };
            case "ulid":
                return rest.Length == 0 ? new(DevOp.Ulid) : null;
            case "password" or "pw":
                if (argument is null)
                {
                    return new(DevOp.Password, Length: DevPassword.DefaultLength);
                }

                // Rust's usize parse: an optional '+', digits only.
                return argument[0] != '-' && ulong.TryParse(argument, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var length)
                    ? new(DevOp.Password, Length: (int)Math.Min(length, int.MaxValue))
                    : null;
            case "b64" or "base64" or "url":
                var (operation, value) = Split(rest);
                if (value.Length == 0)
                {
                    return null;
                }

                var url = lower == "url";
                return operation.ToLowerInvariant() switch
                {
                    "enc" or "encode" => new(url ? DevOp.UrlEncode : DevOp.Base64Encode, value),
                    "dec" or "decode" => new(url ? DevOp.UrlDecode : DevOp.Base64Decode, value),
                    _ => null,
                };
            case "sha256":
                return argument is null ? null : new(DevOp.Sha256, argument);
            case "sha512":
                return argument is null ? null : new(DevOp.Sha512, argument);
            case "ts" or "timestamp":
                return new(DevOp.Timestamp, argument);
            case "json":
                return argument is null ? null : new(DevOp.Json, argument);
            default:
                return null;
        }
    }

    /// <summary>Rust's <c>split_once(char::is_whitespace)</c>, then <c>trim_start</c> on the rest.</summary>
    private static (string Head, string Tail) Split(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return (text[..i], text[(i + 1)..].TrimStart());
            }
        }

        return (text, string.Empty);
    }
}
