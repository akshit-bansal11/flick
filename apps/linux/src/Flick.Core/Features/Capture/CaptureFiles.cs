        // The note itself is never a link, dangling or not: LinkTarget reads the link (lstat), so a link whose target does
        // not exist yet is refused too, and FileMode.Append can never create a file outside the vault through it.
        if (new FileInfo(path).LinkTarget is not null)using System.Globalization;
using System.Text;

namespace Flick;

/// <summary>
/// The file targets: a plain Markdown file and the Obsidian daily note (the file is written directly, no plugin), as
/// <c>markdown.rs</c> and <c>obsidian.rs</c>. Paths never leave the vault. Blocking: call off the UI thread.
/// </summary>
internal static class CaptureFiles
{
    private const string DefaultFormat = "YYYY-MM-DD";

    /// <summary>Appends <paramref name="line"/> and a newline to <paramref name="path"/>, creating the file. Starts a new line first when the file does not end with one.</summary>
    public static void AppendLine(string path, string line)
    {
        var lead = string.Empty;
        if (File.Exists(path))
        {
            using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (read.Length > 0)
            {
                read.Seek(-1, SeekOrigin.End);
                lead = read.ReadByte() == '\n' ? string.Empty : "\n";
            }
        }

        using var write = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        write.Write(Encoding.UTF8.GetBytes($"{lead}{line}\n"));
    }

    /// <summary>The configured Markdown file; its folder must already exist.</summary>
    public static string MarkdownTarget(string file)
    {
        var path = file.Trim();
        if (path.Length == 0)
        {
            throw FeatureException.Other("Set a Markdown file");
        }

        var folder = Path.GetDirectoryName(path);
        return string.IsNullOrEmpty(folder) || Directory.Exists(folder) ? path : throw FeatureException.Other("The Markdown file's folder is missing");
    }

    /// <summary>Appends <paramref name="line"/> to the configured Markdown file.</summary>
    public static void AppendMarkdown(string file, string line) => AppendLine(MarkdownTarget(file), line);

    /// <summary>Daily note file name for <paramref name="date"/> from an Obsidian-style format (<c>YYYY</c>, <c>YY</c>, <c>MM</c>, <c>DD</c>).</summary>
    public static string DailyFileName(string format, DateOnly date)
    {
        var pattern = format.Trim().Length == 0 ? DefaultFormat : format.Trim();
        var name = pattern
            .Replace("YYYY", date.Year.ToString("D4", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("YY", (date.Year % 100).ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("MM", date.Month.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("DD", date.Day.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return name is "" or "." or ".." || name.AsSpan().IndexOfAny('/', '\', ':') >= 0
            ? throw FeatureException.Other("The daily note format is not a file name")
            : name + ".md";
    }

    /// <summary>True for a relative folder made only of normal parts: no root, no <c>.</c>, no <c>..</c>.</summary>
    public static bool IsInside(string relative) =>
        !relative.StartsWith('/') && !relative.StartsWith('\')
        && relative.Split('/', '\').All(part => part is not ("." or ".."));

    /// <summary>Where the daily note for <paramref name="date"/> lives. Checks the vault exists and the folder stays inside it.</summary>
    public static string DailyPath(ObsidianConfig config, DateOnly date)
    {
        var vault = config.Vault.Trim();
        if (vault.Length == 0)
        {
            throw FeatureException.Other("Set your Obsidian vault folder");
        }

        if (!Directory.Exists(vault))
        {
            throw FeatureException.Other("The Obsidian vault folder does not exist");
        }

        var folder = config.DailyFolder.Trim();
        return IsInside(folder)
            ? Path.Combine(vault, folder, DailyFileName(config.DailyNoteFormat, date))
            : throw FeatureException.Other("The daily note folder must be inside the vault");
    }

    /// <summary>Creates the daily folder (the vault exists), confirms it resolves inside the vault, then appends.</summary>
    public static void AppendDaily(ObsidianConfig config, DateOnly date, string line)
    {
        var path = DailyPath(config, date);
        var folder = Path.GetDirectoryName(path) ?? throw FeatureException.Other("No daily note folder");
        var vault = RealPath(config.Vault.Trim());

        // Before creating anything: the deepest existing ancestor must already resolve inside the vault, so a linked folder cannot
        // make CreateDirectory write elsewhere.
        var existing = folder;
        while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent)
        {
            existing = parent;
        }

        if (!IsUnder(RealPath(existing), vault))
        {
            throw FeatureException.Other("The daily note folder must be inside the vault");
        }

        Directory.CreateDirectory(folder);
        if (!IsUnder(RealPath(folder), vault))
        {
            throw FeatureException.Other("The daily note folder must be inside the vault");
        }

        // The note itself is never a link, dangling or not: LinkTarget reads the link itself (lstat), so a link whose target
        // does not exist yet is refused too and FileMode.Append can never create a file outside the vault through it.
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw FeatureException.Other("The daily note is a link outside the vault");
        }

        AppendLine(path, line);
    }

    /// <summary>Resolves every symbolic link in <paramref name="path"/> (up to 16 hops), like <c>realpath</c>; a part that does not exist is kept as is.</summary>
    public static string RealPath(string path, int hops = 0)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "/";
        var current = root;
        foreach (var part in full[root.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (hops < 16 && new FileInfo(current).LinkTarget is not null && new FileInfo(current).ResolveLinkTarget(true) is { } target)
            {
                current = RealPath(target.FullName, hops + 1);
            }
        }

        return current;
    }

    private static bool IsUnder(string path, string vault) =>
        path == vault || path.StartsWith(vault.TrimEnd('/') + "/", StringComparison.Ordinal);
}
