using System.Text.RegularExpressions;

namespace Flick;

/// <summary>The kind of secret that was recognised (<c>SecretKind</c> in <c>crates/launcher-core/src/detect.rs</c>).</summary>
internal enum SecretKind
{
    /// <summary>Anthropic <c>sk-ant-</c> key.</summary>
    Anthropic,

    /// <summary>OpenAI-style <c>sk-</c> key.</summary>
    OpenAi,

    /// <summary>GitHub token.</summary>
    GitHub,

    /// <summary>AWS access key id.</summary>
    Aws,

    /// <summary>Slack token.</summary>
    Slack,

    /// <summary>Google API key.</summary>
    Google,

    /// <summary><c>Bearer</c> authorization token.</summary>
    Bearer,

    /// <summary>JSON web token.</summary>
    Jwt,

    /// <summary>PEM private key header.</summary>
    PrivateKey,

    /// <summary>Long high-entropy token.</summary>
    Generic,
}

/// <summary>
/// The secret detector of <c>detect.rs</c>: text that looks like a key or token is blocked before it is written or sent. Key patterns use
/// <c>\b</c>, so a key glued to a letter or digit (<c>risk-assessment</c>) is ignored. 40-character hex strings (git SHAs) are not secrets:
/// hex entropy is at most 4.0 and in practice below it, and a letters-and-digits mix is also required.
/// </summary>
internal static partial class SecretDetector
{
    /// <summary>The key patterns in <c>detect.rs</c> order, for the redactor (<see cref="Redactor"/>); the high-entropy check is not among them.</summary>
    public static IReadOnlyList<Regex> KeyPatterns { get; } = [Anthropic(), OpenAi(), GitHub(), Aws(), Slack(), Google(), Bearer(), Jwt(), PrivateKey()];

    /// <summary>The kind of secret <paramref name="text"/> appears to contain, or null.</summary>
    public static SecretKind? Find(string text)
    {
        if (Anthropic().IsMatch(text))
        {
            return SecretKind.Anthropic;
        }

        if (OpenAi().IsMatch(text))
        {
            return SecretKind.OpenAi;
        }

        if (GitHub().IsMatch(text))
        {
            return SecretKind.GitHub;
        }

        if (Aws().IsMatch(text))
        {
            return SecretKind.Aws;
        }

        if (Slack().IsMatch(text))
        {
            return SecretKind.Slack;
        }

        if (Google().IsMatch(text))
        {
            return SecretKind.Google;
        }

        if (Bearer().IsMatch(text))
        {
            return SecretKind.Bearer;
        }

        if (Jwt().IsMatch(text))
        {
            return SecretKind.Jwt;
        }

        if (PrivateKey().IsMatch(text))
        {
            return SecretKind.PrivateKey;
        }

        return IsGeneric(text) ? SecretKind.Generic : null;
    }

    [GeneratedRegex(@"\bsk-ant-[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex Anthropic();

    [GeneratedRegex(@"\bsk-(?:proj-)?[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAi();

    [GeneratedRegex(@"\b(?:gh[pos]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})", RegexOptions.CultureInvariant)]
    private static partial Regex GitHub();

    [GeneratedRegex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Aws();

    [GeneratedRegex(@"\bxox[abprs]-[A-Za-z0-9-]{10,}", RegexOptions.CultureInvariant)]
    private static partial Regex Slack();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z_-]{35}", RegexOptions.CultureInvariant)]
    private static partial Regex Google();

    [GeneratedRegex(@"\b(?i:bearer)\s+[A-Za-z0-9._~+/=-]{16,}", RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateKey();

    private static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '+' or '/' or '=';

    private static bool IsGeneric(string text)
    {
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && IsAllowed(text[i]))
            {
                continue;
            }

            if (i - start >= 32 && IsHighEntropyWord(text.AsSpan(start, i - start)))
            {
                return true;
            }

            start = i + 1;
        }

        return false;
    }

    private static bool IsHighEntropyWord(ReadOnlySpan<char> word)
    {
        var letters = false;
        var digits = false;
        Dictionary<char, int> counts = [];
        foreach (var c in word)
        {
            letters |= char.IsAsciiLetter(c);
            digits |= char.IsAsciiDigit(c);
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }

        if (!letters || !digits)
        {
            return false;
        }

        var entropy = 0.0;
        foreach (var count in counts.Values)
        {
            var p = (double)count / word.Length;
            entropy -= p * Math.Log2(p);
        }

        return entropy >= 4.0;
    }
}
