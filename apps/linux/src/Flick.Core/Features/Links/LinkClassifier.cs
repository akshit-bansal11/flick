using System.Buffers;
using System.Text;

namespace Flick;

/// <summary>What typed text points at.</summary>
/// <param name="IsUrl">True for an <c>http</c> or <c>https</c> URL, false for an absolute path.</param>
/// <param name="Text">The normalised URL, or the path with <c>~</c> and <c>$HOME</c> expanded.</param>
internal sealed record LinkTarget(bool IsUrl, string Text)
{
    /// <summary><c>url</c> or <c>path</c>, as carried in an item's payload.</summary>
    public string Kind => IsUrl ? "url" : "path";
}

/// <summary>
/// Decides whether typed text is a link or a path: <c>classify</c> of <c>crates/features/src/links/mod.rs</c> with Linux paths, as the Mac
/// app does it, held to the <c>any</c> rows of <c>vectors/links.txt</c>. Pure: no disk, no environment, no network.
/// </summary>
internal static class LinkClassifier
{
    /// <summary>Longest text that is classified at all, and longest normalised target that is offered, in UTF-8 bytes.</summary>
    public const int MaxLength = 2048;

    // Top-level domains a bare domain may end in. File extensions that are also domains (md, py, rs, sh, pl, zip, mov) are left out on
    // purpose so file names are not links.
    private static readonly HashSet<string> Tlds = new(StringComparer.Ordinal)
    {
        "com", "org", "net", "io", "dev", "app", "ai", "co", "in", "uk", "de", "fr", "us", "edu", "gov", "info", "me", "tv", "xyz", "tech", "cloud", "site", "online",
    };

    // Document, media and archive types a typed path may open directly. Every other file opens its folder, so programs, scripts and
    // unknown types never run.
    private static readonly HashSet<string> SafeExtensions = new(StringComparer.Ordinal)
    {
        "pdf", "txt", "md", "rtf", "csv", "log", "json", "xml", "yaml", "yml", "toml", "ini", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt",
        "ods", "odp", "epub", "png", "jpg", "jpeg", "gif", "webp", "bmp", "svg", "ico", "tif", "tiff", "heic", "mp3", "wav", "flac", "ogg", "m4a",
        "aac", "mp4", "mkv", "mov", "avi", "webm", "wmv", "zip", "7z", "rar", "tar", "gz",
    };

    // Never in a path: they would break any quoting downstream.
    private static readonly SearchValues<char> BadPathCharacters = SearchValues.Create("<>\"|?*");

    // Where the authority of a bare domain ends.
    private static readonly SearchValues<char> AuthorityEnd = SearchValues.Create("/?#");

    private static readonly string[] HomePrefixes = ["~", "${HOME}", "$HOME"];

    /// <summary>Classifies <paramref name="text"/> as a URL or a path; null for neither. <paramref name="home"/> is the user's home folder, for <c>~</c> and <c>$HOME</c>.</summary>
    public static LinkTarget? Classify(string text, string home)
    {
        // Control characters (newlines included) are checked before trimming so they cannot hide.
        if (text.Any(char.IsControl))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.Length == 0 || Encoding.UTF8.GetByteCount(trimmed) > MaxLength)
        {
            return null;
        }

        var found = ClassifyPath(trimmed, home) is { } path ? new LinkTarget(false, path) : ClassifyUrl(trimmed) is { } url ? new LinkTarget(true, url) : null;

        // Normalising can grow the text; a target that Execute would refuse to classify again is never offered.
        return found is not null && Encoding.UTF8.GetByteCount(found.Text) <= MaxLength ? found : null;
    }

    /// <summary>True when the last name in <paramref name="path"/> has an extension on the safe list. A string check, no disk access.</summary>
    public static bool IsSafeDocument(string path)
    {
        var trimmed = path.TrimEnd('/');
        var name = trimmed[(trimmed.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot >= 0 && SafeExtensions.Contains(name[(dot + 1)..].ToLowerInvariant());
    }

    /// <summary>
    /// What Enter opens for an existing real path: a folder or a safe document opens itself, any other file opens the folder that holds it.
    /// Pure, so the decision is testable without the shell.
    /// </summary>
    public static string? OpenTarget(string real, bool isDirectory) =>
        isDirectory || IsSafeDocument(real) ? real : Path.GetDirectoryName(real) is { Length: > 0 } parent ? parent : null;

    private static string? ClassifyUrl(string text)
    {
        if (text.Any(char.IsWhiteSpace) || text.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        var explicitScheme = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if ((!explicitScheme && !IsBareDomain(text)) || !Uri.TryCreate(explicitScheme ? text : "https://" + text, UriKind.Absolute, out var uri))
        {
            return null;
        }

        // `https://bank.com@evil.com` hides the real host; never offer it. Only http and https, never another scheme.
        var ok = uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.Host.All(char.IsAscii) && uri.UserInfo.Length == 0;
        return ok ? uri.AbsoluteUri : null;
    }

    // host[.host]*.tld[:port][/path][?query][#fragment] with tld on the list.
    private static bool IsBareDomain(string text)
    {
        var end = text.AsSpan().IndexOfAny(AuthorityEnd);
        var authority = end < 0 ? text : text[..end];
        var colon = authority.IndexOf(':', StringComparison.Ordinal);
        var host = colon < 0 ? authority : authority[..colon];
        if (colon >= 0)
        {
            var port = authority[(colon + 1)..];
            if (port.Length is 0 or > 5 || !port.All(char.IsAsciiDigit))
            {
                return false;
            }
        }

        var labels = host.Split('.');
        return labels.Length >= 2 && labels.All(ValidLabel) && Tlds.Contains(labels[^1].ToLowerInvariant());
    }

    private static bool ValidLabel(string label) =>
        label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static string? ClassifyPath(string text, string home)
    {
        var expanded = text;
        foreach (var prefix in HomePrefixes)
        {
            if (text.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                expanded = home.TrimEnd('/') + text[prefix.Length..];
                break;
            }
        }

        var ok = expanded.StartsWith('/') && expanded.Length > 1 && !expanded.AsSpan().ContainsAny(BadPathCharacters) && !expanded.Split('/').Contains("..");
        return ok ? expanded : null;
    }
}
